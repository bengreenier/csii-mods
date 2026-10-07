using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Chirpy.Chat;
using Chirpy.Runtime;

namespace Chirpy
{
    // Gets a model server ready for the chat: works out what needs
    // downloading, downloads it when asked, and starts or connects to the
    // server. All slow work runs on background tasks; the main thread polls
    // Snapshot() and calls the other methods.
    public static class Assistant
    {
        public enum Phase
        {
            // Nothing started yet.
            Idle,
            // Files are missing; the chat shows what will be downloaded.
            NeedsDownload,
            Downloading,
            Starting,
            Ready,
            Error,
        }

        public sealed class Status
        {
            public Phase Phase;
            public string Message = "";
            // Downloads the chat offers before it can start.
            public List<(string label, long size)> Pending = new List<(string, long)>();
            public long DownloadDone;
            public long DownloadTotal;
            public string DownloadLabel = "";
            // What's running, e.g. "Qwen3 4B Instruct 2507 (Vulkan)".
            public string ModelLabel = "";
        }

        private static readonly object s_Lock = new object();
        private static Status s_Status = new Status { Phase = Phase.Idle };
        private static CancellationTokenSource s_Cts;
        private static LlamaServer s_Server;
        private static Endpoint s_Endpoint;
        // The settings the current server/endpoint was started with; a change
        // restarts it on next use.
        private static string s_ConfigKey;

        public static Status Snapshot()
        {
            lock (s_Lock)
            {
                return new Status
                {
                    Phase = s_Status.Phase,
                    Message = s_Status.Message,
                    Pending = new List<(string, long)>(s_Status.Pending),
                    DownloadDone = s_Status.DownloadDone,
                    DownloadTotal = s_Status.DownloadTotal,
                    DownloadLabel = s_Status.DownloadLabel,
                    ModelLabel = s_Status.ModelLabel,
                };
            }
        }

        // Null unless Ready.
        public static Endpoint Endpoint
        {
            get
            {
                lock (s_Lock) return s_Status.Phase == Phase.Ready ? s_Endpoint : null;
            }
        }

        // Called when the chat opens and before each message: starts things if
        // they aren't running, restarts if the settings changed, and notices a
        // server that died. Never downloads by itself (see Download()).
        public static void EnsureStarted()
        {
            var settings = Mod.Settings;
            if (settings == null) return;
            MarkUsed();
            EnsureIdleTimer();

            var key = settings.ConfigKey();
            lock (s_Lock)
            {
                var phase = s_Status.Phase;
                if (phase == Phase.Downloading || phase == Phase.Starting) return;
                if (phase == Phase.Ready && key == s_ConfigKey && (s_Server == null || !s_Server.HasExited)) return;
                if (phase == Phase.Ready && s_Server != null && s_Server.HasExited)
                    Mod.LOG.Warn("llama-server exited unexpectedly; restarting. " + LlamaServer.LastLogLines());
                if (phase == Phase.Error && key == s_ConfigKey) return; // Retry() clears it.
            }

            StopServer();
            s_ConfigKey = key;

            if (settings.Backend == Setting.BackendMode.External)
            {
                StartExternal(settings);
                return;
            }

            var missing = MissingDownloads(settings, out var error);
            if (error != null)
            {
                SetError(error);
                return;
            }
            if (missing.Count > 0)
            {
                lock (s_Lock)
                {
                    s_Status = new Status { Phase = Phase.NeedsDownload, Pending = missing };
                }
                return;
            }

            // Set now, not on the task: the chat treats Idle as "stopped".
            lock (s_Lock) s_Status = new Status { Phase = Phase.Starting, ModelLabel = LocalLabel(settings) };
            Run(ct => StartLocalAsync(settings, ct));
        }

        // The player agreed to download what NeedsDownload listed.
        public static void Download()
        {
            var settings = Mod.Settings;
            if (settings == null) return;
            lock (s_Lock)
            {
                if (s_Status.Phase != Phase.NeedsDownload) return;
                s_Status.Phase = Phase.Downloading;
            }
            Run(async ct =>
            {
                await DownloadMissingAsync(settings, ct).ConfigureAwait(false);
                await StartLocalAsync(settings, ct).ConfigureAwait(false);
            });
        }

        // Cancels a download or start in progress; the .part file is kept, so
        // a later download resumes.
        public static void Cancel()
        {
            StopServer();
            s_ConfigKey = null;
            lock (s_Lock) s_Status = new Status { Phase = Phase.Idle };
        }

        public static void Retry()
        {
            Cancel();
            EnsureStarted();
        }

        // Stops the model server (or a download or start in progress). The
        // message shows on the chat's "stopped" card; the next message or
        // Start starts it again.
        public static void Shutdown(string message = "")
        {
            StopServer();
            s_ConfigKey = null;
            lock (s_Lock) s_Status = new Status { Phase = Phase.Idle, Message = message ?? "" };
        }

        // For the settings' "Stop the model" button: true while there's a local
        // server running or on its way.
        public static bool IsRunning
        {
            get
            {
                lock (s_Lock) return s_Server != null || s_Status.Phase == Phase.Starting || s_Status.Phase == Phase.Downloading;
            }
        }

        // --- Idle shutdown ---
        // A loaded model holds gigabytes of RAM or VRAM, so the local server is
        // stopped after Setting.IdleMinutes without use. "Use" is marked when
        // the chat opens and around every request; a request in flight is never
        // interrupted.

        private static readonly TimeSpan kIdleCheckInterval = TimeSpan.FromSeconds(30);
        private static long s_LastUseTicks = DateTime.UtcNow.Ticks;
        private static int s_RequestsInFlight;
        private static Timer s_IdleTimer;

        public static void MarkUsed() => Interlocked.Exchange(ref s_LastUseTicks, DateTime.UtcNow.Ticks);

        public static void RequestStarted()
        {
            Interlocked.Increment(ref s_RequestsInFlight);
            MarkUsed();
        }

        public static void RequestEnded()
        {
            Interlocked.Decrement(ref s_RequestsInFlight);
            MarkUsed();
        }

        private static void EnsureIdleTimer()
        {
            if (s_IdleTimer == null)
                s_IdleTimer = new Timer(_ => CheckIdle(), null, kIdleCheckInterval, kIdleCheckInterval);
        }

        // On a thread-pool thread.
        private static void CheckIdle()
        {
            try
            {
                var minutes = Mod.Settings?.IdleMinutes ?? 0;
                if (minutes <= 0 || Volatile.Read(ref s_RequestsInFlight) > 0) return;
                lock (s_Lock)
                {
                    if (s_Server == null || s_Status.Phase != Phase.Ready) return;
                }
                var idle = DateTime.UtcNow - new DateTime(Interlocked.Read(ref s_LastUseTicks), DateTimeKind.Utc);
                if (idle < TimeSpan.FromMinutes(minutes)) return;

                Mod.LOG.Info($"Stopping the model after {minutes} minutes without use");
                Shutdown($"Chirpy put the model to sleep after {minutes} minutes without use, to free memory. Send a message or press Start to wake it.");
            }
            catch (Exception e)
            {
                Mod.LOG.Error(e, "Idle check failed");
            }
        }

        // Frees the disk space; the next chat offers the downloads again.
        public static void DeleteDownloads()
        {
            Shutdown();
            s_ConfigKey = null;
            try
            {
                if (Directory.Exists(Paths.Runtimes)) Directory.Delete(Paths.Runtimes, true);
                if (Directory.Exists(Paths.Models)) Directory.Delete(Paths.Models, true);
                Mod.LOG.Info("Deleted downloaded runtimes and models");
            }
            catch (Exception e)
            {
                Mod.LOG.Error(e, "Couldn't delete downloads");
            }
        }

        private static void StartExternal(Setting settings)
        {
            var url = (settings.ExternalUrl ?? "").Trim().TrimEnd('/');
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            {
                SetError("Set the server address in Chirpy's settings, e.g. http://127.0.0.1:11434/v1 for Ollama.");
                return;
            }
            lock (s_Lock)
            {
                s_Endpoint = new Endpoint { BaseUrl = url, ApiKey = settings.ExternalApiKey, Model = settings.ExternalModel };
                s_Status = new Status { Phase = Phase.Ready, ModelLabel = string.IsNullOrEmpty(settings.ExternalModel) ? uri.Host : settings.ExternalModel };
            }
        }

        private static List<(string, long)> MissingDownloads(Setting settings, out string error)
        {
            error = null;
            var missing = new List<(string, long)>();
            var runtime = Catalog.GetRuntime(settings.Accelerator);
            if (!runtime.IsInstalled)
                missing.Add((runtime.Label, runtime.DownloadSize));

            if (settings.Model == Setting.ModelChoice.Custom)
            {
                if (!File.Exists(settings.CustomModelPath ?? ""))
                    error = "The custom model file wasn't found. Set its full path (a .gguf file) in Chirpy's settings.";
            }
            else
            {
                var model = Catalog.GetModel(settings.Model);
                if (!model.IsDownloaded)
                    missing.Add((model.Label, model.File.Size));
            }
            return missing;
        }

        private static async Task DownloadMissingAsync(Setting settings, CancellationToken ct)
        {
            var runtime = Catalog.GetRuntime(settings.Accelerator);
            if (!runtime.IsInstalled)
            {
                SetDownload(runtime.Label, 0, runtime.DownloadSize);
                await Downloader.InstallRuntimeAsync(runtime, (done, total) => SetDownload(runtime.Label, done, total), ct).ConfigureAwait(false);
            }

            var model = Catalog.GetModel(settings.Model);
            if (model != null && !model.IsDownloaded)
            {
                SetDownload(model.Label, 0, model.File.Size);
                await Downloader.DownloadAsync(model.File, model.LocalPath, done => SetDownload(model.Label, done, model.File.Size), ct).ConfigureAwait(false);
            }
        }

        private static async Task StartLocalAsync(Setting settings, CancellationToken ct)
        {
            var runtime = Catalog.GetRuntime(settings.Accelerator);
            var model = Catalog.GetModel(settings.Model);
            var modelPath = model?.LocalPath ?? settings.CustomModelPath;
            var label = LocalLabel(settings);

            lock (s_Lock)
            {
                if (ct.IsCancellationRequested) return;
                s_Status = new Status { Phase = Phase.Starting, ModelLabel = label };
            }

            var server = new LlamaServer();
            lock (s_Lock) s_Server = server;
            await server.StartAsync(new ServerOptions
            {
                ExePath = runtime.ServerExe,
                ModelPath = modelPath,
                ContextSize = settings.ContextSize,
                Threads = settings.Threads,
                GpuOffload = settings.GpuOffload,
            }, ct).ConfigureAwait(false);

            lock (s_Lock)
            {
                if (ct.IsCancellationRequested) return;
                s_Endpoint = new Endpoint { BaseUrl = server.BaseUrl, ApiKey = server.ApiKey, Model = "local" };
                s_Status = new Status { Phase = Phase.Ready, ModelLabel = label };
            }
            Mod.LOG.Info($"Model server ready: {label}");
        }

        private static string LocalLabel(Setting settings)
        {
            var model = Catalog.GetModel(settings.Model);
            var name = model?.Label ?? Path.GetFileNameWithoutExtension(settings.CustomModelPath ?? "");
            var device = settings.Accelerator == Setting.AcceleratorMode.Cpu ? "CPU" : settings.Accelerator == Setting.AcceleratorMode.Cuda ? "CUDA" : "Vulkan";
            return $"{name} on {device}";
        }

        private static void Run(Func<CancellationToken, Task> work)
        {
            var cts = new CancellationTokenSource();
            lock (s_Lock) s_Cts = cts;
            Task.Run(async () =>
            {
                try
                {
                    await work(cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested)
                {
                }
                catch (Exception e)
                {
                    if (cts.IsCancellationRequested) return;
                    Mod.LOG.Error(e, "Chirpy setup failed");
                    StopServer();
                    SetError(e.Message);
                }
            });
        }

        private static void StopServer()
        {
            CancellationTokenSource cts;
            LlamaServer server;
            lock (s_Lock)
            {
                cts = s_Cts;
                server = s_Server;
                s_Cts = null;
                s_Server = null;
                s_Endpoint = null;
            }
            cts?.Cancel();
            server?.Dispose();
        }

        private static void SetDownload(string label, long done, long total)
        {
            lock (s_Lock)
            {
                s_Status.Phase = Phase.Downloading;
                s_Status.DownloadLabel = label;
                s_Status.DownloadDone = done;
                s_Status.DownloadTotal = total;
            }
        }

        private static void SetError(string message)
        {
            lock (s_Lock) s_Status = new Status { Phase = Phase.Error, Message = message };
        }
    }
}
