using Colossal.Entities;
using Game.Buildings;
using Game.Common;
using Game.Notifications;
using Game.Prefabs;
using Game.Tools;
using Game.UI.InGame;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;

namespace Chirpy.Data
{
    // Queries and helpers for single things: the player's selection, the
    // describe and list tools (Data/Things).
    public sealed partial class GameData
    {
        public SelectedInfoUISystem SelectedInfo;

        public EntityQuery FireStationQuery;
        public EntityQuery PowerPlantQuery;
        public EntityQuery WaterPumpQuery;
        public EntityQuery SewageOutletQuery;
        public EntityQuery DistrictQuery;
        // Buildings that aren't zoned growables: services, landmarks, parks...
        // the ones players name or ask about by name.
        public EntityQuery PlacedBuildingQuery;
        public EntityQuery DistrictedBuildingQuery;

        private void CreateThingQueries(World world)
        {
            SelectedInfo = world.GetOrCreateSystemManaged<SelectedInfoUISystem>();
            FireStationQuery = Query(
                new[] { ComponentType.ReadOnly<Game.Buildings.FireStation>(), ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>() },
                new[] { ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() });
            PowerPlantQuery = Query(
                new[] { ComponentType.ReadOnly<ElectricityProducer>(), ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>() },
                NotTempOrDeleted);
            WaterPumpQuery = Query(
                new[] { ComponentType.ReadOnly<Game.Buildings.WaterPumpingStation>(), ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>() },
                NotTempOrDeleted);
            SewageOutletQuery = Query(
                new[] { ComponentType.ReadOnly<Game.Buildings.SewageOutlet>(), ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>() },
                NotTempOrDeleted);
            DistrictQuery = Query(
                new[] { ComponentType.ReadOnly<Game.Areas.District>(), ComponentType.ReadOnly<PrefabRef>() },
                NotTempOrDeleted);
            DistrictedBuildingQuery = Query(
                new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Areas.CurrentDistrict>() },
                NotTempOrDeleted);
            PlacedBuildingQuery = Query(
                new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>() },
                new[] { ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<ResidentialProperty>(), ComponentType.ReadOnly<CommercialProperty>(),
                    ComponentType.ReadOnly<IndustrialProperty>(), ComponentType.ReadOnly<OfficeProperty>() });
        }

        // How full something is, in percent: small models misjudge "654 of
        // 1200" (one called it full), so results state it. Null without capacity.
        public static JToken PercentFull(double used, double capacity) =>
            capacity > 0 ? (JToken)System.Math.Round(100.0 * used / capacity) : null;

        // The notification icons on one entity (the info panel's notifications
        // section), as localized titles.
        public JArray Problems(Entity entity)
        {
            var result = new JArray();
            if (!EntityManager.TryGetBuffer(entity, true, out DynamicBuffer<IconElement> icons)) return result;
            foreach (var icon in icons)
            {
                if (!EntityManager.TryGetComponent(icon.m_Icon, out PrefabRef prefab)) continue;
                if (EntityManager.TryGetComponent(icon.m_Icon, out Icon data) && data.m_ClusterLayer != IconClusterLayer.Default) continue;
                var name = PrefabName(prefab.m_Prefab);
                result.Add(Localize($"Notifications.TITLE[{name}]", name));
            }
            return result;
        }

        // Efficiency in percent and what lowers it, as the info panel's
        // efficiency section (EfficiencySection.OnProcess) works it out.
        public JObject EfficiencyDetails(Entity building)
        {
            if (!EntityManager.TryGetBuffer(building, true, out DynamicBuffer<Efficiency> buffer) || buffer.Length == 0)
                return null;
            var factors = buffer.ToNativeArray(Unity.Collections.Allocator.Temp);
            try
            {
                factors.Sort();
                var percent = (int)System.Math.Round(100f * Efficiency(building));
                var reasons = new JObject();
                if (percent > 0)
                {
                    foreach (var factor in factors)
                    {
                        var change = System.Math.Max(-99, (int)System.Math.Round(100f * System.Math.Max(0f, factor.m_Efficiency)) - 100);
                        if (change != 0) reasons[factor.m_Factor.ToString()] = change;
                    }
                }
                else
                {
                    foreach (var factor in factors)
                    {
                        if (System.Math.Max(0f, factor.m_Efficiency) != 0f) continue;
                        reasons[factor.m_Factor.ToString()] = -100;
                        // Destroyed, abandoned, disabled, on fire: the cause.
                        if ((int)factor.m_Factor <= 3) break;
                    }
                }
                return new JObject { ["percent"] = percent, ["changes"] = reasons };
            }
            finally
            {
                factors.Dispose();
            }
        }
    }
}
