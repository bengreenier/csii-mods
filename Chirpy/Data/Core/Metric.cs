using System;
using Newtonsoft.Json.Linq;

namespace Chirpy.Data
{
    // How a metric's value should be read. Sent to the model as a short
    // string next to the values, so it doesn't misread e.g. a fraction as a
    // percentage.
    public enum Unit
    {
        Count,
        Money,
        MoneyPerMonth,
        Percent,
        // A 0-100 score, like happiness or zone demand.
        Score0To100,
        Celsius,
        // 0 to 1.
        Fraction,
        // The game's own units, not documented (e.g. electricity).
        Raw,
        Text,
        // A list or object of values; its own fields say what they are.
        Mixed,
    }

    public static class Units
    {
        public static string Name(Unit unit)
        {
            switch (unit)
            {
                case Unit.Count: return "count";
                case Unit.Money: return "money";
                case Unit.MoneyPerMonth: return "money per month";
                case Unit.Percent: return "percent";
                case Unit.Score0To100: return "0-100";
                case Unit.Celsius: return "celsius";
                case Unit.Fraction: return "0-1";
                case Unit.Raw: return "game units";
                case Unit.Text: return "text";
                default: return "see fields";
            }
        }
    }

    // History for a metric: the game's samples, oldest first.
    public sealed class TrendSource
    {
        public Func<long[]> ReadSamples;
        public int SamplesPerDay;
    }

    public sealed class Metric
    {
        // Unique across the catalog; camelCase (e.g. "unemploymentRate", "stat.population").
        public string Id;
        // Short human name, shown in the chat ("Checked the trend of <title>").
        public string Title;
        public string Description;
        public Unit Unit;
        // Called on the main thread. Throwing is fine: the reader reports it.
        public Func<JToken> Read;
        // Null when the game keeps no history for it.
        public TrendSource Trend;

        // Set when the metric is added to a topic.
        public Topic Topic { get; internal set; }
    }
}
