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
                // Still reachable one by one through search.
                result["omitted"] = omitted;
            }
            // Tells the model which values get_trend can follow over time, so a
            // "is it growing?" question can go on from here.
            var withHistory = topic.Metrics.Where(m => m.Trend != null).Select(m => m.Id).Take(MaxArrayItems).ToList();
            if (withHistory.Count > 0)
                result["trendAvailableFor"] = new JArray(withHistory);
            return result;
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

        private static JToken Cap(JToken token)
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
