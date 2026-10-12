using Chirpy.Data.Sources;
using Game.Buildings;
using Game.Citizens;
using Game.City;
using Game.Prefabs;
using Newtonsoft.Json.Linq;
using Unity.Collections;

namespace Chirpy.Data.Topics
{
    // Crime statistics (with history for get_trend) plus vanilla's police
    // info view (PoliceInfoviewUISystem), recomputed: criminals, jail and
    // prison space, and buildings' average crime probability.
    public static class SafetyTopics
    {
        private struct Police
        {
            public int CrimeProducers;
            public float CrimeProbabilitySum;
            public int Criminals;
            public int Arrested;
            public int Prisoners;
            public int InJail;
            public int JailCapacity;
            public int InPrison;
            public int PrisonCapacity;
        }

        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("crime", "crime and police",
                    "Crime rate, crimes committed, criminals escaping arrest, criminals, and police jail and prison space.",
                    "The crime rate is the game's own scale (as in the Statistics panel). Full jails or prisons mean arrested criminals have nowhere to go. " +
                    "Police budgets and staff are in the services topic.")
                .Keywords("crime", "criminal", "criminals", "police", "jail", "jails", "prison", "prisons", "safe", "safety", "arrest", "robbery", "robberies", "robbed", "theft", "thefts", "stolen", "burglary")
                .Metric("crimeRate", "Crime rate", Unit.Raw, () => StatisticsSource.Latest(g, StatisticType.CrimeRate),
                    StatisticsSource.Trend(g, StatisticType.CrimeRate), "crime rate")
                .Metric("crimes", "Crimes committed", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.CrimeCount),
                    StatisticsSource.Trend(g, StatisticType.CrimeCount), "crimes")
                .Metric("escapedArrests", "Criminals who escaped arrest", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.EscapedArrestCount),
                    StatisticsSource.Trend(g, StatisticType.EscapedArrestCount), "escaped arrests")
                .Metric("criminals", "Citizens who are criminals", Unit.Count, () => Read(g).Criminals)
                .Metric("arrestedCriminals", "Arrested criminals not yet sentenced", Unit.Count, () => Read(g).Arrested)
                .Metric("prisoners", "Sentenced prisoners", Unit.Count, () => Read(g).Prisoners)
                .Metric("jail", "People held in police station jails, and jail capacity", Unit.Count,
                    () => new JObject { ["held"] = Read(g).InJail, ["capacity"] = Read(g).JailCapacity, ["percentFull"] = GameData.PercentFull(Read(g).InJail, Read(g).JailCapacity) })
                .Metric("prison", "People in prisons, and prison capacity", Unit.Count,
                    () => new JObject { ["held"] = Read(g).InPrison, ["capacity"] = Read(g).PrisonCapacity, ["percentFull"] = GameData.PercentFull(Read(g).InPrison, Read(g).PrisonCapacity) })
                .Metric("averageCrimeProbability", "Average chance of crime per building (the game's scale; higher is worse)", Unit.Raw, () =>
                {
                    var police = Read(g);
                    return police.CrimeProducers > 0 ? GameData.Round(police.CrimeProbabilitySum / police.CrimeProducers) : 0;
                });
        }

        private static Police Read(GameData g) => g.PerRead("police", () =>
        {
            var result = new Police();

            using (var stations = g.PoliceStationQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (var station in stations)
                {
                    if (g.Efficiency(station) == 0f) continue;
                    result.JailCapacity += g.PrefabDataWithUpgrades<PoliceStationData>(station).m_JailCapacity;
                    result.InJail += g.BufferLength<Occupant>(station);
                }
            }

            using (var prisons = g.PrisonQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (var prison in prisons)
                {
                    if (g.Efficiency(prison) == 0f) continue;
                    result.PrisonCapacity += g.PrefabDataWithUpgrades<PrisonData>(prison).m_PrisonerCapacity;
                    result.InPrison += g.BufferLength<Occupant>(prison);
                }
            }

            using (var producers = g.CrimeProducerQuery.ToComponentDataArray<CrimeProducer>(Allocator.Temp))
            {
                foreach (var producer in producers)
                {
                    result.CrimeProducers++;
                    result.CrimeProbabilitySum += producer.m_Crime;
                }
            }

            using (var criminals = g.CriminalQuery.ToComponentDataArray<Criminal>(Allocator.Temp))
            {
                result.Criminals = criminals.Length;
                foreach (var criminal in criminals)
                {
                    if ((criminal.m_Flags & (CriminalFlags.Prisoner | CriminalFlags.Sentenced)) != 0) result.Prisoners++;
                    else if ((criminal.m_Flags & CriminalFlags.Arrested) != 0) result.Arrested++;
                }
            }
            return result;
        });
    }
}
