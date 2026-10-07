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

        public readonly List<Metric> Metrics = new List<Metric>();
    }
}
