using Colossal.Entities;
using Game.Prefabs;
using Newtonsoft.Json.Linq;
using Unity.Collections;

namespace Chirpy.Data.Topics
{
    // One entry per city service prefab, enumerated on each read, so DLC and
    // mod services appear without code changes.
    public static class ServiceTopics
    {
        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("services", "city services",
                    "Every city service (healthcare, education, police, fire, garbage, transport, parks...): budget, efficiency, upkeep, buildings and workers.",
                    "Budget and efficiency are percent; upkeep is per in-game month. Locked services aren't unlocked yet.")
                .Metric("services", "Each city service", Unit.Mixed, () => Services(g));
        }

        private static JToken Services(GameData g)
        {
            var services = new JArray();
            using (var entities = g.ServiceQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (var service in entities)
                {
                    var name = g.PrefabName(service);
                    var entry = new JObject { ["name"] = GameData.Localize($"Services.NAME[{name}]", name) };
                    if (g.EntityManager.HasEnabledComponent<Locked>(service))
                    {
                        entry["locked"] = true;
                        services.Add(entry);
                        continue;
                    }

                    var budget = g.Budget.GetServiceBudget(service);
                    g.Budget.GetEstimatedServiceBudget(service, out var upkeep);
                    entry["budgetPercent"] = budget;
                    entry["efficiencyPercent"] = g.Budget.GetServiceEfficiency(service, budget);
                    entry["upkeep"] = upkeep;

                    // Summed over the service's building types, as the budget
                    // panel's details list them.
                    int buildings = 0, workers = 0, workplaces = 0;
                    foreach (var building in g.Budget.GetServiceBuildings(service))
                    {
                        buildings += g.Budget.GetNumberOfServiceBuildings(building);
                        var staff = g.Budget.GetWorkersAndWorkplaces(building);
                        workers += staff.x;
                        workplaces += staff.y;
                    }
                    entry["buildings"] = buildings;
                    entry["workers"] = workers;
                    entry["workplaces"] = workplaces;
                    services.Add(entry);
                }
            }
            return services;
        }
    }
}
