using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace Chirpy.Data
{
    // Everything Chirpy can look up, and the generic tools the model uses to
    // reach it: city-wide topics (get_data, get_trend, search) and single
    // things (describe, list). Adding data means adding topics, metrics or
    // list kinds; the tools stay the same (docs/chirpy.md, "Adding data").
    public sealed class Catalog
    {
        public const string GetDataTool = "get_data";
        public const string GetTrendTool = "get_trend";
        public const string SearchTool = "search";
        public const string DescribeTool = "describe";
        public const string ListTool = "list";

        // describe's target for whatever the player has selected in the game.
        public const string SelectedTarget = "selected";

        private readonly Dictionary<string, Topic> _topicsById;
        private readonly Dictionary<string, Metric> _metricsById;

        public IReadOnlyList<Topic> Topics { get; }
        public IEnumerable<Metric> Metrics => Topics.SelectMany(t => t.Metrics);

        // The topics get_data offers (see Topic.Listed).
        public IEnumerable<Topic> ListedTopics => Topics.Where(t => t.Listed);

        // The kinds of things list can enumerate (hospitals, schools, ...).
        public IReadOnlyList<ListKind> Kinds { get; }

        internal Catalog(List<Topic> topics, List<ListKind> kinds = null)
        {
            Topics = topics;
            Kinds = kinds ?? new List<ListKind>();
            _topicsById = topics.ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);
            _metricsById = topics.SelectMany(t => t.Metrics).ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        }

        // Listed topics only: unlisted ones are too big to read whole.
        public Topic GetTopic(string id) => id != null && _topicsById.TryGetValue(id.Trim(), out var topic) && topic.Listed ? topic : null;

        public Metric FindMetric(string id) => id != null && _metricsById.TryGetValue(id.Trim(), out var metric) ? metric : null;

        public ListKind GetKind(string id) => id == null ? null : Kinds.FirstOrDefault(k => string.Equals(k.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));

        // The tools' JSON schemas (OpenAI "tools" format). get_data lists every
        // topic so the model can pick one in a single call.
        public JArray BuildToolSchemas()
        {
            var listed = ListedTopics.ToList();
            var topicList = new StringBuilder();
            foreach (var topic in listed)
                topicList.Append($"\n- {topic.Id}: {topic.Description}");

            // The topic list sits on the parameter and search is worded as a
            // last resort: with the list in the tool description, Qwen3 1.7B
            // reached for search far more often (eval: 68% -> 85%).
            var tools = new JArray
            {
                Tool(GetDataTool,
                    "Look up the city's current numbers on one topic. Always try this first.",
                    new JObject
                    {
                        ["topic"] = new JObject
                        {
                            ["type"] = "string",
                            ["enum"] = new JArray(listed.Select(t => t.Id)),
                            ["description"] = "The topic closest to the question. One of:" + topicList,
                        },
                    },
                    "topic"),
                Tool(GetTrendTool,
                    "How a city statistic changed over recent in-game days: its current value, the change, and a short series. " +
                    "Use for questions about growth, decline or 'lately'. The metric is an id from a get_data result's trendAvailableFor " +
                    "(e.g. population, money, crimeRate) or a search result with hasHistory; if unsure, call search first.",
                    new JObject
                    {
                        ["metric"] = new JObject { ["type"] = "string" },
                        ["days"] = new JObject { ["type"] = "integer", ["description"] = "How many in-game days back to look (default 7)." },
                    },
                    "metric"),
                Tool(SearchTool,
                    "Last resort: only if NONE of get_data's topics covers the question. Finds a specific number by keywords and returns matches with their current values and ids.",
                    new JObject
                    {
                        ["text"] = new JObject { ["type"] = "string", ["description"] = "A few keywords, e.g. 'bus passengers' or 'garbage'." },
                    },
                    "text"),
                Tool(DescribeTool,
                    "Details about one specific thing in the city: a building, transit line, district or citizen. " +
                    "Use target 'selected' for what the player has selected (\"this building\", \"this line\"), or the thing's name, e.g. 'Bus line 3'.",
                    new JObject
                    {
                        ["target"] = new JObject { ["type"] = "string", ["description"] = "'selected', or the name of a line, district or named building." },
                    },
                    "target"),
            };
            if (Kinds.Count > 0)
            {
                var kindList = new StringBuilder();
                foreach (var kind in Kinds)
                    kindList.Append($"\n- {kind.Id}: {kind.Description}");
                tools.Add(Tool(ListTool,
                    "Every building of one kind with its key numbers, to find which ones have problems (e.g. which schools are full, which hospitals aren't working).",
                    new JObject
                    {
                        ["kind"] = new JObject
                        {
                            ["type"] = "string",
                            ["enum"] = new JArray(Kinds.Select(k => k.Id)),
                            ["description"] = "One of:" + kindList,
                        },
                    },
                    "kind"));
            }
            return tools;
        }

        private static JObject Tool(string name, string description, JObject properties, params string[] required) => new JObject
        {
            ["type"] = "function",
            ["function"] = new JObject
            {
                ["name"] = name,
                ["description"] = description,
                ["parameters"] = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = properties,
                    ["required"] = new JArray(required),
                },
            },
        };
    }
}
