using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Chirpy.Runtime
{
    public sealed class ServerOptions
    {
        public string ExePath;
        public string ModelPath;
        public int ContextSize;
        // <= 0: let llama.cpp decide.
        public int Threads;
        public Setting.GpuOffloadMode GpuOffload;
    }

    // One llama-server child process, bound to localhost on a free port with a
    // random API key so nothing else on the machine can use it.
    public sealed class LlamaServer : IDisposable
    {
        private static readonly TimeSpan kLoadTimeout = TimeSpan.FromMinutes(5);

        private Process _process;

        public string BaseUrl { get; private set; }
        public string ApiKey { get; private set; }
        public bool HasExited => _process == null || _process.HasExited;

        public async Task StartAsync(ServerOptions options, CancellationToken ct)
        {
            var port = FreePort();
            ApiKey = Guid.NewGuid().ToString("N");
            BaseUrl = $"http://127.0.0.1:{port}/v1";
            Directory.CreateDirectory(Paths.Logs);
            if (File.Exists(Paths.ServerLog)) File.Delete(Paths.ServerLog);

            var args = new List<string>
            {
                "-m", Quote(options.ModelPath),
                "--host", "127.0.0.1",
                "--port", port.ToString(),
                "--api-key", ApiKey,
                "-c", options.ContextSize.ToString(),
                // One conversation at a time; more slots would split the context.
                "-np", "1",
                "--no-webui",
                // Qwen3's hybrid models would otherwise "think" for hundreds of tokens per reply.
                "--reasoning", "off",
                "--log-file", Quote(Paths.ServerLog),
            };
            if (options.Threads > 0)
                args.AddRange(new[] { "-t", options.Threads.ToString() });
            switch (options.GpuOffload)
            {
                case Setting.GpuOffloadMode.None:
                    args.AddRange(new[] { "-ngl", "0" });
                    break;
                case Setting.GpuOffloadMode.All:
                    args.AddRange(new[] { "-ngl", "all" });
                    break;
                // Auto: llama.cpp's default (-ngl auto with --fit) sizes it to free VRAM.
            }

            var info = new ProcessStartInfo(options.ExePath, string.Join(" ", args))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                // The ggml/CUDA DLLs next to the exe are found through it.
                WorkingDirectory = Path.GetDirectoryName(options.ExePath),
            };
            Mod.LOG.Info($"Starting {info.FileName} {info.Arguments.Replace(ApiKey, "<key>")}");
            _process = Process.Start(info) ?? throw new InvalidOperationException("llama-server didn't start");
            JobObject.Assign(_process);
            try
            {
                // Keep the game responsive: it wins any contention for the CPU.
                _process.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch (Exception e)
            {
                Mod.LOG.Warn(e, "Couldn't lower llama-server's priority");
            }

            await WaitUntilHealthyAsync(ct).ConfigureAwait(false);
        }

        // /health answers 503 while the model loads and 200 once it can serve.
        private async Task WaitUntilHealthyAsync(CancellationToken ct)
        {
            var deadline = DateTime.UtcNow + kLoadTimeout;
            var healthUrl = BaseUrl.Substring(0, BaseUrl.Length - "/v1".Length) + "/health";
            using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
            {
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    if (_process.HasExited)
                        throw new InvalidOperationException($"llama-server exited (code {_process.ExitCode}) while loading the model. {LastLogLines()}");
                    if (DateTime.UtcNow > deadline)
                        throw new TimeoutException($"The model didn't finish loading within {kLoadTimeout.TotalMinutes} minutes. {LastLogLines()}");

                    try
                    {
                        using (var response = await client.GetAsync(healthUrl, ct).ConfigureAwait(false))
                        {
                            if (response.StatusCode == HttpStatusCode.OK) return;
                        }
                    }
                    catch (HttpRequestException)
                    {
                        // Not listening yet.
                    }
                    catch (TaskCanceledException) when (!ct.IsCancellationRequested)
                    {
                        // Request timeout; keep polling.
                    }

                    await Task.Delay(500, ct).ConfigureAwait(false);
                }
            }
        }

        public void Dispose()
        {
            var process = _process;
            _process = null;
            if (process == null) return;
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    process.WaitForExit(5000);
                }
            }
            catch (Exception e)
            {
                Mod.LOG.Warn(e, "Couldn't stop llama-server");
            }
            finally
            {
                process.Dispose();
            }
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }
        }

        private static string Quote(string path) => "\"" + path + "\"";

        // The tail of the server log, for error messages: usually says why
        // (out of memory, unsupported model, missing GPU driver).
        public static string LastLogLines(int count = 5)
        {
            try
            {
                if (!File.Exists(Paths.ServerLog)) return "";
                using (var stream = new FileStream(Paths.ServerLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream))
                {
                    // The log is colored with ANSI escapes; drop them for the chat.
                    var text = Regex.Replace(reader.ReadToEnd(), "\u001b\\[[0-9;]*m", "");
                    var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                    return "Server log: " + string.Join(" | ", lines.Skip(Math.Max(0, lines.Length - count)));
                }
            }
            catch (Exception)
            {
                return "";
            }
        }
    }
}
