using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Chirpy.Data
{
    // Turns a statistic's samples into something a small model can talk
    // about: where it is, where it was, the change, and a few points.
    public static class TrendSummary
    {
        public const int MaxPoints = 12;
        public const int DefaultDays = 7;
        public const int MaxDays = 60;

        // samples: oldest first. days: how far back to look.
        public static JObject Build(Metric metric, long[] samples, int samplesPerDay, int days)
        {
            days = Math.Max(1, Math.Min(days, MaxDays));
            var result = new JObject
            {
                ["metric"] = metric.Id,
                ["description"] = metric.Description,
                ["unit"] = Units.Name(metric.Unit),
            };
            if (samples == null || samples.Length == 0)
            {
                result["error"] = "The game has no history for this yet.";
                return result;
            }

            var perDay = Math.Max(1, samplesPerDay);
            var wanted = days * perDay + 1;
            var window = samples.Skip(Math.Max(0, samples.Length - wanted)).ToArray();
            var first = window[0];
            var last = window[window.Length - 1];

            result["current"] = last;
            result["daysCovered"] = Math.Round((window.Length - 1) / (double)perDay, 1);
            result["start"] = first;
            result["change"] = last - first;
            if (first != 0)
                result["changePercent"] = Math.Round(100.0 * (last - first) / Math.Abs((double)first), 1);
            result["min"] = window.Min();
            result["max"] = window.Max();
            result["series"] = new JArray(Downsample(window, MaxPoints).Cast<object>().ToArray());
            return result;
        }

        // Evenly spaced points, always keeping the first and last.
        public static long[] Downsample(long[] values, int max)
        {
            if (values.Length <= max) return values;
            var result = new long[max];
            for (var i = 0; i < max; i++)
                result[i] = values[(int)Math.Round(i * (values.Length - 1) / (double)(max - 1))];
            return result;
        }
    }
}
