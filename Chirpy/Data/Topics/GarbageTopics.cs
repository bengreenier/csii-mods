using Colossal.Entities;
using Game.Areas;
using Game.Economy;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;

namespace Chirpy.Data.Topics
{
    // Vanilla's garbage info view (GarbageInfoviewUISystem): garbage produced
    // vs processed, and landfill storage. Same arithmetic, including landfill
    // storage areas (a landfill's capacity grows with its area).
    public static class GarbageTopics
    {
        private struct Garbage
        {
            public float ProcessingRate;
            public float LandfillCapacity;
            public float LandfillStored;
        }

        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("garbage", "garbage",
                    "Garbage produced vs how fast it's processed, and landfill space used and total.",
                    "Production and processing are in the game's own units, compared directly as in the garbage info view; processing below production means garbage piles up. " +
                    "A full landfill stops taking garbage.")
                .Keywords("garbage", "trash", "waste", "landfill", "landfills", "recycling", "rubbish")
                .Metric("garbageProduced", "Garbage the city produces", Unit.Raw, () => g.GarbageAccumulation.garbageAccumulation)
                .Metric("garbageProcessingRate", "How fast working garbage facilities process garbage", Unit.Raw, () => GameData.Round(Read(g).ProcessingRate, 0))
                .Metric("landfillStored", "Garbage stored in landfills", Unit.Raw, () => GameData.Round(Read(g).LandfillStored, 0))
                .Metric("landfillCapacity", "Landfill capacity", Unit.Raw, () => GameData.Round(Read(g).LandfillCapacity, 0))
                .Metric("landfillPercentFull", "How full landfills are", Unit.Percent, () => GameData.PercentFull(Read(g).LandfillStored, Read(g).LandfillCapacity));
        }

        private static Garbage Read(GameData g) => g.PerRead("garbage", () =>
        {
            var em = g.EntityManager;
            var result = new Garbage();
            using (var facilities = g.GarbageFacilityQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (var facility in facilities)
                {
                    var efficiency = g.Efficiency(facility);
                    if (efficiency == 0f) continue;

                    var data = g.PrefabDataWithUpgrades<GarbageFacilityData>(facility);
                    float stored = 0f;
                    if (em.TryGetBuffer(facility, true, out DynamicBuffer<Resources> resources))
                        stored += EconomyUtils.GetResources(Resource.Garbage, resources);
                    if (em.TryGetBuffer(facility, true, out DynamicBuffer<Game.Areas.SubArea> areas))
                    {
                        foreach (var subArea in areas)
                        {
                            var area = subArea.m_Area;
                            if (!em.TryGetComponent(area, out Storage storage)) continue;
                            if (!em.TryGetComponent(area, out PrefabRef areaPrefab)) continue;
                            if (!em.TryGetComponent(areaPrefab.m_Prefab, out StorageAreaData storageData)) continue;
                            data.m_GarbageCapacity += AreaUtils.CalculateStorageCapacity(em.GetComponentData<Geometry>(area), storageData);
                            stored += storage.m_Amount;
                        }
                    }

                    result.ProcessingRate += efficiency * data.m_ProcessingSpeed;
                    if (data.m_LongTermStorage)
                    {
                        result.LandfillCapacity += data.m_GarbageCapacity;
                        result.LandfillStored += stored;
                    }
                }
            }
            return result;
        });
    }
}
