using Colossal.Entities;
using Game.Agents;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Routes;
using Game.Simulation;
using Game.Tools;
using Game.Triggers;
using Game.UI;
using Unity.Entities;

namespace Chirpy.Data
{
    // Queries and helpers for the topics that redo a vanilla info view's
    // calculation (healthcare, schools, garbage, police, pollution, traffic,
    // parking, lines, chirps). Each query matches the info view's own; see
    // the topic files for which one. Reads go through EntityManager, which
    // waits for jobs writing the components, as the info views' Complete() does.
    public sealed partial class GameData
    {
        // Households that live in the city (as the healthcare and education views count them).
        public EntityQuery ResidentHouseholdQuery;
        // Households for the pollution view (it also skips those looking for a new home).
        public EntityQuery PollutionHouseholdQuery;
        public EntityQuery HospitalQuery;
        public EntityQuery DeathcareQuery;
        public EntityQuery SchoolQuery;
        public EntityQuery GarbageFacilityQuery;
        public EntityQuery PoliceStationQuery;
        public EntityQuery PrisonQuery;
        public EntityQuery CrimeProducerQuery;
        public EntityQuery CriminalQuery;
        public EntityQuery HappinessParametersQuery;
        public EntityQuery RoadQuery;
        public EntityQuery ParkingQuery;
        public EntityQuery LineQuery;
        public EntityQuery ChirpQuery;

        public GarbageAccumulationSystem GarbageAccumulation;
        public AirPollutionSystem AirPollution;
        public GroundPollutionSystem GroundPollution;
        public NoisePollutionSystem NoisePollution;
        public NameSystem Names;

        private void CreateInfoviewQueries(World world)
        {
            GarbageAccumulation = world.GetOrCreateSystemManaged<GarbageAccumulationSystem>();
            AirPollution = world.GetOrCreateSystemManaged<AirPollutionSystem>();
            GroundPollution = world.GetOrCreateSystemManaged<GroundPollutionSystem>();
            NoisePollution = world.GetOrCreateSystemManaged<NoisePollutionSystem>();
            Names = world.GetOrCreateSystemManaged<NameSystem>();

            ResidentHouseholdQuery = Query(
                new[] { ComponentType.ReadOnly<Household>(), ComponentType.ReadOnly<HouseholdCitizen>(), ComponentType.ReadOnly<PropertyRenter>() },
                new[] { ComponentType.ReadOnly<CommuterHousehold>(), ComponentType.ReadOnly<TouristHousehold>(), ComponentType.ReadOnly<MovingAway>() });
            PollutionHouseholdQuery = Query(
                new[] { ComponentType.ReadOnly<PropertyRenter>(), ComponentType.ReadOnly<Household>(), ComponentType.ReadOnly<HouseholdCitizen>() },
                new[] { ComponentType.ReadOnly<PropertySeeker>(), ComponentType.ReadOnly<TouristHousehold>(), ComponentType.ReadOnly<CommuterHousehold>(), ComponentType.ReadOnly<MovingAway>() });
            HospitalQuery = Query(
                new[] { ComponentType.ReadOnly<Game.Buildings.Hospital>(), ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<ServiceDispatch>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Patient>() },
                NotTempOrDeleted);
            DeathcareQuery = Query(
                new[] { ComponentType.ReadOnly<Game.Buildings.DeathcareFacility>(), ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<ServiceDispatch>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Patient>() },
                NotTempOrDeleted);
            SchoolQuery = Query(
                new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Buildings.School>(), ComponentType.ReadOnly<Game.Buildings.Student>(), ComponentType.ReadOnly<PrefabRef>() },
                NotTempOrDeleted);
            // ServiceDispatch as in the view: without it, garbage processing
            // came out 250,000 higher than the view's in a 59k city (2026-10-11).
            GarbageFacilityQuery = Query(
                new[] { ComponentType.ReadOnly<Game.Buildings.GarbageFacility>(), ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<ServiceDispatch>(), ComponentType.ReadOnly<PrefabRef>() },
                NotTempOrDeleted);
            // Owner excluded: a station's sub-buildings aren't counted twice.
            PoliceStationQuery = Query(
                new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Buildings.PoliceStation>(), ComponentType.ReadOnly<PrefabRef>() },
                new[] { ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() });
            PrisonQuery = Query(
                new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Buildings.Prison>(), ComponentType.ReadOnly<PrefabRef>() },
                new[] { ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() });
            CrimeProducerQuery = Query(
                new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<CrimeProducer>(), ComponentType.ReadOnly<PrefabRef>() },
                NotTempOrDeleted);
            CriminalQuery = Query(
                new[] { ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<Criminal>() },
                NotTempOrDeleted);
            HappinessParametersQuery = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<CitizenHappinessParameterData>());
            // Aggregated road segments, as the traffic view: one per street, not per lane.
            RoadQuery = Query(
                new[] { ComponentType.ReadOnly<Aggregated>(), ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Road>() },
                new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Native>() });
            ParkingQuery = EntityManager.CreateEntityQuery(
                new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<CarParkingFacility>() },
                    Any = new[] { ComponentType.ReadOnly<Game.Net.SubLane>(), ComponentType.ReadOnly<Game.Net.SubNet>(), ComponentType.ReadOnly<Game.Objects.SubObject>() },
                    None = NotTempOrDeleted,
                },
                new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<CarParking>() },
                    Any = new[] { ComponentType.ReadOnly<Game.Net.SubLane>(), ComponentType.ReadOnly<Game.Objects.SubObject>() },
                    None = NotTempOrDeleted,
                });
            LineQuery = Query(
                new[] { ComponentType.ReadOnly<Route>(), ComponentType.ReadOnly<TransportLine>(), ComponentType.ReadOnly<RouteWaypoint>(), ComponentType.ReadOnly<PrefabRef>() },
                NotTempOrDeleted);
            ChirpQuery = Query(
                new[] { ComponentType.ReadOnly<Game.Triggers.Chirp>(), ComponentType.ReadOnly<RandomLocalizationIndex>(), ComponentType.ReadOnly<PrefabRef>() },
                NotTempOrDeleted);
        }

        // One pass per topic read: metrics that share a calculation (e.g.
        // patients and patient capacity) compute it once per frame. A tool call
        // reads a whole topic within one OnUpdate, so the frame identifies it.
        private int _cacheFrame = -1;
        private readonly System.Collections.Generic.Dictionary<string, object> _cache = new System.Collections.Generic.Dictionary<string, object>();

        public T PerRead<T>(string key, System.Func<T> compute)
        {
            var frame = UnityEngine.Time.frameCount;
            if (frame != _cacheFrame)
            {
                _cache.Clear();
                _cacheFrame = frame;
            }
            if (!_cache.TryGetValue(key, out var value))
            {
                value = compute();
                _cache[key] = value;
            }
            return (T)value;
        }

        private static readonly ComponentType[] NotTempOrDeleted = { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };

        private EntityQuery Query(ComponentType[] all, ComponentType[] none) =>
            EntityManager.CreateEntityQuery(new EntityQueryDesc { All = all, None = none });

        // A building's prefab data with its active upgrades combined in, as
        // UpgradeUtils.CombineStats does (but read through EntityManager).
        public T PrefabDataWithUpgrades<T>(Entity building) where T : unmanaged, IComponentData, ICombineData<T>
        {
            EntityManager.TryGetComponent(EntityManager.GetComponentData<PrefabRef>(building).m_Prefab, out T data);
            if (EntityManager.TryGetBuffer(building, true, out DynamicBuffer<InstalledUpgrade> upgrades))
            {
                foreach (var upgrade in upgrades)
                {
                    if (BuildingUtils.CheckOption(upgrade, BuildingOption.Inactive)) continue;
                    if (EntityManager.TryGetComponent(upgrade.m_Upgrade, out PrefabRef upgradePrefab)
                        && EntityManager.TryGetComponent(upgradePrefab.m_Prefab, out T upgradeData))
                        data.Combine(upgradeData);
                }
            }
            return data;
        }

        // 1 when the building has no efficiency data; 0 when it's not working
        // (no power, no workers, ...). The info views skip buildings at 0.
        // Same as BuildingUtils.GetEfficiency(DynamicBuffer<Efficiency>), whose
        // overload set drags in Span<> (not referenced here).
        public float Efficiency(Entity building)
        {
            if (!EntityManager.TryGetBuffer(building, true, out DynamicBuffer<Efficiency> factors)) return 1f;
            var product = 1f;
            foreach (var factor in factors)
                product *= System.Math.Max(0f, factor.m_Efficiency);
            return product > 0f ? System.Math.Max(0.01f, (float)System.Math.Round(100f * product) / 100f) : 0f;
        }

        public int BufferLength<T>(Entity entity) where T : unmanaged, IBufferElementData =>
            EntityManager.TryGetBuffer(entity, true, out DynamicBuffer<T> buffer) ? buffer.Length : 0;

        // The name the game shows for an entity (building, line, citizen...),
        // rendered as the UI renders NameSystem names. GetRenderedLabelName
        // isn't used: it returns raw locale ids (Assets.NAME[...]) and tool
        // names for lines ("Bus Line Tool").
        public string Name(Entity entity, bool omitBrand = false)
        {
            try
            {
                return entity != Entity.Null && EntityManager.Exists(entity) ? NameRenderer.Render(Names.GetName(entity, omitBrand)) : "";
            }
            catch (System.Exception)
            {
                return "";
            }
        }
    }
}
