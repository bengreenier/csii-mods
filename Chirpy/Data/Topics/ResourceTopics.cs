using System;
using System.Collections.Generic;
using System.Linq;
using Game.Economy;
using Game.Prefabs;
using Game.Simulation;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Jobs;

namespace Chirpy.Data.Topics
{
    // Goods the city's companies make and use, and what's left over (exports)
    // or missing (imports): the same arithmetic as vanilla's
    // OutsideConnectionsInfoviewUISystem.UpdateCache.
    public static class ResourceTopics
    {
        // Resources listed per list, largest first.
        private const int kTop = 8;

        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("resources", "goods and trade",
                    "Goods (wood, food, metals, electronics...) the city's companies produce and consume, and the top imports and exports. For industry and trade questions.",
                    "Amounts are the game's own production rates (raw units); compare them with each other. Imports are what local production doesn't cover; exports are the surplus.")
                .Keywords("export", "exports", "exporting", "import", "imports", "importing", "goods", "trade", "trading", "industry", "industrial", "products", "produce")
                .Metric("topImports", "Goods bought from outside the city, largest first", Unit.Raw, () => Flows(g).imports)
                .Metric("topExports", "Goods sold outside the city, largest first", Unit.Raw, () => Flows(g).exports)
                .Metric("goodsProduced", "Goods made in the city, largest first", Unit.Raw, () => Flows(g).production);
        }

        private static (JObject imports, JObject exports, JObject production) Flows(GameData g)
        {
            var production = g.CompanyData.GetProduction(out var deps1);
            var industrial = g.IndustrialDemand.GetConsumption(out var deps2);
            var commercial = g.CommercialDemand.GetConsumption(out var deps3);
            JobHandle.CompleteAll(ref deps1, ref deps2, ref deps3);

            var imports = new List<KeyValuePair<string, int>>();
            var exports = new List<KeyValuePair<string, int>>();
            var made = new List<KeyValuePair<string, int>>();
            using (var prefabs = g.ResourceQuery.ToComponentDataArray<PrefabData>(Allocator.Temp))
            {
                foreach (var prefabData in prefabs)
                {
                    var prefab = g.Prefabs.GetPrefab<ResourcePrefab>(prefabData);
                    var index = EconomyUtils.GetResourceIndex(EconomyUtils.GetResource(prefab.m_Resource));
                    if (index < 0 || index >= production.Length) continue;

                    var produced = production[index];
                    var usedByIndustry = industrial[index];
                    var usedByShops = commercial[index];
                    // Vanilla: local production goes to industry first, then shops.
                    var covered = Math.Min(usedByIndustry + usedByShops, produced);
                    var toIndustry = Math.Min(usedByIndustry, covered);
                    var toShops = Math.Min(usedByShops, covered - toIndustry);
                    var imported = usedByShops - toShops + (usedByIndustry - toIndustry);
                    var exported = produced - covered;

                    var name = GameData.Localize($"Resources.TITLE[{prefab.name}]", prefab.name);
                    if (imported > 0) imports.Add(new KeyValuePair<string, int>(name, imported));
                    if (exported > 0) exports.Add(new KeyValuePair<string, int>(name, exported));
                    if (produced > 0) made.Add(new KeyValuePair<string, int>(name, produced));
                }
            }
            return (Top(imports), Top(exports), Top(made));
        }

        private static JObject Top(List<KeyValuePair<string, int>> values)
        {
            var result = new JObject();
            foreach (var pair in values.OrderByDescending(p => p.Value).Take(kTop))
                result[pair.Key] = pair.Value;
            if (values.Count > kTop) result["others"] = values.OrderByDescending(p => p.Value).Skip(kTop).Sum(p => p.Value);
            return result;
        }
    }
}
