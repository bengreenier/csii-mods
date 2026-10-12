using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Chirpy.Chat;
using Chirpy.Data;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// Chirpy's tool-choice evaluation: does each player question in
// Chirpy/tools/eval-questions.json reach the right data?
//
// It runs what the mod runs, minus the game: the real catalog and tool
// schemas (CatalogDefinition, without game data), the real Router, and the
// model through llama-server with the real prompt. A question passes when a
// routed lookup or the model's first call matches one of its expectations
// (as the player would get it). Routed results and follow-ups use canned data.
//
//   dotnet run --project Chirpy.Eval -- [--model <gguf>] [--server <llama-server.exe>]
//       [--questions <json>] [--tools-out <tools.json>] [--only <text>]
//
// Defaults come from <CSII_USERDATAPATH>/ModsData/Chirpy (the downloaded
// runtime and Qwen3 4B). Exits 1 on any miss: the target is none.
internal static class Program
{
    private static readonly string Managed = Environment.GetEnvironmentVariable("CSII_MANAGEDPATH", EnvironmentVariableTarget.User) ?? "";

    private static int Main(string[] args)
    {
        // Game types (enums, struct layouts) load from the game's Managed folder.
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            var path = Path.Combine(Managed, new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        return Run(Options.Parse(args)).GetAwaiter().GetResult();
    }

    private sealed class Options
    {
        public string Model;
        public string Server;
        public string Questions;
        public string ToolsOut;
        public string Only;

        public static Options Parse(string[] args)
        {
            var map = new Dictionary<string, string>();
            for (var i = 0; i + 1 < args.Length; i += 2) map[args[i].TrimStart('-')] = args[i + 1];
            var data = Path.Combine(Environment.GetEnvironmentVariable("CSII_USERDATAPATH", EnvironmentVariableTarget.User) ?? "", "ModsData", "Chirpy");
            var runtime = Directory.Exists(Path.Combine(data, "runtime"))
                ? Directory.GetDirectories(Path.Combine(data, "runtime")).OrderByDescending(Directory.GetLastWriteTime).FirstOrDefault()
                : null;
            return new Options
            {
                Model = map.TryGetValue("model", out var m) ? m : Path.Combine(data, "models", "Qwen3-4B-Instruct-2507-Q4_K_M.gguf"),
                Server = map.TryGetValue("server", out var s) ? s : runtime == null ? null : Path.Combine(runtime, "llama-server.exe"),
                Questions = map.TryGetValue("questions", out var q) ? q : FindRepoFile(Path.Combine("Chirpy", "tools", "eval-questions.json")),
                ToolsOut = map.TryGetValue("tools-out", out var t) ? t : null,
                Only = map.TryGetValue("only", out var o) ? o : null,
            };
        }

        private static string FindRepoFile(string relative)
        {
            for (var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var path = Path.Combine(dir.FullName, relative);
                if (File.Exists(path)) return path;
            }
            return relative;
        }
    }

    private static async Task<int> Run(Options options)
    {
        var catalog = CatalogDefinition.Build(null);
        var tools = catalog.BuildToolSchemas();
        if (options.ToolsOut != null)
            File.WriteAllText(options.ToolsOut, new JObject { ["systemPrompt"] = Prompt.System, ["tools"] = tools }.ToString());
        Console.WriteLine($"catalog: {catalog.ListedTopics.Count()} topics, {catalog.Kinds.Count} list kinds, schemas {tools.ToString(Formatting.None).Length} chars");
        Console.WriteLine($"model:   {Path.GetFileName(options.Model)}");

        if (!File.Exists(options.Server ?? "")) return Fail("No llama-server.exe; let Chirpy download its runtime, or pass --server.");
        if (!File.Exists(options.Model ?? "")) return Fail("No model; let Chirpy download one, or pass --model.");

        var questions = JArray.Parse(File.ReadAllText(options.Questions)).Cast<JObject>()
            .Where(q => options.Only == null || ((string)q["question"]).IndexOf(options.Only, StringComparison.OrdinalIgnoreCase) >= 0)
            .ToList();

        var port = FreePort();
        var server = StartServer(options, port);
        try
        {
            var endpoint = new Endpoint { BaseUrl = $"http://127.0.0.1:{port}/v1", Model = "local" };
            await WaitHealthy(port, server);

            int hits = 0, routed = 0, followUps = 0, followUpHits = 0;
            foreach (var entry in questions)
            {
                var question = (string)entry["question"];
                var expect = (JArray)entry["expect"];
                var selection = (bool?)entry["selection"] ?? false;
                var names = entry["names"] is JArray known ? known.Select(n => (string)n).ToList() : null;
                var lookups = Router.Route(catalog, question, selection, names);
                var routedHit = lookups.FirstOrDefault(l => Matches(expect, l.Tool, new JObject { [l.ArgumentName] = l.Argument }));

                if (routedHit != null)
                {
                    hits++;
                    routed++;
                    Console.WriteLine($"ok   {question,-50} -> routed {string.Join(", ", lookups)}");
                    continue;
                }

                var messages = new JArray
                {
                    new JObject { ["role"] = "system", ["content"] = Prompt.System },
                    new JObject { ["role"] = "user", ["content"] = question },
                };
                AddRouted(messages, lookups);
                var toolChoice = lookups.Count == 0 ? "required" : null;
                var turn = await ChatClient.CompleteAsync(endpoint, messages, tools, 0f, null, CancellationToken.None, toolChoice);
                var call = turn.ToolCalls.FirstOrDefault();
                var callArgs = ParseArgs(call?.Arguments);
                var ok = call != null ? Matches(expect, call.Name, callArgs) || SearchReaches(catalog, expect, call, callArgs) : expect.Any(e => (bool?)e["answer"] == true);
                if (ok) hits++;
                var picked = call != null ? $"{call.Name}({callArgs.ToString(Formatting.None)})" : $"(answered) {Short(turn.Content)}";
                var routedNote = lookups.Count > 0 ? $" [routed {string.Join(", ", lookups)}]" : "";
                Console.WriteLine($"{(ok ? "ok  " : "MISS")} {question,-50} -> {picked}{routedNote}");

                // Second turn after a topic, with a realistic canned result.
                var followUp = entry["followUp"] as JObject;
                if (followUp != null && call != null && call.Name == Catalog.GetDataTool
                    && string.Equals((string)callArgs["topic"], (string)followUp["whenTopic"], StringComparison.OrdinalIgnoreCase))
                {
                    followUps++;
                    messages.Add(new JObject
                    {
                        ["role"] = "assistant", ["content"] = turn.Content ?? "",
                        ["tool_calls"] = new JArray(new JObject { ["id"] = call.Id, ["type"] = "function", ["function"] = new JObject { ["name"] = call.Name, ["arguments"] = call.Arguments } }),
                    });
                    messages.Add(new JObject { ["role"] = "tool", ["tool_call_id"] = call.Id, ["content"] = followUp["result"].ToString(Formatting.None) });
                    var second = await ChatClient.CompleteAsync(endpoint, messages, tools, 0f, null, CancellationToken.None);
                    var secondCall = second.ToolCalls.FirstOrDefault();
                    var secondOk = secondCall != null
                        ? Matches((JArray)followUp["expect"], secondCall.Name, ParseArgs(secondCall.Arguments))
                        : ((JArray)followUp["expect"]).Any(e => (bool?)e["answer"] == true);
                    if (secondOk) followUpHits++;
                    Console.WriteLine($"  {(secondOk ? "ok  " : "MISS")} then -> {(secondCall != null ? secondCall.Name + "(" + secondCall.Arguments + ")" : "(answered) " + Short(second.Content))}");
                }
            }

            Console.WriteLine();
            Console.WriteLine($"{hits}/{questions.Count} reach the right data ({routed} routed before the model ran)");
            if (followUps > 0) Console.WriteLine($"follow-ups after a topic: {followUpHits}/{followUps}");
            return hits == questions.Count && followUpHits == followUps ? 0 : 1;
        }
        finally
        {
            if (!server.HasExited) server.Kill();
            server.Dispose();
        }
    }

    // Routed lookups as the mod adds them: an assistant tool call plus a
    // result. The eval has no game, so results say the data is elided.
    private static void AddRouted(JArray messages, List<Lookup> lookups)
    {
        if (lookups.Count == 0) return;
        var calls = new JArray();
        for (var i = 0; i < lookups.Count; i++)
        {
            var args = new JObject { [lookups[i].ArgumentName] = lookups[i].Argument }.ToString(Formatting.None);
            calls.Add(new JObject { ["id"] = $"routed_{i}", ["type"] = "function", ["function"] = new JObject { ["name"] = lookups[i].Tool, ["arguments"] = args } });
        }
        messages.Add(new JObject { ["role"] = "assistant", ["content"] = "", ["tool_calls"] = calls });
        for (var i = 0; i < lookups.Count; i++)
            messages.Add(new JObject { ["role"] = "tool", ["tool_call_id"] = $"routed_{i}", ["content"] = $"{{\"{lookups[i].ArgumentName}\":\"{lookups[i].Argument}\",\"values\":{{}}}}" });
    }

    // The mod's search returns a whole topic when its words name one
    // (MetricSearch.BestTopic): that counts as reading the topic.
    private static bool SearchReaches(Catalog catalog, JArray expect, ToolCall call, JObject args)
    {
        if (call.Name != Catalog.SearchTool) return false;
        var topic = MetricSearch.BestTopic(catalog.Topics, (string)args["text"]);
        if (Environment.GetEnvironmentVariable("CHIRPY_EVAL_DEBUG") == "1")
        {
            Console.WriteLine($"  search '{args["text"]}' -> BestTopic {topic?.Id ?? "(none)"}; top metrics: {string.Join(", ", MetricSearch.Search(catalog.Metrics, (string)args["text"], 3).Select(m => m.Id))}");
        }
        return topic != null && Matches(expect, Catalog.GetDataTool, new JObject { ["topic"] = topic.Id });
    }

    // expect: [{"tool": "...", "<arg>": "..."}, {"answer": true}]
    private static bool Matches(JArray expect, string tool, JObject args) =>
        expect.Cast<JObject>().Any(e =>
            (string)e["tool"] == tool
            && e.Properties().Where(p => p.Name != "tool").All(p =>
                string.Equals((string)args[p.Name] ?? "", (string)p.Value, StringComparison.OrdinalIgnoreCase)));

    private static JObject ParseArgs(string json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? new JObject() : JObject.Parse(json);
        }
        catch (JsonException)
        {
            return new JObject();
        }
    }

    private static string Short(string text) => (text ?? "").Replace("\n", " ").Trim() is var t && t.Length > 100 ? t.Substring(0, 100) + "..." : (text ?? "").Trim();

    private static Process StartServer(Options options, int port)
    {
        var args = $"-m \"{options.Model}\" --host 127.0.0.1 --port {port} -c 8192 -np 1 --no-webui --reasoning off";
        return Process.Start(new ProcessStartInfo(options.Server, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = false,
            RedirectStandardError = false,
            WorkingDirectory = Path.GetDirectoryName(options.Server),
        });
    }

    private static async Task WaitHealthy(int port, Process server)
    {
        using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
        {
            var deadline = DateTime.UtcNow.AddMinutes(5);
            while (DateTime.UtcNow < deadline)
            {
                if (server.HasExited) throw new InvalidOperationException($"llama-server exited ({server.ExitCode})");
                try
                {
                    if ((await client.GetAsync($"http://127.0.0.1:{port}/health")).StatusCode == HttpStatusCode.OK) return;
                }
                catch (HttpRequestException)
                {
                }
                catch (TaskCanceledException)
                {
                }
                await Task.Delay(500);
            }
            throw new TimeoutException("llama-server didn't load the model within 5 minutes");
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

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }
}
