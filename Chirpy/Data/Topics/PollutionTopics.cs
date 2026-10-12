using System;
using Colossal.Entities;
using Game.Buildings;
using Game.City;
using Game.Prefabs;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Chirpy.Data.Topics
{
    // Vanilla's pollution info view (PollutionInfoviewUISystem): how much air,
    // ground and noise pollution at people's homes costs them in happiness,
    // averaged over households, and how polluted the water they get is.
    public static class PollutionTopics
    {
        private struct Pollution
        {
            public double Air;
            public double Ground;
            public double Noise;
            public double Water;
        }

        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("pollution", "pollution",
                    "Air, ground, noise and water pollution where citizens live, and how much each hurts them.",
                    "Air, ground and noise are 0-100: 0 = no effect on residents, 100 = the largest happiness penalty the game gives for it. " +
                    "Water pollution is the percent of delivered fresh water that's polluted. Pollution's effect on happiness is also in the happiness topic.")
                .Keywords("pollution", "polluted", "polluting", "noise", "noisy", "smog", "dirty", "air")
                .Metric("airPollution", "Air pollution at homes", Unit.Score0To100, () => GameData.Round(Read(g).Air, 0))
                .Metric("groundPollution", "Ground pollution at homes", Unit.Score0To100, () => GameData.Round(Read(g).Ground, 0))
                .Metric("noisePollution", "Noise pollution at homes", Unit.Score0To100, () => GameData.Round(Read(g).Noise, 0))
                .Metric("waterPollution", "Share of homes' fresh water that's polluted", Unit.Percent, () => GameData.Round(Read(g).Water));
        }

        private static Pollution Read(GameData g) => g.PerRead("pollution", () =>
        {
            var em = g.EntityManager;
            if (g.HappinessParametersQuery.IsEmptyIgnoreFilter)
                throw new InvalidOperationException("Pollution data isn't available yet.");
            var parameters = g.HappinessParametersQuery.GetSingleton<CitizenHappinessParameterData>();
            var cityModifiers = em.GetBuffer<CityModifier>(g.CityEntity, true);

            var air = g.AirPollution.GetMap(true, out var airDeps);
            var ground = g.GroundPollution.GetMap(true, out var groundDeps);
            var noise = g.NoisePollution.GetMap(true, out var noiseDeps);
            airDeps.Complete();
            groundDeps.Complete();
            noiseDeps.Complete();

            long airSum = 0, groundSum = 0, noiseSum = 0;
            var homes = 0;
            long waterDelivered = 0;
            double waterPolluted = 0;
            using (var renters = g.PollutionHouseholdQuery.ToComponentDataArray<PropertyRenter>(Allocator.Temp))
            {
                foreach (var renter in renters)
                {
                    var property = renter.m_Property;
                    var hasPosition = em.TryGetComponent(property, out Game.Objects.Transform transform);
                    var position = hasPosition ? transform.m_Position : default(float3);
                    var airBonus = CitizenHappinessSystem.GetAirPollutionBonuses(hasPosition, position, air, cityModifiers, in parameters);
                    var groundBonus = CitizenHappinessSystem.GetGroundPollutionBonuses(hasPosition, position, ground, cityModifiers, in parameters);
                    var noiseBonus = CitizenHappinessSystem.GetNoiseBonuses(hasPosition, position, noise, in parameters);
                    airSum += airBonus.x + airBonus.y;
                    groundSum += groundBonus.x + groundBonus.y;
                    noiseSum += noiseBonus.x + noiseBonus.y;
                    homes++;
                    if (em.TryGetComponent(property, out WaterConsumer water))
                    {
                        waterDelivered += water.m_FulfilledFresh;
                        waterPolluted += water.m_Pollution * water.m_FulfilledFresh;
                    }
                }
            }

            // Bonuses are 0 or negative; vanilla shows -average on a 0..max bar.
            double Penalty(long sum, float max) => homes == 0 || max <= 0 ? 0 : Math.Min(100, Math.Max(0, 100.0 * -sum / homes / max));
            return new Pollution
            {
                Air = Penalty(airSum, parameters.m_MaxAirAndGroundPollutionBonus),
                Ground = Penalty(groundSum, parameters.m_MaxAirAndGroundPollutionBonus),
                Noise = Penalty(noiseSum, parameters.m_MaxNoisePollutionBonus),
                Water = waterDelivered > 0 ? 100.0 * waterPolluted / waterDelivered : 0,
            };
        });
    }
}
