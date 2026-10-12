using System.Linq;
using Chirpy.Data;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Chirpy.Tests
{
    // The real catalog has a catch-all "statistics" topic: ~150 series and a
    // description naming many of them. It must never swallow searches or be
    // read whole (it'd be cut off at the cap in arbitrary order).
    public class CatchAllTopicTests
    {
        private static Catalog RealisticCatalog()
        {
            var b = new CatalogBuilder();
            b.Topic("tourism", "tourism", "Tourists now and on average, the city's attractiveness, and hotel rooms used and total.")
                .Keywords("tourist", "tourists")
                .Metric("currentTourists", "Tourists in the city now", Unit.Count, () => 5, title: "tourists");
            b.Topic("crime", "crime", "Crime rate, crimes committed and criminals escaping arrest.")
                .Keywords("crime", "police")
                .Metric("crimeRate", "Crime rate", Unit.Raw, () => 3, title: "crime rate");

            var stats = b.Topic("statistics", "city statistics",
                "Every series from the game's Statistics panel (crime, births and deaths, passengers by transport type, tourists, mail, " +
                "workers by service, education...): latest values.",
                listed: false);
            stats.Metric("stat.birthRate", "Birth Rate (per in-game day)", Unit.Count, () => 7, title: "Birth Rate");
            stats.Metric("stat.deathRate", "Death Rate (per in-game day)", Unit.Count, () => 2, title: "Death Rate");
            stats.Metric("stat.collectedMail", "Collected Mail (per in-game day)", Unit.Count, () => 40, title: "Collected Mail");
            stats.Metric("stat.deliveredMail", "Delivered Mail (per in-game day)", Unit.Count, () => 38, title: "Delivered Mail");
            stats.Metric("stat.crimeRate", "Crime Rate (current)", Unit.Count, () => 3, title: "Crime Rate");
            for (var i = 0; i < 150; i++)
                stats.Metric($"stat.series{i}", $"Series {i} (current)", Unit.Count, () => i, title: $"Series {i}");
            return b.Build();
        }

        [Fact]
        public void Unlisted_topics_are_left_out_of_get_data()
        {
            var catalog = RealisticCatalog();
            var topicEnum = catalog.BuildToolSchemas()[0]["function"]["parameters"]["properties"]["topic"]["enum"].Select(t => (string)t);
            Assert.DoesNotContain("statistics", topicEnum);
            Assert.Null(catalog.GetTopic("statistics"));
            // Its metrics are still there for search and get_trend.
            Assert.NotNull(catalog.FindMetric("stat.birthRate"));
        }

        [Theory]
        [InlineData("births and deaths", "stat.birthRate")]
        [InlineData("mail", "stat.collectedMail")]
        public void Searches_for_catch_all_series_return_the_series(string text, string expected)
        {
            var catalog = RealisticCatalog();
            Assert.Null(MetricSearch.BestTopic(catalog.Topics, text));
            var results = MetricSearch.Search(catalog.Metrics, text, 10);
            Assert.Contains(results.Take(2), m => m.Id == expected);
            Assert.DoesNotContain(results, m => m.Id.StartsWith("stat.series"));
        }

        [Fact]
        public void Topics_named_in_the_catch_all_description_still_win_their_words()
        {
            var catalog = RealisticCatalog();
            Assert.Equal("tourism", MetricSearch.BestTopic(catalog.Topics, "tourists")?.Id);
            Assert.Equal("crime", MetricSearch.BestTopic(catalog.Topics, "crime")?.Id);
        }

        [Fact]
        public void The_omitted_list_is_capped_too()
        {
            var b = new CatalogBuilder();
            var topic = b.Topic("big", "big", "Lots");
            var text = new string('x', 500);
            for (var i = 0; i < 150; i++)
                topic.Metric($"m{i}", "Big", Unit.Text, () => text);
            var omitted = (JArray)TopicReader.Read(b.Build().Topics[0])["omitted"];
            Assert.Equal(TopicReader.MaxArrayItems + 1, omitted.Count);
            Assert.StartsWith("...and", (string)omitted.Last);
        }
    }
}
