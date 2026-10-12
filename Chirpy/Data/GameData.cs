using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.Entities;
using Game.City;
using Game.Common;
using Game.Notifications;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Simulation;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace Chirpy.Data
{
    // The game systems, queries and helpers the topic readers use. Created
    // once by ChirpyUISystem; every read happens on the main thread. Each
    // Game.dll member used is listed in docs/chirpy.md ("Game internals").
    public sealed partial class GameData
    {
        public readonly EntityManager EntityManager;

        public readonly CitySystem City;
        public readonly CityConfigurationSystem CityConfiguration;
        public readonly SimulationSystem Simulation;
        public readonly TimeSystem Time;
        public readonly CityStatisticsSystem Statistics;
        public readonly CityServiceBudgetSystem Budget;
        public readonly TaxSystem Tax;
        public readonly LoanSystem Loan;
        public readonly ResidentialDemandSystem ResidentialDemand;
        public readonly CommercialDemandSystem CommercialDemand;
        public readonly IndustrialDemandSystem IndustrialDemand;
        public readonly ElectricityStatisticsSystem Electricity;
        public readonly WaterStatisticsSystem Water;
        public readonly CitizenHappinessSystem Happiness;
        public readonly PrefabSystem Prefabs;
        public readonly CountHouseholdDataSystem Households;
        public readonly CountWorkplacesSystem Workplaces;
        public readonly CountResidentialPropertySystem ResidentialProperties;
        public readonly ClimateSystem Climate;

        public readonly EntityQuery HappinessParameterQuery;
        // As vanilla's ServiceBudgetUISystem: the services in the budget panel.
        public readonly EntityQuery ServiceQuery;
        public readonly EntityQuery IconQuery;
        public readonly EntityQuery MilestoneQuery;

        // ComponentLookup needs the owning system's state.
        private readonly Func<ComponentLookup<Locked>> _lockedLookup;

        public GameData(World world, Func<ComponentLookup<Locked>> lockedLookup)
        {
            EntityManager = world.EntityManager;
            _lockedLookup = lockedLookup;

            City = world.GetOrCreateSystemManaged<CitySystem>();
            CityConfiguration = world.GetOrCreateSystemManaged<CityConfigurationSystem>();
            Simulation = world.GetOrCreateSystemManaged<SimulationSystem>();
            Time = world.GetOrCreateSystemManaged<TimeSystem>();
            Statistics = world.GetOrCreateSystemManaged<CityStatisticsSystem>();
            Budget = world.GetOrCreateSystemManaged<CityServiceBudgetSystem>();
            Tax = world.GetOrCreateSystemManaged<TaxSystem>();
            Loan = world.GetOrCreateSystemManaged<LoanSystem>();
            ResidentialDemand = world.GetOrCreateSystemManaged<ResidentialDemandSystem>();
            CommercialDemand = world.GetOrCreateSystemManaged<CommercialDemandSystem>();
            IndustrialDemand = world.GetOrCreateSystemManaged<IndustrialDemandSystem>();
            Electricity = world.GetOrCreateSystemManaged<ElectricityStatisticsSystem>();
            Water = world.GetOrCreateSystemManaged<WaterStatisticsSystem>();
            Happiness = world.GetOrCreateSystemManaged<CitizenHappinessSystem>();
            Prefabs = world.GetOrCreateSystemManaged<PrefabSystem>();
            Households = world.GetOrCreateSystemManaged<CountHouseholdDataSystem>();
            Workplaces = world.GetOrCreateSystemManaged<CountWorkplacesSystem>();
            ResidentialProperties = world.GetOrCreateSystemManaged<CountResidentialPropertySystem>();
            Climate = world.GetOrCreateSystemManaged<ClimateSystem>();

            HappinessParameterQuery = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<HappinessFactorParameterData>());
            ServiceQuery = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<UIObjectData>(), ComponentType.ReadOnly<ServiceData>());
            IconQuery = EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Icon>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            MilestoneQuery = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<MilestoneData>());
            // The Statistics panel's series, one prefab each.
            StatisticsPrefabQuery = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<StatisticsData>(), ComponentType.ReadOnly<PrefabData>());
            CompanyData = world.GetOrCreateSystemManaged<CountCompanyDataSystem>();
            VehicleData = world.GetOrCreateSystemManaged<CountVehicleDataSystem>();
            // As vanilla's OutsideConnectionsInfoviewUISystem: the traded resources.
            ResourceQuery = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<ResourceData>(), ComponentType.ReadOnly<TaxableResourceData>(), ComponentType.ReadOnly<PrefabData>());
            CreateInfoviewQueries(world);
            CreateThingQueries(world);
        }

        public readonly CountCompanyDataSystem CompanyData;
        public readonly CountVehicleDataSystem VehicleData;
        public readonly EntityQuery ResourceQuery;

        public readonly EntityQuery StatisticsPrefabQuery;

        public Entity CityEntity => City.City;

        public bool HasCity => GameManager.instance.gameMode == Game.GameMode.Game && City.City != Entity.Null;

        public ComponentLookup<Locked> LockedLookup() => _lockedLookup();

        // The city entity's component, or throws (the reader reports it).
        public T CityComponent<T>() where T : unmanaged, IComponentData =>
            EntityManager.TryGetComponent(City.City, out T value) ? value : throw new InvalidOperationException($"The city has no {typeof(T).Name} data yet.");

        // --- Helpers shared by topics ---

        // The player's language when the game has the text, else the fallback.
        public static string Localize(string key, string fallback) =>
            GameManager.instance.localizationManager.activeDictionary.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value) ? value : fallback;

        public string PrefabName(Entity prefab) => Prefabs.GetPrefabName(prefab);

        public static double Round(double value, int digits = 1) => Math.Round(value, digits);

        // Strongest first.
        public static JObject TopFactors(IEnumerable<KeyValuePair<string, int>> factors, int count)
        {
            var result = new JObject();
            foreach (var f in factors.OrderByDescending(f => Math.Abs(f.Value)).Take(count))
                result[f.Key] = f.Value;
            return result;
        }

        // A zone's demand and its top factors. The factor arrays are written
        // by jobs: wait for them, as vanilla's CityInfoUISystem does.
        public static JObject Zone(int demand, NativeArray<int> factors, JobHandle deps)
        {
            deps.Complete();
            var list = new List<KeyValuePair<string, int>>();
            for (var i = 0; i < factors.Length && i < (int)DemandFactor.Count; i++)
            {
                if (factors[i] != 0)
                    list.Add(new KeyValuePair<string, int>(((DemandFactor)i).ToString(), factors[i]));
            }
            return new JObject
            {
                ["demand"] = demand,
                ["factors"] = TopFactors(list, 5),
            };
        }

        public static JObject WorkplacesByEducation(Game.Companies.Workplaces w) => new JObject
        {
            ["uneducated"] = w.m_Uneducated,
            ["poorlyEducated"] = w.m_PoorlyEducated,
            ["educated"] = w.m_Educated,
            ["wellEducated"] = w.m_WellEducated,
            ["highlyEducated"] = w.m_HighlyEducated,
            ["total"] = w.TotalCount,
        };

        // XP needed for the next milestone, or null after the last one.
        public int? NextMilestoneXp(int achieved)
        {
            using (var milestones = MilestoneQuery.ToComponentDataArray<MilestoneData>(Allocator.Temp))
            {
                foreach (var m in milestones)
                    if (m.m_Index == achieved + 1)
                        return m.m_XpRequried;
            }
            return null;
        }
    }
}
