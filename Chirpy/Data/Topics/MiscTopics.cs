using Chirpy.Data.Sources;
using Colossal.Entities;
using Game.City;
using Game.Policies;
using Newtonsoft.Json.Linq;
using Unity.Entities;

namespace Chirpy.Data.Topics
{
    public static class MiscTopics
    {
        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("policies", "policies",
                    "The city-wide policies that are switched on.")
                .Keywords("policy", "policies", "ordinance")
                .Metric("activePolicies", "City-wide policies switched on (not district ones)", Unit.Text, () =>
                {
                    var active = new JArray();
                    if (g.EntityManager.TryGetBuffer(g.CityEntity, true, out DynamicBuffer<Policy> policies))
                    {
                        foreach (var policy in policies)
                        {
                            if ((policy.m_Flags & PolicyFlags.Active) == 0) continue;
                            var name = g.PrefabName(policy.m_Policy);
                            active.Add(GameData.Localize($"Policy.TITLE[{name}]", name));
                        }
                    }
                    return active;
                });

            b.Topic("tourism", "tourism",
                    "Tourists now and on average, the city's attractiveness, and hotel rooms used and total.")
                .Keywords("tourist", "tourists", "tourism", "visitors", "hotel", "hotels", "attractive", "attractiveness")
                .Metric("currentTourists", "Tourists in the city now", Unit.Count, () => g.CityComponent<Tourism>().m_CurrentTourists,
                    StatisticsSource.Trend(g, StatisticType.TouristCount), "tourists")
                .Metric("averageTourists", "Average tourists", Unit.Count, () => g.CityComponent<Tourism>().m_AverageTourists)
                .Metric("attractiveness", "How attractive the city is to tourists", Unit.Raw, () => g.CityComponent<Tourism>().m_Attractiveness)
                // m_Lodging: x = rooms in use, y = all rooms.
                .Metric("hotelRoomsUsed", "Hotel rooms in use", Unit.Count, () => g.CityComponent<Tourism>().m_Lodging.x)
                .Metric("hotelRoomsTotal", "All hotel rooms", Unit.Count, () => g.CityComponent<Tourism>().m_Lodging.y);

            b.Topic("weather", "the weather",
                    "Season, temperature, rain or snow, and cloud cover right now.")
                .Keywords("weather", "rain", "raining", "snow", "snowing", "sunny", "temperature", "season", "cold", "hot", "storm", "cloudy", "forecast")
                .Metric("season", "Current season", Unit.Text, () => g.Climate.currentSeasonName ?? "")
                .Metric("temperature", "Temperature", Unit.Celsius, () => GameData.Round((float)g.Climate.temperature))
                .Metric("precipitation", "Precipitation", Unit.Fraction, () => GameData.Round((float)g.Climate.precipitation, 2))
                .Metric("cloudiness", "Cloud cover", Unit.Fraction, () => GameData.Round((float)g.Climate.cloudiness, 2))
                .Metric("raining", "Whether it's raining", Unit.Text, () => g.Climate.isRaining)
                .Metric("snowing", "Whether it's snowing", Unit.Text, () => g.Climate.isSnowing)
                .Metric("sky", "Sky", Unit.Text, () => g.Climate.classification.ToString());
        }
    }
}
