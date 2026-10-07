using System.Collections.Generic;
using System.Linq;
using Colossal.Entities;
using Game.City;
using Game.Common;
using Game.Notifications;
using Game.Policies;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Simulation;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;

namespace Chirpy
{
    // More read-only tools: population details, city services, problems
    // (notification icons), policies, tourism and weather. Same rules as
    // ChirpyUISystem.Tools.cs: direct reads of game systems, main thread only.
    public partial class ChirpyUISystem
    {
        // Problems are listed by type, most common first, up to this many.
        private const int kMaxProblemTypes = 15;

        private PrefabSystem _prefabSystem;
        private CountHouseholdDataSystem _householdDataSystem;
        private CountWorkplacesSystem _workplacesSystem;
        private CountResidentialPropertySystem _residentialPropertySystem;
        private ClimateSystem _climateSystem;
        private EntityQuery _serviceQuery;
        private EntityQuery _iconQuery;
        private EntityQuery _milestoneQuery;

        private void CreateCityTools()
        {
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            _householdDataSystem = World.GetOrCreateSystemManaged<CountHouseholdDataSystem>();
            _workplacesSystem = World.GetOrCreateSystemManaged<CountWorkplacesSystem>();
            _residentialPropertySystem = World.GetOrCreateSystemManaged<CountResidentialPropertySystem>();
            _climateSystem = World.GetOrCreateSystemManaged<ClimateSystem>();
            // As vanilla's ServiceBudgetUISystem: the services in the budget panel.
            _serviceQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<UIObjectData>(), ComponentType.ReadOnly<ServiceData>());
            _iconQuery = GetEntityQuery(ComponentType.ReadOnly<Icon>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
            _milestoneQuery = GetEntityQuery(ComponentType.ReadOnly<MilestoneData>());

            AddTool("get_population_details",
                "Residents by age group and education level, students, workers and the unemployment rate (percent), homeless people, people moving in and away, " +
                "free and total jobs by education level, and free and total homes by density (low, medium, high).",
                null, _ => PopulationDetails());
            AddTool("get_services",
                "Every city service (healthcare, education, police, fire, garbage, transport, parks...): its budget and efficiency in percent, " +
                "upkeep per month, number of buildings and workers. Locked services aren't unlocked yet.",
                null, _ => Services());
            AddTool("get_problems",
                "The problems shown as notification icons over buildings and roads right now (e.g. no electricity, garbage piling up, traffic jams), " +
                "with how many places have each, most common first. Use it to find out what's going wrong in the city.",
                null, _ => Problems());
            AddTool("get_policies",
                "The city-wide policies that are switched on.",
                null, _ => Policies());
            AddTool("get_tourism",
                "Tourists in the city now and on average, the city's attractiveness, and hotel rooms used and total.",
                null, _ => Tourism());
            AddTool("get_weather",
                "The current season, temperature (Celsius), precipitation and cloud cover (0-1), and whether it's raining or snowing.",
                null, _ => Weather());
        }

        // The player's language when the game has the text, else the fallback.
        private static string Localize(string key, string fallback) =>
            GameManager.instance.localizationManager.activeDictionary.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value) ? value : fallback;

        private JToken PopulationDetails()
        {
            var h = _householdDataSystem;
            var free = _workplacesSystem.m_LastFreeWorkplaces;
            var total = _workplacesSystem.m_LastTotalWorkplaces;
            var homes = _residentialPropertySystem;
            return new JObject
            {
                ["ages"] = new JObject
                {
                    ["children"] = h.ChildrenCount,
                    ["teens"] = h.TeenCount,
                    ["adults"] = h.AdultCount,
                    ["seniors"] = h.SeniorCount,
                },
                ["education"] = new JObject
                {
                    ["uneducated"] = h.UneducatedCount,
                    ["poorlyEducated"] = h.PoorlyEducatedCount,
                    ["educated"] = h.EducatedCount,
                    ["wellEducated"] = h.WellEducatedCount,
                    ["highlyEducated"] = h.HighlyEducatedCount,
                },
                ["students"] = h.StudentCount,
                ["workingAgeCitizens"] = h.WorkableCitizenCount,
                ["workers"] = h.CityWorkerCount,
                ["unemploymentRatePercent"] = System.Math.Round(h.UnemploymentRate, 1),
                ["homelessCitizens"] = h.HomelessCitizenCount,
                ["movingInCitizens"] = h.MovingInCitizenCount,
                ["movingAwayHouseholds"] = h.MovingAwayHouseholdCount,
                ["jobs"] = new JObject
                {
                    ["free"] = Workplaces(free),
                    ["total"] = Workplaces(total),
                },
                ["homes"] = new JObject
                {
                    ["freeLowDensity"] = homes.FreeProperties.x,
                    ["freeMediumDensity"] = homes.FreeProperties.y,
                    ["freeHighDensity"] = homes.FreeProperties.z,
                    ["totalLowDensity"] = homes.TotalProperties.x,
                    ["totalMediumDensity"] = homes.TotalProperties.y,
                    ["totalHighDensity"] = homes.TotalProperties.z,
                },
            };
        }

        private static JObject Workplaces(Game.Companies.Workplaces w) => new JObject
        {
            ["uneducated"] = w.m_Uneducated,
            ["poorlyEducated"] = w.m_PoorlyEducated,
            ["educated"] = w.m_Educated,
            ["wellEducated"] = w.m_WellEducated,
            ["highlyEducated"] = w.m_HighlyEducated,
            ["total"] = w.TotalCount,
        };

        private JToken Services()
        {
            var services = new JArray();
            using (var entities = _serviceQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (var service in entities)
                {
                    var name = _prefabSystem.GetPrefabName(service);
                    var entry = new JObject { ["name"] = Localize($"Services.NAME[{name}]", name) };
                    if (EntityManager.HasEnabledComponent<Locked>(service))
                    {
                        entry["locked"] = true;
                        services.Add(entry);
                        continue;
                    }

                    var budget = _budgetSystem.GetServiceBudget(service);
                    _budgetSystem.GetEstimatedServiceBudget(service, out var upkeep);
                    entry["budgetPercent"] = budget;
                    entry["efficiencyPercent"] = _budgetSystem.GetServiceEfficiency(service, budget);
                    entry["upkeepPerMonth"] = upkeep;
                    // Summed over the service's building types, as the budget
                    // panel's details list them.
                    int buildings = 0, workers = 0, workplaces = 0;
                    foreach (var building in _budgetSystem.GetServiceBuildings(service))
                    {
                        buildings += _budgetSystem.GetNumberOfServiceBuildings(building);
                        var staff = _budgetSystem.GetWorkersAndWorkplaces(building);
                        workers += staff.x;
                        workplaces += staff.y;
                    }
                    entry["buildings"] = buildings;
                    entry["workers"] = workers;
                    entry["workplaces"] = workplaces;
                    services.Add(entry);
                }
            }
            return new JObject { ["services"] = services };
        }

        private JToken Problems()
        {
            var counts = new Dictionary<Entity, (int count, IconPriority priority)>();
            using (var icons = _iconQuery.ToComponentDataArray<Icon>(Allocator.Temp))
            using (var prefabs = _iconQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (var i = 0; i < icons.Length; i++)
                {
                    // Markers (e.g. transport stops) and money pop-ups aren't problems.
                    if (icons[i].m_ClusterLayer != IconClusterLayer.Default) continue;
                    var prefab = prefabs[i].m_Prefab;
                    counts.TryGetValue(prefab, out var entry);
                    entry.count++;
                    if (icons[i].m_Priority > entry.priority) entry.priority = icons[i].m_Priority;
                    counts[prefab] = entry;
                }
            }

            var problems = new JArray();
            foreach (var pair in counts.OrderByDescending(p => p.Value.count).Take(kMaxProblemTypes))
            {
                var name = _prefabSystem.GetPrefabName(pair.Key);
                problems.Add(new JObject
                {
                    ["problem"] = Localize($"Notifications.TITLE[{name}]", name),
                    ["places"] = pair.Value.count,
                    ["severity"] = pair.Value.priority.ToString(),
                });
            }
            return new JObject
            {
                ["problemTypes"] = counts.Count,
                ["problems"] = problems,
            };
        }

        private JToken Policies()
        {
            var active = new JArray();
            if (EntityManager.TryGetBuffer(_citySystem.City, true, out DynamicBuffer<Policy> policies))
            {
                foreach (var policy in policies)
                {
                    if ((policy.m_Flags & PolicyFlags.Active) == 0) continue;
                    var name = _prefabSystem.GetPrefabName(policy.m_Policy);
                    active.Add(Localize($"Policy.TITLE[{name}]", name));
                }
            }
            return new JObject { ["activePolicies"] = active };
        }

        private JToken Tourism()
        {
            if (!EntityManager.TryGetComponent(_citySystem.City, out Tourism tourism))
                return new JObject { ["error"] = "Tourism data isn't available." };
            return new JObject
            {
                ["currentTourists"] = tourism.m_CurrentTourists,
                ["averageTourists"] = tourism.m_AverageTourists,
                ["attractiveness"] = tourism.m_Attractiveness,
                // x = rooms in use, y = all rooms.
                ["hotelRoomsUsed"] = tourism.m_Lodging.x,
                ["hotelRoomsTotal"] = tourism.m_Lodging.y,
            };
        }

        private JToken Weather()
        {
            var c = _climateSystem;
            return new JObject
            {
                ["season"] = c.currentSeasonName ?? "",
                ["temperatureCelsius"] = System.Math.Round((float)c.temperature, 1),
                ["precipitation"] = System.Math.Round((float)c.precipitation, 2),
                ["cloudiness"] = System.Math.Round((float)c.cloudiness, 2),
                ["raining"] = c.isRaining,
                ["snowing"] = c.isSnowing,
                ["sky"] = c.classification.ToString(),
            };
        }

        // XP needed for the next milestone, or null after the last one.
        private int? NextMilestoneXp(int achieved)
        {
            using (var milestones = _milestoneQuery.ToComponentDataArray<MilestoneData>(Allocator.Temp))
            {
                foreach (var m in milestones)
                    if (m.m_Index == achieved + 1)
                        return m.m_XpRequried;
            }
            return null;
        }
    }
}
