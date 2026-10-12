using System;
using System.IO;
using System.Linq;
using Chirpy.Chat;
using Chirpy.Data;
using Chirpy.Data.Sources;
using Chirpy.Data.Things;
using Chirpy.Data.Topics;
using Game.Prefabs;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Chirpy
{
    // The model's tools: three generic ones over the data catalog
    // (Chirpy/Data). They read game systems directly (never the UI's
    // bindings), on the main thread, between model calls.
    public partial class ChirpyUISystem
    {
        // Search results returned, with their current values.
        private const int kMaxSearchResults = 10;

        private GameData _gameData;
        private Catalog _catalog;
        private JArray _toolSchemas;

        private void CreateTools()
        {
            _gameData = new GameData(World, () => CheckedStateRef.GetComponentLookup<Locked>(true));
            RebuildCatalog();
        }

        // Also after each city load: bulk sources register what the loaded
        // content (DLC, mods) has.
        private void RebuildCatalog()
        {
            try
            {
                _catalog = CatalogDefinition.Build(_gameData);
                _toolSchemas = _catalog.BuildToolSchemas();
                Mod.LOG.Info($"Data catalog: {_catalog.Topics.Count} topics, {_catalog.Metrics.Count()} metrics");
                WriteToolsFile();
            }
            catch (Exception e)
            {
                // A duplicate id is a bug; keep the previous catalog if there is one.
                Mod.LOG.Error(e, "Couldn't build the data catalog");
            }
        }

        // ModsData/Chirpy/tools.json: the exact prompt and tools sent to the
        // model, for Chirpy/tools/eval-tool-choice.mjs.
        private void WriteToolsFile()
        {
            try
            {
                Directory.CreateDirectory(Runtime.Paths.Root);
                var file = new JObject { ["systemPrompt"] = Prompt.System, ["tools"] = _toolSchemas };
                File.WriteAllText(Path.Combine(Runtime.Paths.Root, "tools.json"), file.ToString(Formatting.Indented));
            }
            catch (Exception e)
            {
                Mod.LOG.Warn(e, "Couldn't write tools.json");
            }
        }

        // The JSON result for the model (errors included, so it can explain
        // or retry) and the line the chat shows for the lookup.
        private (string result, string label) RunTool(ToolCall call)
        {
            try
            {
                if (_catalog == null)
                    return (Error("Chirpy's data isn't available."), "Couldn't look that up");
                if (!_gameData.HasCity)
                    return (Error("No city is loaded right now."), "No city loaded");

                JObject args;
                try
                {
                    args = string.IsNullOrWhiteSpace(call.Arguments) ? new JObject() : JObject.Parse(call.Arguments);
                }
                catch (JsonException)
                {
                    return (Error("The arguments weren't valid JSON."), "Couldn't look that up");
                }

                switch (call.Name)
                {
                    case Catalog.GetDataTool:
                        return GetData(args.Value<string>("topic"));
                    case Catalog.GetTrendTool:
                        return GetTrend(args.Value<string>("metric"), args.Value<int?>("days") ?? TrendSummary.DefaultDays);
                    case Catalog.SearchTool:
                        return Search(args.Value<string>("text"));
                    case Catalog.DescribeTool:
                        return DescribeThing(args.Value<string>("target"));
                    case Catalog.ListTool:
                        return ListThings(args.Value<string>("kind"));
                    default:
                        return (Error($"Unknown tool '{call.Name}'. Use get_data, get_trend, search, describe or list."), "Couldn't look that up");
                }
            }
            catch (Exception e)
            {
                Mod.LOG.Error(e, $"Tool {call.Name} failed");
                return (Error($"The tool failed: {e.Message}"), "Couldn't look that up");
            }
        }

        private (string, string) GetData(string topicId)
        {
            var topic = _catalog.GetTopic(topicId);
            if (topic == null)
            {
                var ids = string.Join(", ", _catalog.ListedTopics.Select(t => t.Id));
                return (Error($"Unknown topic '{topicId}'. Topics: {ids}."), "Couldn't look that up");
            }
            var result = TopicReader.Read(topic, LogMetricError);
            return (result.ToString(Formatting.None), $"Checked {topic.Title}");
        }

        private (string, string) GetTrend(string metricId, int days)
        {
            var metric = _catalog.FindMetric(metricId);
            if (metric == null)
            {
                var close = MetricSearch.Suggest(_catalog.Metrics.Where(m => m.Trend != null), metricId, 5);
                var hint = close.Count > 0 ? $" Metrics with history include: {string.Join(", ", close)}." : "";
                return (Error($"Unknown metric '{metricId}'.{hint}"), "Couldn't look that up");
            }
            if (metric.Trend == null)
            {
                var value = TopicReader.ReadValue(metric, LogMetricError);
                return (new JObject
                {
                    ["metric"] = metric.Id,
                    ["current"] = value,
                    ["error"] = "The game keeps no history for this metric; only its current value is known.",
                }.ToString(Formatting.None), $"Checked {metric.Title}");
            }

            var samples = metric.Trend.ReadSamples();
            var summary = TrendSummary.Build(metric, samples, metric.Trend.SamplesPerDay, days);
            return (summary.ToString(Formatting.None), $"Checked the trend of {metric.Title}");
        }

        private (string, string) Search(string text)
        {
            var label = $"Searched for \"{text}\"";
            var matches = MetricSearch.Search(_catalog.Metrics, text, kMaxSearchResults);

            // Words that name a whole topic get the whole topic, as get_data would.
            var topic = MetricSearch.BestTopic(_catalog.Topics, text);
            if (topic != null)
            {
                var others = matches.Where(m => m.Topic != topic).Select(m => m.Id).Take(5).ToList();
                var result = new JObject { ["matchedTopic"] = TopicReader.Read(topic, LogMetricError) };
                if (others.Count > 0) result["otherMatches"] = new JArray(others);
                return (result.ToString(Formatting.None), $"Checked {topic.Title}");
            }
            if (matches.Count == 0)
                return (Error($"Nothing matches '{text}'. Try other words, or get_data with one of: {string.Join(", ", _catalog.ListedTopics.Select(t => t.Id))}."), label);

            var results = new JArray(matches.Select(m => new JObject
            {
                ["id"] = m.Id,
                ["topic"] = m.Topic?.Id,
                ["description"] = m.Description,
                ["value"] = TopicReader.ReadValue(m, LogMetricError),
                ["unit"] = Units.Name(m.Unit),
                ["hasHistory"] = m.Trend != null,
            }));
            return (new JObject { ["results"] = results }.ToString(Formatting.None), label);
        }

        // describe("selected") or describe("<name>").
        private (string, string) DescribeThing(string target)
        {
            target = (target ?? "").Trim();
            Unity.Entities.Entity entity;
            if (target.Length == 0 || string.Equals(target, Catalog.SelectedTarget, StringComparison.OrdinalIgnoreCase)
                || target.IndexOf("this", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                entity = _gameData.SelectedInfo.selectedEntity;
                if (entity == Unity.Entities.Entity.Null || !EntityManager.Exists(entity))
                    return (Error("Nothing is selected in the game. Ask the player to click the building, line or citizen first, or to name it."), "Nothing selected");
            }
            else
            {
                entity = Finder.Find(_gameData, target, out var suggestions);
                if (entity == Unity.Entities.Entity.Null)
                {
                    var hint = suggestions.Count > 0 ? $" Did you mean: {string.Join(", ", suggestions)}?" : " Only transit lines, districts and non-zoned buildings (services, landmarks, parks) can be found by name; for others, ask the player to select it.";
                    return (Error($"Nothing called '{target}' was found.{hint}"), $"Looked for \"{target}\"");
                }
            }
            var result = Describer.Describe(_gameData, entity);
            var name = (string)result["name"];
            return (result.ToString(Formatting.None), string.IsNullOrEmpty(name) ? "Checked the selection" : $"Checked {name}");
        }

        private (string, string) ListThings(string kindId)
        {
            var kind = _catalog.GetKind(kindId);
            if (kind == null)
                return (Error($"Unknown kind '{kindId}'. Kinds: {string.Join(", ", _catalog.Kinds.Select(k => k.Id))}."), "Couldn't look that up");
            return (Lister.List(_gameData, kind.Id).ToString(Formatting.None), $"Listed {kind.Title}");
        }

        private static void LogMetricError(Metric metric, Exception e) => Mod.LOG.Warn(e, $"Metric {metric.Id} failed");

        private static string Error(string message) => new JObject { ["error"] = message }.ToString(Formatting.None);
    }
}
