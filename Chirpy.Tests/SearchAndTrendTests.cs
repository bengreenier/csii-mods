using System.Linq;
using Chirpy.Data;
using Xunit;

namespace Chirpy.Tests
{
    public class SearchAndTrendTests
    {
        private static Catalog Sample()
        {
            var b = new CatalogBuilder();
            b.Topic("employment", "jobs and workers", "Jobs, workers and unemployment")
                .Metric("unemploymentRate", "Share of working-age residents without a job", Unit.Percent, () => 4.2)
                .Metric("freeJobs", "Open jobs by education level", Unit.Count, () => 10);
            b.Topic("statistics", "city statistics", "Every statistic the game tracks")
                .Metric("stat.passengerCountBus", "Bus passengers", Unit.Count, () => 99, title: "bus passengers")
                .Metric("stat.passengerCountTram", "Tram passengers", Unit.Count, () => 12, title: "tram passengers")
                .Metric("stat.population", "Residents", Unit.Count, () => 1000, title: "population")
                .Metric("stat.garbageProduced", "Garbage produced", Unit.Count, () => 5, title: "garbage");
            return b.Build();
        }

        [Fact]
        public void Search_ranks_name_matches_first()
        {
            var results = MetricSearch.Search(Sample().Metrics, "bus passengers", 5);
            Assert.Equal("stat.passengerCountBus", results[0].Id);
            Assert.Contains(results, m => m.Id == "stat.passengerCountTram");
        }

        [Fact]
        public void Search_matches_descriptions_and_ignores_stop_words()
        {
            var results = MetricSearch.Search(Sample().Metrics, "how many people have no job in my city", 3);
            Assert.Equal("unemploymentRate", results[0].Id);
            Assert.Empty(MetricSearch.Search(Sample().Metrics, "how many in my city", 3));
        }

        [Fact]
        public void Search_finds_prefixes()
        {
            var results = MetricSearch.Search(Sample().Metrics, "garb", 3);
            Assert.Equal("stat.garbageProduced", results[0].Id);
        }

        private static Catalog WithTopics()
        {
            var b = new CatalogBuilder();
            b.Topic("tourism", "tourism", "Tourists now and on average, the city's attractiveness, and hotel rooms used and total.")
                .Keywords("tourist", "tourists", "hotel", "hotels")
                .Metric("currentTourists", "Tourists in the city now", Unit.Count, () => 5, title: "tourists")
                .Metric("hotelRoomsUsed", "Hotel rooms in use", Unit.Count, () => 1);
            b.Topic("budget", "the budget", "Income by source (taxes, fees, exports...) and expenses by category.")
                .Metric("totalIncome", "All income", Unit.MoneyPerMonth, () => 1);
            b.Topic("resources", "goods and trade", "Goods the city's companies produce and consume, and the top imports and exports.")
                .Keywords("export", "exports", "import", "imports", "goods", "trade")
                .Metric("topImports", "Goods bought from outside the city", Unit.Raw, () => 1)
                .Metric("topExports", "Goods sold outside the city", Unit.Raw, () => 1);
            b.Topic("transport", "public transport", "Passengers on buses, trams and trains, and cycling.")
                .Metric("busPassengers", "Bus passengers", Unit.Count, () => 1, title: "bus passengers")
                .Metric("tramPassengers", "Tram passengers", Unit.Count, () => 1, title: "tram passengers");
            return b.Build();
        }

        [Theory]
        [InlineData("tourists", "tourism")]
        [InlineData("imports", "resources")]
        [InlineData("exports industry", "resources")]
        // In budget's description too, but a resources keyword (2026-10-11 eval miss).
        [InlineData("exports", "resources")]
        public void Words_naming_a_topic_find_the_topic(string text, string topic)
        {
            Assert.Equal(topic, MetricSearch.BestTopic(WithTopics().Topics, text)?.Id);
        }

        [Theory]
        [InlineData("bus passengers")]
        [InlineData("tram passengers")]
        public void A_specific_metric_beats_its_topic(string text)
        {
            Assert.Null(MetricSearch.BestTopic(WithTopics().Topics, text));
        }

        [Fact]
        public void Suggestions_prefer_containing_ids_then_close_spellings()
        {
            var metrics = Sample().Metrics.ToList();
            Assert.Equal("stat.population", MetricSearch.Suggest(metrics, "population", 3)[0]);
            Assert.Equal("stat.passengerCountBus", MetricSearch.Suggest(metrics, "stat.pasengerCountBus", 3)[0]);
        }

        [Fact]
        public void Trend_reports_change_over_the_requested_days()
        {
            var metric = Sample().FindMetric("stat.population");
            // 32 samples per day; 3 days of growth from 100 to 196.
            var samples = Enumerable.Range(0, 97).Select(i => 100L + i).ToArray();
            var trend = TrendSummary.Build(metric, samples, 32, 2);

            Assert.Equal(196, (long)trend["current"]);
            Assert.Equal(132, (long)trend["start"]);
            Assert.Equal(64, (long)trend["change"]);
            Assert.Equal(2.0, (double)trend["daysCovered"]);
            Assert.Equal(48.5, (double)trend["changePercent"]);
            var series = trend["series"].Select(t => (long)t).ToArray();
            Assert.Equal(TrendSummary.MaxPoints, series.Length);
            Assert.Equal(132, series.First());
            Assert.Equal(196, series.Last());
        }

        [Fact]
        public void Trend_with_short_history_uses_what_there_is()
        {
            var metric = Sample().FindMetric("stat.population");
            var trend = TrendSummary.Build(metric, new long[] { 5, 7 }, 32, 7);
            Assert.Equal(2, (long)trend["change"]);
            Assert.Equal(2, trend["series"].Count());
        }

        [Fact]
        public void Trend_without_samples_says_so()
        {
            var metric = Sample().FindMetric("stat.population");
            Assert.NotNull(TrendSummary.Build(metric, new long[0], 32, 7)["error"]);
        }

        [Fact]
        public void Downsample_keeps_first_and_last()
        {
            var values = Enumerable.Range(0, 100).Select(i => (long)i).ToArray();
            var points = TrendSummary.Downsample(values, 12);
            Assert.Equal(12, points.Length);
            Assert.Equal(0, points[0]);
            Assert.Equal(99, points[11]);
        }
    }
}
