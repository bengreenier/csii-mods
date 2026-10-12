using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Chirpy.Chat;
using Chirpy.Data;
using Colossal.UI.Binding;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Chirpy
{
    // The conversation. Requests stream on background tasks; everything else
    // (history, tool calls, bindings) happens here on the main thread, polled
    // from OnUpdate.
    public partial class ChirpyUISystem
    {
        // The system prompt is Data/Core/Prompt.cs (shared with Chirpy.Eval).

        // Most model calls per player message, so a model that keeps calling
        // tools can't loop forever.
        private const int kMaxToolRounds = 6;

        // Oldest exchanges are dropped beyond this many messages; it keeps
        // long chats within the model's context.
        private const int kMaxHistory = 40;

        // While streaming, the chat binding updates at most this often.
        private const float kStreamUpdateInterval = 0.1f;

        private sealed class DisplayMessage
        {
            // "user", "assistant", "tool" (a lookup the model made) or "error".
            public string Role;
            public string Text;
        }

        private readonly List<DisplayMessage> _display = new List<DisplayMessage>();
        private JArray _history = new JArray();
        private RawValueBinding _chatBinding;

        // Set by Send while the model is starting; sent once it's ready.
        private bool _waitingForModel;
        private Task<AssistantTurn> _request;
        private CancellationTokenSource _requestCts;
        private int _toolRounds;

        private readonly object _streamLock = new object();
        private readonly StringBuilder _stream = new StringBuilder();
        private bool _streamDirty;
        private float _lastStreamUpdate;

        // The status last sent to the UI, to update only on change.
        private string _lastStatusKey;

        private bool Busy => _waitingForModel || _request != null;

        private void CreateChatBindings()
        {
            AddBinding(_chatBinding = new RawValueBinding(kGroup, "chat", WriteChat));
            AddBinding(new TriggerBinding<string>(kGroup, "send", Send));
            AddBinding(new TriggerBinding(kGroup, "stop", Stop));
            AddBinding(new TriggerBinding(kGroup, "newChat", ResetConversation));
            AddBinding(new TriggerBinding(kGroup, "download", () =>
            {
                Assistant.Download();
                ResendUnanswered();
            }));
            AddBinding(new TriggerBinding(kGroup, "cancelSetup", Assistant.Cancel));
            AddBinding(new TriggerBinding(kGroup, "retry", () =>
            {
                Assistant.Retry();
                ResendUnanswered();
            }));
            ResetConversation();
        }

        // A message sent while setup failed or was cancelled is still the last
        // thing in the history: send it once the model is ready after all.
        private void ResendUnanswered()
        {
            if (Busy || _history.Count == 0 || _history.Last.Value<string>("role") != "user") return;
            _toolRounds = 0;
            _waitingForModel = true;
            _chatBinding.Update();
        }

        private void ResetConversation()
        {
            Stop();
            _display.Clear();
            _history = new JArray { new JObject { ["role"] = "system", ["content"] = Prompt.System } };
            _chatBinding?.Update();
        }

        private void Send(string text)
        {
            text = text?.Trim();
            if (string.IsNullOrEmpty(text) || Busy) return;

            _display.Add(new DisplayMessage { Role = "user", Text = text });
            _history.Add(new JObject { ["role"] = "user", ["content"] = text });
            TrimHistory();
            _toolRounds = 0;
            // A question about the selection with nothing selected has one right
            // answer; giving it here keeps the model from answering about
            // something else ("this road" from city-wide traffic, 2026-10-11).
            if (AsksAboutMissingSelection(text))
            {
                const string reply = "Nothing is selected in the game right now. Click the building, road, line or person you mean, then ask me again.";
                _display.Add(new DisplayMessage { Role = "assistant", Text = reply });
                _history.Add(new JObject { ["role"] = "assistant", ["content"] = reply });
                _chatBinding.Update();
                return;
            }

            // Look up what the question clearly needs before the model runs; if
            // nothing was routed, the first model call must look something up.
            _requireToolNext = !Prefetch(text);
            _waitingForModel = true;
            Assistant.EnsureStarted();
            _chatBinding.Update();
        }

        // Stops the answer in progress; what has streamed so far is kept.
        private void Stop()
        {
            _waitingForModel = false;
            if (_request == null)
            {
                _chatBinding?.Update();
                return;
            }
            _requestCts?.Cancel();
            // Abandoned: observe its (cancellation) exception so it isn't reported as unobserved.
            _request.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            _request = null;
            _requestCts = null;
            var partial = TakeStream();
            if (partial.Length > 0)
            {
                _display.Add(new DisplayMessage { Role = "assistant", Text = partial });
                _history.Add(new JObject { ["role"] = "assistant", ["content"] = partial });
            }
            _chatBinding?.Update();
        }

        private void UpdateChat()
        {
            var status = Assistant.Snapshot();
            var statusKey = $"{status.Phase}|{status.Message}|{status.ModelLabel}|{status.DownloadLabel}|{status.DownloadDone >> 20}|{status.Pending.Count}";
            var changed = statusKey != _lastStatusKey;
            _lastStatusKey = statusKey;

            if (_waitingForModel)
            {
                if (status.Phase == Assistant.Phase.Ready && Assistant.Endpoint != null)
                {
                    _waitingForModel = false;
                    BeginRequest();
                    changed = true;
                }
                else if (status.Phase == Assistant.Phase.Error || status.Phase == Assistant.Phase.Idle)
                {
                    // The setup card shows why; the message stays for a retry.
                    _waitingForModel = false;
                    changed = true;
                }
            }

            if (_request != null && _request.IsCompleted)
            {
                FinishRequest();
                changed = true;
            }

            if (_streamDirty && UnityEngine.Time.realtimeSinceStartup - _lastStreamUpdate >= kStreamUpdateInterval)
                changed = true;

            if (changed)
            {
                _streamDirty = false;
                _lastStreamUpdate = UnityEngine.Time.realtimeSinceStartup;
                _chatBinding.Update();
            }
        }

        // Set by Send when no lookup was routed: the next model call must call
        // a tool, so the model can't answer from nothing ("I can't see that").
        private bool _requireToolNext;

        private bool AsksAboutMissingSelection(string question)
        {
            if (_catalog == null || _gameData == null || !_gameData.HasCity) return false;
            if (_gameData.SelectedInfo.selectedEntity != Unity.Entities.Entity.Null) return false;
            // Only when clearly about the selection: a plain "here" may mean the city.
            if (!Router.ClearlyAboutSelection(question)) return false;
            var lookups = Router.Route(_catalog, question, false, Chirpy.Data.Things.Finder.Names(_gameData));
            return lookups.Count > 0 && lookups[0].Tool == Catalog.DescribeTool && lookups[0].Argument == Catalog.SelectedTarget;
        }

        // Router (Data/Core/Router.cs): the lookups the question clearly needs,
        // run now and added to the history as tool calls the model can see.
        // False when nothing was routed (or no city is loaded).
        private bool Prefetch(string question)
        {
            if (_catalog == null || _gameData == null || !_gameData.HasCity) return false;
            var hasSelection = _gameData.SelectedInfo.selectedEntity != Unity.Entities.Entity.Null;
            var lookups = Router.Route(_catalog, question, hasSelection, Chirpy.Data.Things.Finder.Names(_gameData));
            if (lookups.Count == 0) return false;

            var calls = new JArray();
            var results = new List<JObject>();
            for (var i = 0; i < lookups.Count; i++)
            {
                var call = new ToolCall
                {
                    Id = $"routed_{_history.Count}_{i}",
                    Name = lookups[i].Tool,
                    Arguments = new JObject { [lookups[i].ArgumentName] = lookups[i].Argument }.ToString(Newtonsoft.Json.Formatting.None),
                };
                calls.Add(new JObject
                {
                    ["id"] = call.Id,
                    ["type"] = "function",
                    ["function"] = new JObject { ["name"] = call.Name, ["arguments"] = call.Arguments },
                });
                var (result, label) = RunTool(call);
                Mod.LOG.Debug($"Routed {call.Name}({call.Arguments}) -> {result}");
                _display.Add(new DisplayMessage { Role = "tool", Text = label });
                results.Add(new JObject { ["role"] = "tool", ["tool_call_id"] = call.Id, ["content"] = result });
            }
            _history.Add(new JObject { ["role"] = "assistant", ["content"] = "", ["tool_calls"] = calls });
            foreach (var result in results) _history.Add(result);
            return true;
        }

        private void BeginRequest()
        {
            var endpoint = Assistant.Endpoint;
            if (endpoint == null) return;

            // Only llama-server is known to support "required"; external
            // servers get the default.
            var toolChoice = _requireToolNext && Mod.Settings?.Backend != Setting.BackendMode.External ? "required" : null;
            _requireToolNext = false;

            lock (_streamLock) _stream.Clear();
            var cts = new CancellationTokenSource();
            _requestCts = cts;
            var messages = (JArray)_history.DeepClone();
            var tools = _toolSchemas;
            var temperature = Mathf.Clamp(Mod.Settings?.Temperature ?? 0.4f, 0f, 1.5f);
            // Counted as in flight so the idle shutdown never interrupts it.
            Assistant.RequestStarted();
            _request = Task.Run(async () =>
            {
                try
                {
                    return await ChatClient.CompleteAsync(endpoint, messages, tools, temperature, OnStreamText, cts.Token, toolChoice).ConfigureAwait(false);
                }
                finally
                {
                    Assistant.RequestEnded();
                }
            });
        }

        // From the request's thread.
        private void OnStreamText(string text)
        {
            lock (_streamLock) _stream.Append(text);
            _streamDirty = true;
        }

        private string TakeStream()
        {
            lock (_streamLock)
            {
                var text = _stream.ToString().Trim();
                _stream.Clear();
                return text;
            }
        }

        private void FinishRequest()
        {
            var request = _request;
            _request = null;
            _requestCts = null;
            TakeStream();

            if (request.IsFaulted || request.IsCanceled)
            {
                var error = request.Exception?.GetBaseException();
                Mod.LOG.Warn(error, "Chat request failed");
                _display.Add(new DisplayMessage { Role = "error", Text = ErrorText(error) });
                return;
            }

            var turn = request.Result;
            var content = turn.Content.Trim();
            if (turn.ToolCalls.Count == 0)
            {
                if (content.Length == 0) content = "(No answer. Try asking again.)";
                _display.Add(new DisplayMessage { Role = "assistant", Text = content });
                _history.Add(new JObject { ["role"] = "assistant", ["content"] = content });
                return;
            }

            if (++_toolRounds > kMaxToolRounds)
            {
                _display.Add(new DisplayMessage { Role = "error", Text = "Chirpy kept looking things up without answering. Try asking a more specific question." });
                return;
            }

            if (content.Length > 0)
                _display.Add(new DisplayMessage { Role = "assistant", Text = content });

            var calls = new JArray();
            foreach (var call in turn.ToolCalls)
            {
                calls.Add(new JObject
                {
                    ["id"] = call.Id,
                    ["type"] = "function",
                    ["function"] = new JObject { ["name"] = call.Name, ["arguments"] = call.Arguments },
                });
            }
            _history.Add(new JObject { ["role"] = "assistant", ["content"] = content, ["tool_calls"] = calls });

            foreach (var call in turn.ToolCalls)
            {
                var (result, label) = RunTool(call);
                Mod.LOG.Debug($"Tool {call.Name}({call.Arguments}) -> {result}");
                _display.Add(new DisplayMessage { Role = "tool", Text = label });
                _history.Add(new JObject { ["role"] = "tool", ["tool_call_id"] = call.Id, ["content"] = result });
            }

            BeginRequest();
        }

        private static string ErrorText(Exception error)
        {
            var message = error?.Message ?? "Unknown error";
            if (message.IndexOf("context", StringComparison.OrdinalIgnoreCase) >= 0)
                return "This conversation is too long for the model. Start a new chat, or raise 'Context size' in Chirpy's settings. (" + message + ")";
            return "Chirpy couldn't answer: " + message;
        }

        // Drops the oldest exchanges (from one user message to the next) so
        // tool results stay with the call that asked for them.
        private void TrimHistory()
        {
            while (_history.Count > kMaxHistory)
            {
                var end = 2;
                while (end < _history.Count && _history[end].Value<string>("role") != "user") end++;
                if (end >= _history.Count) break;
                for (var i = end - 1; i >= 1; i--) _history.RemoveAt(i);
            }
        }

        private void WriteChat(IJsonWriter writer)
        {
            var status = Assistant.Snapshot();
            writer.TypeBegin("chirpy.Chat");

            writer.PropertyName("phase");
            writer.Write(status.Phase.ToString());
            writer.PropertyName("message");
            writer.Write(status.Message ?? "");
            writer.PropertyName("model");
            writer.Write(status.ModelLabel ?? "");

            writer.PropertyName("pending");
            writer.ArrayBegin(status.Pending.Count);
            foreach (var (label, size) in status.Pending)
            {
                writer.TypeBegin("chirpy.Download");
                writer.PropertyName("label");
                writer.Write(label);
                writer.PropertyName("size");
                writer.Write(Runtime.Downloader.FormatBytes(size));
                writer.TypeEnd();
            }
            writer.ArrayEnd();

            writer.PropertyName("download");
            writer.TypeBegin("chirpy.Progress");
            writer.PropertyName("label");
            writer.Write(status.DownloadLabel ?? "");
            writer.PropertyName("fraction");
            writer.Write(status.DownloadTotal > 0 ? (float)((double)status.DownloadDone / status.DownloadTotal) : 0f);
            writer.PropertyName("text");
            writer.Write(status.DownloadTotal > 0
                ? $"{Runtime.Downloader.FormatBytes(status.DownloadDone)} of {Runtime.Downloader.FormatBytes(status.DownloadTotal)}"
                : "");
            writer.TypeEnd();

            writer.PropertyName("busy");
            writer.Write(Busy);
            writer.PropertyName("waitingForModel");
            writer.Write(_waitingForModel);
            writer.PropertyName("streaming");
            string streaming;
            lock (_streamLock) streaming = _stream.ToString();
            writer.Write(streaming);

            writer.PropertyName("messages");
            writer.ArrayBegin(_display.Count);
            foreach (var m in _display)
            {
                writer.TypeBegin("chirpy.Message");
                writer.PropertyName("role");
                writer.Write(m.Role);
                writer.PropertyName("text");
                writer.Write(m.Text);
                writer.TypeEnd();
            }
            writer.ArrayEnd();

            writer.TypeEnd();
        }
    }
}
