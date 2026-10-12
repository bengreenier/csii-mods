using System.Collections.Generic;

namespace Chirpy.Data
{
    // A group of related metrics; the unit the model asks for with get_data.
    public sealed class Topic
    {
        // Lower-case id, the value of get_data's "topic" enum.
        public string Id;
        // Shown in the chat: "Checked <title>".
        public string Title;
        // One line, listed in get_data's description: what questions this answers.
        public string Description;
        // Sent with the data when set, e.g. "Money values are per in-game month."
        public string Notes;
        // False for catch-all topics too big to read whole (statistics): they
        // stay out of get_data's list and aren't returned whole by search,
        // but their metrics are searchable and work with get_trend.
        public bool Listed = true;

        // Extra words that route a question here (Router), for everyday
        // phrasings the description doesn't use: "rain" for weather, "unhappy"
        // for happiness. Not sent to the model.
        public readonly List<string> Keywords = new List<string>();

        public readonly List<Metric> Metrics = new List<Metric>();
    }
}
