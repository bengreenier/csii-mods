using System;
using System.Linq;
using Chirpy.Data;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Chirpy.Tests
{
    public class TopicReaderTests
    {
        [Fact]
        public void A_failing_metric_becomes_an_error_and_the_rest_are_read()
        {
            var b = new CatalogBuilder();
            b.Topic("employment", "jobs", "Jobs", "Rates are percent.")
                .Metric("unemploymentRate", "Unemployment", Unit.Percent, () => 4.2)
                .Metric("broken", "Always fails", Unit.Count, () => throw new InvalidOperationException("no data"));
            var topic = b.Build().GetTopic("employment");

            Metric failed = null;
            var result = TopicReader.Read(topic, (m, e) => failed = m);

            Assert.Equal("employment", (string)result["topic"]);
            Assert.Equal("Rates are percent.", (string)result["notes"]);
            Assert.Equal(4.2, (double)result["values"]["unemploymentRate"]);
            Assert.Equal("percent", (string)result["units"]["unemploymentRate"]);
            Assert.Equal("no data", (string)result["values"]["broken"]["error"]);
            Assert.Null(result["units"]["broken"]);
            Assert.Equal("broken", failed.Id);
        }

        [Fact]
        public void Metrics_with_history_are_listed_for_get_trend()
        {
            var b = new CatalogBuilder();
            b.Topic("t", "t", "t")
                .Metric("withHistory", "Has history", Unit.Count, () => 1, new TrendSource { ReadSamples = () => new long[] { 1 }, SamplesPerDay = 32 })
                .Metric("plain", "No history", Unit.Count, () => 2);
            var result = TopicReader.Read(b.Build().GetTopic("t"));
            Assert.Equal(new[] { "withHistory" }, result["trendAvailableFor"].Select(t => (string)t));
            // One sample: no change yet.
            Assert.Equal(0, (long)result["changeOverLast7Days"]["withHistory"]["change"]);

            var none = new CatalogBuilder();
            none.Topic("u", "u", "u").Metric("plain", "No history", Unit.Count, () => 2);
            Assert.Null(TopicReader.Read(none.Build().GetTopic("u"))["trendAvailableFor"]);
        }

        [Fact]
        public void Recent_change_covers_the_default_days()
        {
            var b = new CatalogBuilder();
            // 32 samples a day for 10 days, +1 each sample.
            var samples = Enumerable.Range(0, 321).Select(i => 1000L + i).ToArray();
            b.Topic("t", "t", "t").Metric("population", "Residents", Unit.Count, () => 1320,
                new TrendSource { ReadSamples = () => samples, SamplesPerDay = 32 });
            var change = TopicReader.Read(b.Build().GetTopic("t"))["changeOverLast7Days"]["population"];
            Assert.Equal(7 * 32, (long)change["change"]);
            Assert.Equal(20.4, (double)change["percent"]);
        }

        [Fact]
        public void A_failing_history_leaves_the_value()
        {
            var b = new CatalogBuilder();
            b.Topic("t", "t", "t").Metric("x", "X", Unit.Count, () => 5,
                new TrendSource { ReadSamples = () => throw new InvalidOperationException("no history"), SamplesPerDay = 32 });
            var result = TopicReader.Read(b.Build().GetTopic("t"));
            Assert.Equal(5, (int)result["values"]["x"]);
            Assert.Null(result["changeOverLast7Days"]);
            Assert.Equal("x", (string)result["trendAvailableFor"][0]);
        }

        [Fact]
        public void Long_lists_are_cut_with_a_count_of_the_rest()
        {
            var b = new CatalogBuilder();
            b.Topic("t", "t", "t").Metric("list", "A long list", Unit.Mixed, () => new JArray(Enumerable.Range(0, 50)));
            var list = (JArray)TopicReader.Read(b.Build().GetTopic("t"))["values"]["list"];

            Assert.Equal(TopicReader.MaxArrayItems + 1, list.Count);
            Assert.Equal("...and 30 more", (string)list.Last);
        }

        [Fact]
        public void Output_is_capped_and_cut_metrics_are_named()
        {
            var b = new CatalogBuilder();
            var topic = b.Topic("big", "big", "Lots of data");
            var text = new string('x', 900);
            for (var i = 0; i < 10; i++)
                topic.Metric($"m{i}", "Big text", Unit.Text, () => text);
            var result = TopicReader.Read(b.Build().GetTopic("big"));

            Assert.True(result.ToString(Formatting.None).Length < TopicReader.MaxChars + 1000);
            var omitted = (JArray)result["omitted"];
            Assert.NotNull(omitted);
            Assert.Equal(10, ((JObject)result["values"]).Count + omitted.Count);
            Assert.Equal("m0", ((JObject)result["values"]).Properties().First().Name);
        }

        [Fact]
        public void A_single_oversized_metric_is_still_returned()
        {
            var b = new CatalogBuilder();
            b.Topic("t", "t", "t").Metric("huge", "Huge", Unit.Text, () => new string('x', TopicReader.MaxChars * 2));
            var result = TopicReader.Read(b.Build().GetTopic("t"));
            Assert.NotNull(result["values"]["huge"]);
            Assert.Null(result["omitted"]);
        }
    }
}
