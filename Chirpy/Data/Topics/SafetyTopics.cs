using Chirpy.Data.Sources;
using Game.City;

namespace Chirpy.Data.Topics
{
    // Curated from the game's statistics (the same series as the Statistics
    // panel), so each value also has history for get_trend.
    public static class SafetyTopics
    {
        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("crime", "crime",
                    "Crime rate, crimes committed and criminals escaping arrest.",
                    "The crime rate is the game's own scale (as in the Statistics panel). For police coverage see the services topic.")
                .Metric("crimeRate", "Crime rate", Unit.Raw, () => StatisticsSource.Latest(g, StatisticType.CrimeRate),
                    StatisticsSource.Trend(g, StatisticType.CrimeRate), "crime rate")
                .Metric("crimes", "Crimes committed", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.CrimeCount),
                    StatisticsSource.Trend(g, StatisticType.CrimeCount), "crimes")
                .Metric("escapedArrests", "Criminals who escaped arrest", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.EscapedArrestCount),
                    StatisticsSource.Trend(g, StatisticType.EscapedArrestCount), "escaped arrests");
        }
    }
}
