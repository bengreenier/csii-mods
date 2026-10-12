using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Chirpy.Data
{
    // Reads metrics into the JSON the model gets. One failing metric becomes
    // an error entry instead of failing the topic, and output is capped so a
    // big topic can't flood a small model's context.
    public static class TopicReader
    {
        // Characters of JSON per result, roughly 800 tokens.
        public const int MaxChars = 3000;

        // Longer lists keep their first items and say how many were cut.
        public const int MaxArrayItems = 20;

        // {"topic":..,"notes":..,"values":{id:value},"units":{id:unit},"omitted":[ids]}
        public static JObject Read(Topic topic, Action<Metric, Exception> onError = null)
        {
            var values = new JObject();
            var units = new JObject();
            var omitted = new JArray();
            var size = 0;

            foreach (var metric in topic.Metrics)
            {
                var value = ReadValue(metric, onError);
                var length = value.ToString(Formatting.None).Length + metric.Id.Length + 4;
                if (size + length > MaxChars && values.Count > 0)
                {
                    omitted.Add(metric.Id);
                    continue;
                }
                size += length;
                values[metric.Id] = value;
                if (value.Type != JTokenType.Object || value["error"] == null)
                    units[metric.Id] = Units.Name(metric.Unit);
            }

            var result = new JObject { ["topic"] = topic.Id };
            if (!string.IsNullOrEmpty(topic.Notes)) result["notes"] = topic.Notes;
            result["values"] = values;
            result["units"] = units;
            if (omitted.Count > 0)
            {
                // Still reachable one by one through search. Capped like any list.
                result["omitted"] = Cap(omitted);
            }
            // For values with history: their change over the last few in-game
            // days, so "is it growing?" is answerable from this one call (small
            // models tend to answer from what they have rather than call
            // get_trend), and which ids get_trend can follow for more.
            var withHistory = topic.Metrics.Where(m => m.Trend != null).Take(MaxArrayItems).ToList();
            if (withHistory.Count > 0)
            {
                var changes = new JObject();
                foreach (var metric in withHistory)
                {
                    var change = RecentChange(metric, onError);
                    if (change != null) changes[metric.Id] = change;
                }
                if (changes.Count > 0)
                    result[$"changeOverLast{TrendSummary.DefaultDays}Days"] = changes;
                result["trendAvailableFor"] = new JArray(withHistory.Select(m => m.Id));
            }
            return result;
        }

        // {"change": n, "percent": p} over TrendSummary.DefaultDays, or null.
        private static JToken RecentChange(Metric metric, Action<Metric, Exception> onError)
        {
            try
            {
                var summary = TrendSummary.Build(metric, metric.Trend.ReadSamples(), metric.Trend.SamplesPerDay, TrendSummary.DefaultDays);
                if (summary["change"] == null) return null;
                var change = new JObject { ["change"] = summary["change"] };
                if (summary["changePercent"] != null) change["percent"] = summary["changePercent"];
                return change;
            }
            catch (Exception e)
            {
                onError?.Invoke(metric, e);
                return null;
            }
        }

        // A metric's value with long lists cut, or {"error": ...}.
        public static JToken ReadValue(Metric metric, Action<Metric, Exception> onError = null)
        {
            try
            {
                return Cap(metric.Read() ?? JValue.CreateNull());
            }
            catch (Exception e)
            {
                onError?.Invoke(metric, e);
                return new JObject { ["error"] = e.Message };
            }
        }

        // Long lists cut to MaxArrayItems plus a count of the rest, at any depth.
        public static JToken Cap(JToken token)
        {
            switch (token)
            {
                case JArray array:
                {
                    var capped = new JArray(array.Take(MaxArrayItems).Select(Cap));
                    if (array.Count > MaxArrayItems)
                        capped.Add($"...and {array.Count - MaxArrayItems} more");
                    return capped;
                }
                case JObject obj:
                {
                    var capped = new JObject();
                    foreach (var property in obj.Properties())
                        capped[property.Name] = Cap(property.Value);
                    return capped;
                }
                default:
                    return token;
            }
        }
    }
}
