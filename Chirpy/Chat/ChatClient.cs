using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Chirpy.Chat
{
    public sealed class Endpoint
    {
        // Ends in /v1 (no trailing slash).
        public string BaseUrl;
        public string ApiKey;
        // Sent as "model"; llama-server ignores it, other servers need it.
        public string Model;
    }

    public sealed class ToolCall
    {
        public string Id;
        public string Name;
        public string Arguments;
    }

    public sealed class AssistantTurn
    {
        public string Content = "";
        public readonly List<ToolCall> ToolCalls = new List<ToolCall>();
        public string FinishReason;
    }

    // Streams one /chat/completions request (OpenAI format, which llama-server,
    // Ollama and LM Studio all serve) on a background thread.
    public static class ChatClient
    {
        private static readonly HttpClient s_Client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };

        // onText receives content as it streams, from the request's thread.
        // toolChoice: null (the server's default, "auto") or "required".
        public static async Task<AssistantTurn> CompleteAsync(Endpoint endpoint, JArray messages, JArray tools, float temperature, Action<string> onText, CancellationToken ct, string toolChoice = null)
        {
            var body = new JObject
            {
                ["model"] = string.IsNullOrEmpty(endpoint.Model) ? "local" : endpoint.Model,
                ["messages"] = messages,
                ["stream"] = true,
                ["temperature"] = temperature,
            };
            if (tools != null && tools.Count > 0)
            {
                body["tools"] = tools;
                if (toolChoice != null) body["tool_choice"] = toolChoice;
            }

            using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint.BaseUrl.TrimEnd('/') + "/chat/completions"))
            {
                request.Content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json");
                if (!string.IsNullOrEmpty(endpoint.ApiKey))
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.ApiKey);

                using (var response = await s_Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        var error = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        throw new HttpRequestException($"The model server answered {(int)response.StatusCode}: {ErrorMessage(error)}");
                    }

                    // ReadLineAsync can't be cancelled; closing the response unblocks it.
                    using (ct.Register(response.Dispose))
                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        return await ReadStreamAsync(reader, onText, ct).ConfigureAwait(false);
                    }
                }
            }
        }

        // Server-sent events: "data: {chunk}" lines, ending with "data: [DONE]".
        // Tool calls arrive in fragments keyed by index; the first fragment
        // carries the id and name, later ones append to the arguments.
        private static async Task<AssistantTurn> ReadStreamAsync(StreamReader reader, Action<string> onText, CancellationToken ct)
        {
            var turn = new AssistantTurn();
            var content = new StringBuilder();
            var calls = new SortedDictionary<int, (string id, string name, StringBuilder args)>();

            string line;
            while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
            {
                ct.ThrowIfCancellationRequested();
                if (!line.StartsWith("data:")) continue;
                var data = line.Substring(5).Trim();
                if (data == "[DONE]") break;

                var chunk = JObject.Parse(data);
                if (chunk["error"] != null)
                    throw new HttpRequestException("The model server reported an error: " + ErrorMessage(data));

                if (!(chunk["choices"] is JArray choices) || choices.Count == 0) continue;
                var choice = choices[0];
                var finish = choice.Value<string>("finish_reason");
                if (finish != null) turn.FinishReason = finish;

                var delta = choice["delta"];
                if (delta == null) continue;

                var text = delta["content"]?.Type == JTokenType.String ? delta.Value<string>("content") : null;
                if (!string.IsNullOrEmpty(text))
                {
                    content.Append(text);
                    onText?.Invoke(text);
                }

                if (delta["tool_calls"] is JArray toolCalls)
                {
                    foreach (var call in toolCalls)
                    {
                        var index = call.Value<int?>("index") ?? 0;
                        if (!calls.TryGetValue(index, out var entry))
                            entry = (null, null, new StringBuilder());
                        var id = call.Value<string>("id");
                        var name = call["function"]?.Value<string>("name");
                        var args = call["function"]?.Value<string>("arguments");
                        if (!string.IsNullOrEmpty(id)) entry.id = id;
                        if (!string.IsNullOrEmpty(name)) entry.name = name;
                        if (args != null) entry.args.Append(args);
                        calls[index] = entry;
                    }
                }
            }

            turn.Content = content.ToString();
            var n = 0;
            foreach (var entry in calls.Values)
            {
                if (string.IsNullOrEmpty(entry.name)) continue;
                turn.ToolCalls.Add(new ToolCall
                {
                    Id = string.IsNullOrEmpty(entry.id) ? $"call_{n}" : entry.id,
                    Name = entry.name,
                    Arguments = entry.args.Length == 0 ? "{}" : entry.args.ToString(),
                });
                n++;
            }
            return turn;
        }

        // Pulls "message" out of an OpenAI-style error body, if it is one.
        private static string ErrorMessage(string body)
        {
            try
            {
                var json = JObject.Parse(body);
                var message = json["error"]?.Type == JTokenType.Object ? json["error"].Value<string>("message") : json.Value<string>("error");
                if (!string.IsNullOrEmpty(message)) return message;
            }
            catch (JsonException)
            {
            }
            return body.Length > 300 ? body.Substring(0, 300) + "..." : body;
        }
    }
}
