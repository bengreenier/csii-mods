using System.Linq;
using Chirpy.Data;
using Xunit;

namespace Chirpy.Tests
{
    // The rules the evaluation relies on, checked without a model.
    public class RouterTests
    {
        private static Catalog Sample()
        {
            var b = new CatalogBuilder();
            b.Topic("city", "the city overview", "Overview: name, population, money.").Keywords("treasury", "summary").Metric("population", "Residents", Unit.Count, () => 1);
            b.Topic("budget", "the budget", "Income by source (taxes, fees, exports...) and expenses by category.").Keywords("income", "expenses", "spending").Metric("totalIncome", "Income", Unit.Count, () => 1);
            b.Topic("services", "city services", "Every city service (healthcare, education, police...): budget, efficiency, upkeep.").Keywords("service", "upkeep").Metric("services", "Services", Unit.Mixed, () => 1);
            b.Topic("weather", "the weather", "Season, temperature, rain or snow.").Keywords("rain", "snow", "season").Metric("season", "Season", Unit.Text, () => "Summer");
            b.Topic("resources", "goods and trade", "Goods produced and consumed, top imports and exports.").Keywords("export", "exports", "exporting", "goods").Metric("topExports", "Exports", Unit.Raw, () => 1);
            b.Topic("schools", "schools", "Students vs student places at every school level.").Keywords("school", "university").Metric("college", "College", Unit.Count, () => 1);
            b.Kind("schools", "schools", "Schools: students vs capacity")
             .Kind("water", "water pumps", "Water pumps")
             .Kind("lines", "transit lines and routes", "Lines");
            return b.Build();
        }

        private static string[] Route(string question, bool selection = false, string[] names = null) =>
            Router.Route(Sample(), question, selection, names).Select(l => l.ToString()).ToArray();

        [Theory]
        [InlineData("Why is this building abandoned?")]
        [InlineData("How many people live here?")]
        [InlineData("What's wrong with the building I selected?")]
        public void Selection_words_describe_the_selection(string question) =>
            Assert.Contains("describe(selected)", Route(question, selection: true));

        [Theory]
        [InlineData("Has the treasury grown this week?")]
        [InlineData("Is it going to rain?")]
        public void Time_phrases_and_plain_it_are_not_the_selection(string question) =>
            Assert.DoesNotContain("describe(selected)", Route(question, selection: true));

        [Fact]
        public void A_known_name_in_the_question_is_described()
        {
            var lookups = Route("How is bus line 3 doing?", names: new[] { "Bus line 3", "Bus line 30", "Main" });
            Assert.Equal("describe(Bus line 3)", lookups[0]);
            // Whole words only: "line 3" isn't "line 30".
            Assert.Equal("describe(Bus line 30)", Route("And bus line 30?", names: new[] { "Bus line 3", "Bus line 30" })[0]);
        }

        [Fact]
        public void A_question_about_one_thing_only_describes_it()
        {
            Assert.Equal(new[] { "describe(selected)" }, Route("How is traffic on this road?", selection: true));
            Assert.Equal(new[] { "describe(Bus line 3)" }, Route("Is Bus line 3 losing money?", names: new[] { "Bus line 3" }));
        }

        [Fact]
        public void A_plain_here_keeps_city_wide_lookups()
        {
            Assert.Contains("get_data(weather)", Route("Does it rain much here?", selection: true));
            Assert.DoesNotContain("describe(selected)", Route("Is the weather good here in general?", selection: true));
            Assert.False(Router.ClearlyAboutSelection("Does it snow here?"));
            Assert.True(Router.ClearlyAboutSelection("Why is this building abandoned?"));
        }

        [Theory]
        [InlineData("Which of my schools are full?", "list(schools)")]
        [InlineData("Is my water pump polluted?", "list(water)")]
        [InlineData("Which routes need more buses?", "list(lines)")]
        public void Naming_a_kind_lists_it(string question, string expected) =>
            Assert.Contains(expected, Route(question));

        [Theory]
        [InlineData("Is it going to rain?", "get_data(weather)")]
        [InlineData("Is my industry exporting anything?", "get_data(resources)")]
        [InlineData("Has the treasury grown this week?", "get_data(city)")]
        [InlineData("Is my healthcare budget too low?", "get_data(services)")]
        public void Keywords_and_descriptions_pick_the_topic(string question, string expected) =>
            Assert.Contains(expected, Route(question));

        [Fact]
        public void Nothing_specific_routes_nothing() =>
            Assert.Empty(Route("Hello there!"));

        [Fact]
        public void At_most_two_lookups()
        {
            var lookups = Route("Which schools here are full of students?", selection: true);
            Assert.True(lookups.Length <= Router.MaxLookups);
        }
    }
}
