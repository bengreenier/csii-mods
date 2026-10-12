using System;
using System.Linq;
using Chirpy.Data;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Chirpy.Tests
{
    public class CatalogTests
    {
        private static Catalog Sample()
        {
            var b = new CatalogBuilder();
            b.Topic("city", "the city overview", "Overview of the city")
                .Metric("population", "Residents", Unit.Count, () => 1234)
                .Metric("money", "Money in the treasury", Unit.Money, () => 5000);
            b.Topic("employment", "jobs and workers", "Jobs, workers and unemployment", "Rates are percent.")
                .Metric("unemploymentRate", "Share of working-age residents without a job", Unit.Percent, () => 4.2)
                .Metric("broken", "Always fails", Unit.Count, () => throw new InvalidOperationException("no data"));
            b.Topic("statistics", "city statistics", "Every statistic the game tracks")
                .Metric("stat.passengerCountBus", "Bus passengers", Unit.Count, () => 99,
                    new TrendSource { ReadSamples = () => new long[] { 1, 2, 3 }, SamplesPerDay = 32 }, "bus passengers");
            return b.Build();
        }

        [Fact]
        public void Schemas_have_three_tools_and_list_every_topic()
        {
            var schemas = Sample().BuildToolSchemas();

            // No list kinds registered: no list tool.
            Assert.Equal(new[] { Catalog.GetDataTool, Catalog.GetTrendTool, Catalog.SearchTool, Catalog.DescribeTool },
                schemas.Select(t => (string)t["function"]["name"]));

            var getData = schemas[0]["function"];
            Assert.Equal(new[] { "city", "employment", "statistics" }, getData["parameters"]["properties"]["topic"]["enum"].Select(t => (string)t));
            var topicParam = getData["parameters"]["properties"]["topic"];
            Assert.Contains("- employment: Jobs, workers and unemployment", (string)topicParam["description"]);
            Assert.Contains("Last resort", (string)schemas[2]["function"]["description"]);
            Assert.Equal("topic", (string)getData["parameters"]["required"][0]);
        }

        [Fact]
        public void List_kinds_add_the_list_tool_with_its_enum()
        {
            var b = new CatalogBuilder();
            b.Topic("city", "city", "City").Metric("population", "Residents", Unit.Count, () => 1);
            b.Kind("schools", "schools", "Schools: students vs capacity").Kind("hospitals", "hospitals", "Hospitals: patients vs capacity");
            var catalog = b.Build();
            var list = catalog.BuildToolSchemas().Last()["function"];

            Assert.Equal(Catalog.ListTool, (string)list["name"]);
            Assert.Equal(new[] { "schools", "hospitals" }, list["parameters"]["properties"]["kind"]["enum"].Select(t => (string)t));
            Assert.Contains("- schools: Schools: students vs capacity", (string)list["parameters"]["properties"]["kind"]["description"]);
            Assert.Equal("hospitals", catalog.GetKind(" Hospitals ").Id);
            Assert.Null(catalog.GetKind("parks"));
        }

        [Fact]
        public void Duplicate_list_kinds_are_rejected()
        {
            var b = new CatalogBuilder();
            b.Kind("schools", "a", "a").Kind("Schools", "b", "b");
            Assert.Throws<InvalidOperationException>(() => b.Build());
        }

        [Fact]
        public void Duplicate_metric_ids_are_rejected()
        {
            var b = new CatalogBuilder();
            b.Topic("a", "a", "a").Metric("x", "x", Unit.Count, () => 1);
            b.Topic("b", "b", "b").Metric("X", "x", Unit.Count, () => 1);
            Assert.Throws<InvalidOperationException>(() => b.Build());
        }

        [Fact]
        public void Duplicate_topic_ids_are_rejected()
        {
            var b = new CatalogBuilder();
            b.Topic("a", "a", "a");
            b.Topic("A", "a", "a");
            Assert.Throws<InvalidOperationException>(() => b.Build());
        }

        [Fact]
        public void Lookups_ignore_case_and_spaces()
        {
            var catalog = Sample();
            Assert.Equal("employment", catalog.GetTopic(" Employment ").Id);
            Assert.Equal("population", catalog.FindMetric("POPULATION").Id);
            Assert.Null(catalog.GetTopic("nope"));
            Assert.Null(catalog.FindMetric(null));
            Assert.Equal("city", catalog.FindMetric("money").Topic.Id);
        }
    }
}
