using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Game.City;
using Game.Prefabs;
using Game.Simulation;
using Unity.Collections;

namespace Chirpy.Data.Sources
{
    // Every series in the game's Statistics panel becomes a metric with
    // history (get_trend), registered from the statistics prefabs, so DLC and
    // mod statistics appear by themselves. Values follow vanilla's
    // StatisticsUISystem.GetStatisticData: the samples' m_TotalValue after
    // CompleteWriters, and Wellbeing and Health divided by population.
    public static class StatisticsSource
    {
        // Samples per in-game day: one every 8192 frames
        // (CityStatisticsSystem.GetSampleFrameIndex, kUpdatesPerDay).
        public const int SamplesPerDay = CityStatisticsSystem.kUpdatesPerDay;

        public static void Register(CatalogBuilder b, GameData g)
        {
            var topic = b.Topic("statistics", "city statistics",
                "Every series from the game's Statistics panel (crime, births and deaths, passengers by transport type, tourists, mail, " +
                "workers by service, education...): latest values. For one specific number use search; for change over time use get_trend.",
                "Latest sample of each statistic. Ids starting with stat. work with get_trend.",
                listed: false);

            // Without a game (only the tool schemas wanted) the topic stays
            // empty. Kept in its own method so declaring the topic touches no
            // game types.
            if (g != null) AddPrefabMetrics(topic, g);
        }

        private static void AddPrefabMetrics(TopicBuilder topic, GameData g)
        {
            // Before prefabs load the topic is empty; it's rebuilt after each load.
            if (g.StatisticsPrefabQuery.IsEmptyIgnoreFilter) return;

            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var prefabs = g.StatisticsPrefabQuery.ToComponentDataArray<PrefabData>(Allocator.Temp))
            {
                foreach (var prefabData in prefabs)
                {
                    if (!g.Prefabs.TryGetPrefab(prefabData, out StatisticsPrefab prefab)) continue;
                    var type = prefab.m_StatisticsType;
                    // Trade is in resource units that vanilla converts with market
                    // prices (ResourceSystem); left out rather than half right.
                    if (type == StatisticType.Trade || type == StatisticType.Invalid || type == StatisticType.Count) continue;

                    if (prefab is ParametricStatistic parametric)
                    {
                        foreach (var parameter in parametric.GetParameters())
                            Add(topic, g, ids, prefab, type, parameter.m_Value, prefab.name + parametric.GetParameterName(parameter.m_Value));
                    }
                    else
                    {
                        Add(topic, g, ids, prefab, type, 0, prefab.name);
                    }
                }
            }
        }

        private static void Add(TopicBuilder topic, GameData g, HashSet<string> ids, StatisticsPrefab prefab, StatisticType type, int parameter, string key)
        {
            var id = UniqueId("stat." + CamelCase(key), ids);
            var title = GameData.Localize($"StatisticsPanel.STAT_TITLE[{key}]", Words(key));
            topic.Metric(id, $"{title} ({Collection(prefab.m_CollectionType)})", UnitOf(prefab.m_UnitType),
                () => Latest(g, type, parameter),
                new TrendSource { ReadSamples = () => Samples(g, type, parameter), SamplesPerDay = SamplesPerDay },
                title);
        }

        // History for a curated metric backed by a game statistic, e.g. the
        // city topic's population. Its value can still come from elsewhere.
        public static TrendSource Trend(GameData g, StatisticType type, int parameter = 0) =>
            new TrendSource { ReadSamples = () => Samples(g, type, parameter), SamplesPerDay = SamplesPerDay };

        // The latest sample, as the Statistics panel shows it.
        public static long Latest(GameData g, StatisticType type, int parameter = 0)
        {
            var samples = Samples(g, type, parameter);
            return samples.Length > 0 ? samples[samples.Length - 1] : 0;
        }

        // Oldest first, as the Statistics panel plots them.
        public static long[] Samples(GameData g, StatisticType type, int parameter)
        {
            g.Statistics.CompleteWriters();
            var values = ToArray(g.Statistics.GetStatisticDataArrayLong(type, parameter));
            if (type != StatisticType.Wellbeing && type != StatisticType.Health) return values;

            // Stored as a sum over citizens; the panel shows the average.
            var population = ToArray(g.Statistics.GetStatisticDataArrayLong(StatisticType.Population));
            for (var i = 1; i <= values.Length; i++)
            {
                var p = i <= population.Length ? population[population.Length - i] : 0;
                if (p > 0) values[values.Length - i] /= p;
            }
            return values;
        }

        private static long[] ToArray(NativeArray<long> array)
        {
            try
            {
                return array.ToArray();
            }
            finally
            {
                array.Dispose();
            }
        }

        private static Unit UnitOf(StatisticUnitType unit)
        {
            switch (unit)
            {
                case StatisticUnitType.Money: return Unit.Money;
                case StatisticUnitType.Percent: return Unit.Percent;
                // Weight's unit isn't documented (tons in the panel, unchecked).
                case StatisticUnitType.Weight: return Unit.Raw;
                default: return Unit.Count;
            }
        }

        private static string Collection(StatisticCollectionType collection)
        {
            switch (collection)
            {
                case StatisticCollectionType.Daily: return "per in-game day";
                case StatisticCollectionType.Cumulative: return "running total";
                default: return "current";
            }
        }

        // "PassengerCountBus" / "Crime Rate" -> "passengerCountBus" / "crimeRate".
        private static string CamelCase(string key)
        {
            var sb = new StringBuilder();
            var upperNext = false;
            foreach (var c in key)
            {
                if (!char.IsLetterOrDigit(c))
                {
                    upperNext = sb.Length > 0;
                    continue;
                }
                sb.Append(sb.Length == 0 ? char.ToLowerInvariant(c) : upperNext ? char.ToUpperInvariant(c) : c);
                upperNext = false;
            }
            return sb.ToString();
        }

        // "PassengerCountBus" -> "Passenger Count Bus", the fallback title.
        private static string Words(string key)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < key.Length; i++)
            {
                if (i > 0 && char.IsUpper(key[i]) && !char.IsUpper(key[i - 1]) && key[i - 1] != ' ') sb.Append(' ');
                sb.Append(key[i]);
            }
            return sb.ToString();
        }

        private static string UniqueId(string id, HashSet<string> ids)
        {
            var unique = id;
            for (var n = 2; !ids.Add(unique); n++) unique = id + n;
            return unique;
        }
    }
}
