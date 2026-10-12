using System;
using System.Collections.Generic;
using Game.City;
using Game.Prefabs;
using Game.Simulation;

namespace Chirpy.Data.Topics
{
    public static class HappinessTopics
    {
        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("happiness", "what affects happiness",
                    "Average happiness and every factor raising or lowering happiness (services, pollution, taxes, crime...), strongest first.",
                    "Factors: positive raises happiness, negative lowers it.")
                // Same source as vanilla's happiness bar (city also has it, under averageHappiness).
                .Keywords("happy", "unhappy", "happiness", "mood", "satisfied", "content", "angry")
                .Metric("happinessNow", "Average citizen happiness", Unit.Score0To100, () => g.CityComponent<Population>().m_AverageHappiness)
                .Metric("happinessFactors", "Each factor's effect on happiness", Unit.Mixed, () =>
                {
                    if (g.HappinessParameterQuery.IsEmptyIgnoreFilter)
                        throw new InvalidOperationException("Happiness data isn't available yet.");

                    var parameters = g.EntityManager.GetBuffer<HappinessFactorParameterData>(g.HappinessParameterQuery.GetSingletonEntity(), true);
                    var locked = g.LockedLookup();
                    var list = new List<KeyValuePair<string, int>>();
                    for (var i = 0; i < (int)CitizenHappinessSystem.HappinessFactor.Count; i++)
                    {
                        var factor = (CitizenHappinessSystem.HappinessFactor)i;
                        // .x is the value vanilla's happiness panel shows.
                        var value = (int)Math.Round(g.Happiness.GetHappinessFactor(factor, parameters, ref locked).x);
                        if (value != 0) list.Add(new KeyValuePair<string, int>(factor.ToString(), value));
                    }
                    return GameData.TopFactors(list, list.Count);
                });
        }
    }
}
