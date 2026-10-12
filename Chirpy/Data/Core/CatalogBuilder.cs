using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Chirpy.Data
{
    // Declares topics and metrics so each reads like a table row:
    //   b.Topic("employment", "jobs and workers", "Jobs, workers and unemployment")
    //    .Metric("unemploymentRate", "% of working-age citizens without a job", Unit.Percent, () => ...);
    public sealed class CatalogBuilder
    {
        private readonly List<Topic> _topics = new List<Topic>();
        private readonly List<ListKind> _kinds = new List<ListKind>();

        public CatalogBuilder Kind(string id, string title, string description)
        {
            _kinds.Add(new ListKind { Id = id, Title = title, Description = description });
            return this;
        }

        public TopicBuilder Topic(string id, string title, string description, string notes = null, bool listed = true)
        {
            var topic = new Topic { Id = id, Title = title, Description = description, Notes = notes, Listed = listed };
            _topics.Add(topic);
            return new TopicBuilder(topic);
        }

        // Throws on duplicate topic or metric ids: they'd make get_data and
        // get_trend ambiguous.
        public Catalog Build()
        {
            var topicIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var metricIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var topic in _topics)
            {
                if (!topicIds.Add(topic.Id))
                    throw new InvalidOperationException($"Duplicate topic id '{topic.Id}'");
                foreach (var metric in topic.Metrics)
                {
                    if (!metricIds.Add(metric.Id))
                        throw new InvalidOperationException($"Duplicate metric id '{metric.Id}' (topic '{topic.Id}')");
                }
            }
            var kindIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kind in _kinds)
            {
                if (!kindIds.Add(kind.Id))
                    throw new InvalidOperationException($"Duplicate list kind '{kind.Id}'");
            }
            return new Catalog(_topics, _kinds);
        }
    }

    public sealed class TopicBuilder
    {
        private readonly Topic _topic;

        internal TopicBuilder(Topic topic)
        {
            _topic = topic;
        }

        // title defaults to the description; only metrics with history
        // (get_trend) show it in the chat.
        public TopicBuilder Metric(string id, string description, Unit unit, Func<JToken> read, TrendSource trend = null, string title = null)
        {
            _topic.Metrics.Add(new Metric
            {
                Id = id,
                Title = title ?? description,
                Description = description,
                Unit = unit,
                Read = read,
                Trend = trend,
                Topic = _topic,
            });
            return this;
        }

        public TopicBuilder Keywords(params string[] words)
        {
            _topic.Keywords.AddRange(words);
            return this;
        }

        public TopicBuilder Add(Metric metric)
        {
            metric.Topic = _topic;
            _topic.Metrics.Add(metric);
            return this;
        }
    }
}
