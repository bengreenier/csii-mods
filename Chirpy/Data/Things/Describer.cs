using System;
using System.Linq;
using Colossal.Entities;
using Game.Areas;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Companies;
using Game.Net;
using Game.Policies;
using Game.Prefabs;
using Game.Routes;
using Game.UI.InGame;
using Newtonsoft.Json.Linq;
using Unity.Entities;

namespace Chirpy.Data.Things
{
    // What the describe tool returns for one entity: the facts its info panel
    // shows, read from its components. One describer per kind of thing; each
    // part is read in isolation, so a failing part leaves the rest.
    public static class Describer
    {
        public static JObject Describe(GameData g, Entity entity)
        {
            var em = g.EntityManager;
            // A building's extension or sub-building: describe the main building.
            if (!em.HasComponent<Building>(entity) && em.TryGetComponent(entity, out Owner owner) && em.HasComponent<Building>(owner.m_Owner))
                entity = owner.m_Owner;
            // A person walking or driving in the world is a creature; their
            // citizen record has the facts.
            if (em.TryGetComponent(entity, out Game.Creatures.Resident resident) && resident.m_Citizen != Entity.Null)
                entity = resident.m_Citizen;
            // A bus, tram or train on a line: describe the line.
            if (!em.HasComponent<TransportLine>(entity) && em.TryGetComponent(entity, out CurrentRoute route) && em.HasComponent<TransportLine>(route.m_Route))
                entity = route.m_Route;

            JObject result;
            if (em.HasComponent<TransportLine>(entity)) result = Line(g, entity);
            else if (em.HasComponent<Road>(entity) || em.HasBuffer<AggregateElement>(entity)) result = RoadInfo(g, entity);
            else if (em.HasComponent<District>(entity)) result = DistrictInfo(g, entity);
            else if (em.HasComponent<Building>(entity)) result = BuildingInfo(g, entity);
            else if (em.HasComponent<Citizen>(entity)) result = CitizenInfo(g, entity);
            else result = new JObject { ["kind"] = "other", ["name"] = g.Name(entity), ["note"] = "Chirpy can describe buildings, roads, transit lines, districts and citizens." };
            return (JObject)Data.TopicReader.Cap(result);
        }

        private static void Try(JObject target, string key, Func<JToken> read)
        {
            try
            {
                var value = read();
                if (value != null && value.Type != JTokenType.Null) target[key] = value;
            }
            catch (Exception e)
            {
                target[key] = new JObject { ["error"] = e.Message };
            }
        }

        // --- Buildings ---

        private static JObject BuildingInfo(GameData g, Entity building)
        {
            var em = g.EntityManager;
            var prefab = em.GetComponentData<PrefabRef>(building).m_Prefab;
            var result = new JObject { ["kind"] = "building", ["name"] = g.Name(building) };

            Try(result, "type", () => BuildingType(g, building, prefab));
            Try(result, "district", () => em.TryGetComponent(building, out CurrentDistrict d) && d.m_District != Entity.Null ? g.Name(d.m_District) : null);
            Try(result, "status", () => Status(em, building));
            Try(result, "level", () => em.TryGetComponent(prefab, out SpawnableBuildingData spawnable) ? spawnable.m_Level : (JToken)null);
            Try(result, "levelUpProgress", () => em.TryGetComponent(building, out BuildingCondition condition) ? condition.m_Condition : (JToken)null);
            Try(result, "efficiency", () => g.EfficiencyDetails(building));
            Try(result, "problems", () => g.Problems(building));
            Try(result, "residents", () => Residents(g, building, prefab));
            Try(result, "businesses", () => Businesses(g, building));
            Try(result, "staff", () => Staff(em, building));
            Try(result, "service", () => ServiceNumbers(g, building));
            Try(result, "utilities", () => Utilities(em, building));
            Try(result, "landValue", () => em.TryGetComponent(building, out Building b) && em.TryGetComponent(b.m_RoadEdge, out LandValue land)
                ? Math.Round(land.m_LandValue) : (JToken)null);
            JArray issues;
            try { issues = BuildingIssues(result); }
            catch (Exception e) { issues = new JArray("(could not summarise issues: " + e.Message + ")"); }
            return WithIssuesFirst(result, issues);
        }

        // What's wrong with a building, stated outright so a small model can't
        // overlook it (one called a building at 0% efficiency "not
        // malfunctioning", 2026-10-11). Built from the parts read above.
        private static JArray BuildingIssues(JObject building)
        {
            var issues = new JArray();
            if (building["status"] is JArray status)
                foreach (var s in status) issues.Add((string)s);
            if (building["efficiency"] is JObject efficiency && (int?)efficiency["percent"] is int percent && percent < 100)
            {
                var causes = efficiency["changes"] is JObject changes
                    ? string.Join(", ", changes.Properties().Where(p => (int)p.Value < 0).OrderBy(p => (int)p.Value).Select(p => Words(p.Name)))
                    : "";
                var what = percent == 0 ? "not working: efficiency 0%" : percent < 50 ? $"working badly: efficiency {percent}%" : $"efficiency {percent}%";
                if (percent < 90 || causes.Length > 0) issues.Add(causes.Length > 0 ? $"{what} (lowered by {causes})" : what);
            }
            if (building["problems"] is JArray problems)
                foreach (var p in problems) issues.Add("notification: " + (string)p);
            if (building["staff"] is JObject staff && (int?)staff["jobs"] is int jobs && jobs > 0 && (int?)staff["employees"] is int employees && employees < jobs * 0.9)
                issues.Add($"understaffed: {staff["employees"]} of {jobs} workers");
            if (building["service"] is JObject service)
            {
                foreach (var p in service.Properties())
                {
                    var isNumber = p.Value.Type == JTokenType.Integer || p.Value.Type == JTokenType.Float;
                    if (isNumber && p.Name.IndexOf("percentFull", StringComparison.OrdinalIgnoreCase) >= 0 && (double)p.Value >= 95)
                        issues.Add($"full: {p.Name} {p.Value}%");
                }
            }
            if (building["businesses"] is JArray businesses)
            {
                foreach (var business in businesses.OfType<JObject>())
                    if ((int?)business["profit"] is int profit && profit < 0) issues.Add($"business losing money: {business["name"]} (profit {profit})");
            }
            return issues;
        }

        // "LackResources" -> "lack resources".
        private static string Words(string camel)
        {
            var text = new System.Text.StringBuilder();
            foreach (var c in camel)
            {
                if (char.IsUpper(c) && text.Length > 0) text.Append(' ');
                text.Append(char.ToLowerInvariant(c));
            }
            return text.ToString();
        }

        private static JObject WithIssuesFirst(JObject result, JArray issues)
        {
            var ordered = new JObject { ["kind"] = result["kind"], ["name"] = result["name"] };
            ordered["issues"] = issues.Count > 0 ? (JToken)issues : "none found";
            foreach (var p in result.Properties())
                if (!ordered.ContainsKey(p.Name)) ordered[p.Name] = p.Value;
            return ordered;
        }

        private static JToken BuildingType(GameData g, Entity building, Entity prefab)
        {
            var em = g.EntityManager;
            if (em.TryGetComponent(prefab, out SpawnableBuildingData spawnable) && spawnable.m_ZonePrefab != Entity.Null)
            {
                var zone = g.PrefabName(spawnable.m_ZonePrefab);
                return "zoned: " + GameData.Localize($"Assets.NAME[{zone}]", zone);
            }
            if (em.TryGetComponent(prefab, out ServiceObjectData service) && service.m_Service != Entity.Null)
            {
                var name = g.PrefabName(service.m_Service);
                var building_ = g.PrefabName(prefab);
                return $"{GameData.Localize($"Services.NAME[{name}]", name)} service: {GameData.Localize($"Assets.NAME[{building_}]", building_)}";
            }
            var prefabName = g.PrefabName(prefab);
            return GameData.Localize($"Assets.NAME[{prefabName}]", prefabName);
        }

        private static JToken Status(EntityManager em, Entity building)
        {
            var status = new JArray();
            if (em.HasComponent<Abandoned>(building)) status.Add("abandoned");
            if (em.HasComponent<Condemned>(building)) status.Add("condemned");
            if (em.HasComponent<Destroyed>(building)) status.Add("destroyed");
            if (em.HasComponent<Game.Events.OnFire>(building)) status.Add("on fire");
            if (em.TryGetComponent(building, out Game.Objects.UnderConstruction construction)) status.Add($"under construction ({construction.m_Progress}%)");
            return status.Count > 0 ? status : null;
        }

        // Households living here, their size, happiness and rent.
        private static JToken Residents(GameData g, Entity building, Entity prefab)
        {
            var em = g.EntityManager;
            if (!em.HasComponent<ResidentialProperty>(building) || !em.TryGetBuffer(building, true, out DynamicBuffer<Renter> renters)) return null;

            int households = 0, residents = 0, happinessSum = 0;
            long rentSum = 0;
            foreach (var renter in renters)
            {
                if (!em.HasComponent<Household>(renter.m_Renter)) continue;
                households++;
                if (em.TryGetComponent(renter.m_Renter, out PropertyRenter rent)) rentSum += rent.m_Rent;
                if (!em.TryGetBuffer(renter.m_Renter, true, out DynamicBuffer<HouseholdCitizen> citizens)) continue;
                foreach (var member in citizens)
                {
                    if (CitizenUtils.IsDead(em, member.m_Citizen) || !em.TryGetComponent(member.m_Citizen, out Citizen citizen)) continue;
                    residents++;
                    happinessSum += citizen.Happiness;
                }
            }
            var result = new JObject
            {
                ["households"] = households,
                ["homes"] = em.TryGetComponent(prefab, out BuildingPropertyData property) ? property.m_ResidentialProperties : (JToken)null,
                ["residents"] = residents,
            };
            if (em.TryGetComponent(prefab, out BuildingPropertyData homes) && homes.m_ResidentialProperties > 0)
                result["percentFull"] = GameData.PercentFull(households, homes.m_ResidentialProperties);
            if (residents > 0) result["averageHappiness"] = happinessSum / residents;
            if (households > 0) result["averageRent"] = rentSum / households;
            return result;
        }

        // Companies renting space here (shops, offices, industry).
        private static JToken Businesses(GameData g, Entity building)
        {
            var em = g.EntityManager;
            if (!em.TryGetBuffer(building, true, out DynamicBuffer<Renter> renters)) return null;
            var result = new JArray();
            foreach (var renter in renters)
            {
                var company = renter.m_Renter;
                if (!em.HasComponent<CompanyData>(company)) continue;
                var entry = new JObject { ["name"] = g.Name(company) };
                // The company panel's figures (CompanySection.QueryCompanyData).
                // Not Profitability.m_Profitability: that's the change in worth
                // since the last update, and read 0 ("bankrupt") for a company
                // the panel showed making 1.2M profit (2026-10-11).
                if (em.TryGetComponent(company, out CompanyStatisticData stats))
                {
                    entry["income"] = stats.m_Income;
                    entry["profit"] = stats.m_Profit;
                    entry["bankBalance"] = stats.m_Worth;
                    entry["wagesPaid"] = stats.m_WagePaid;
                    entry["taxesPaid"] = stats.m_TaxPaid;
                    entry["resourcesBought"] = stats.m_CostBuyResource;
                }
                if (em.TryGetComponent(company, out WorkProvider work))
                {
                    entry["employees"] = g.BufferLength<Employee>(company);
                    entry["jobs"] = work.m_MaxWorkers;
                }
                if (em.TryGetComponent(company, out PropertyRenter rent)) entry["rent"] = rent.m_Rent;
                result.Add(entry);
            }
            return result.Count > 0 ? result : null;
        }

        // Workers of a service building (companies' workers are under businesses).
        private static JToken Staff(EntityManager em, Entity building)
        {
            if (!em.TryGetComponent(building, out WorkProvider work)) return null;
            var employees = em.TryGetBuffer(building, true, out DynamicBuffer<Employee> buffer) ? buffer.Length : 0;
            return new JObject { ["employees"] = employees, ["jobs"] = work.m_MaxWorkers };
        }

        // What a service building does and how full it is.
        private static JToken ServiceNumbers(GameData g, Entity building)
        {
            var em = g.EntityManager;
            var result = new JObject();
            if (em.HasComponent<Game.Buildings.Hospital>(building))
            {
                var patients = g.BufferLength<Patient>(building);
                var capacity = g.PrefabDataWithUpgrades<HospitalData>(building).m_PatientCapacity;
                result["patients"] = patients;
                result["patientCapacity"] = capacity;
                result["percentFull"] = GameData.PercentFull(patients, capacity);
            }
            if (em.HasComponent<Game.Buildings.School>(building))
            {
                var school = g.PrefabDataWithUpgrades<SchoolData>(building);
                result["schoolLevel"] = SchoolLevel(school.m_EducationLevel);
                var students = g.BufferLength<Game.Buildings.Student>(building);
                result["students"] = students;
                result["studentCapacity"] = school.m_StudentCapacity;
                result["percentFull"] = GameData.PercentFull(students, school.m_StudentCapacity);
            }
            if (em.HasComponent<Game.Buildings.PoliceStation>(building))
            {
                var held = g.BufferLength<Occupant>(building);
                var jail = g.PrefabDataWithUpgrades<PoliceStationData>(building).m_JailCapacity;
                result["inJail"] = held;
                result["jailCapacity"] = jail;
                result["jailPercentFull"] = GameData.PercentFull(held, jail);
            }
            if (em.HasComponent<Game.Buildings.Prison>(building))
            {
                var prisoners = g.BufferLength<Occupant>(building);
                var prison = g.PrefabDataWithUpgrades<PrisonData>(building).m_PrisonerCapacity;
                result["prisoners"] = prisoners;
                result["prisonerCapacity"] = prison;
                result["percentFull"] = GameData.PercentFull(prisoners, prison);
            }
            if (em.TryGetComponent(building, out Game.Buildings.DeathcareFacility deathcare))
            {
                var data = g.PrefabDataWithUpgrades<DeathcareFacilityData>(building);
                result["deathcareProcessingRate"] = Math.Round(g.Efficiency(building) * data.m_ProcessingRate, 1);
                if (data.m_LongTermStorage)
                {
                    result["cemeteryUsed"] = deathcare.m_LongTermStoredCount;
                    result["cemeteryCapacity"] = data.m_StorageCapacity;
                    result["cemeteryPercentFull"] = GameData.PercentFull(deathcare.m_LongTermStoredCount, data.m_StorageCapacity);
                }
            }
            if (em.HasComponent<Game.Buildings.GarbageFacility>(building))
                result["garbageProcessingRate"] = Math.Round(g.Efficiency(building) * g.PrefabDataWithUpgrades<GarbageFacilityData>(building).m_ProcessingSpeed);
            if (em.TryGetComponent(building, out ElectricityProducer power))
            {
                result["electricityProduction"] = power.m_LastProduction;
                result["electricityCapacity"] = power.m_Capacity;
                result["percentOfCapacity"] = GameData.PercentFull(power.m_LastProduction, power.m_Capacity);
            }
            if (em.TryGetComponent(building, out Game.Buildings.WaterPumpingStation pump))
            {
                result["waterPumped"] = pump.m_LastProduction;
                result["waterCapacity"] = pump.m_Capacity;
                result["percentOfCapacity"] = GameData.PercentFull(pump.m_LastProduction, pump.m_Capacity);
                result["waterPollution"] = Math.Round(pump.m_Pollution * 100f, 1);
            }
            if (em.TryGetComponent(building, out Game.Buildings.SewageOutlet sewage))
            {
                result["sewageProcessed"] = sewage.m_LastProcessed;
                result["sewagePurified"] = sewage.m_LastPurified;
                result["sewageCapacity"] = sewage.m_Capacity;
            }
            return result.Count > 0 ? result : null;
        }

        // The info panel's wording for Citizen.GetEducationLevel().
        private static string EducationName(int level)
        {
            switch (level)
            {
                case 0: return "uneducated";
                case 1: return "poorly educated";
                case 2: return "educated";
                case 3: return "well educated";
                case 4: return "highly educated";
                default: return level.ToString();
            }
        }

        private static string SchoolLevel(int level)
        {
            switch (level)
            {
                case 1: return "elementary";
                case 2: return "high school";
                case 3: return "college";
                case 4: return "university";
                default: return level.ToString();
            }
        }

        // Supply this building gets (wanted vs delivered), garbage, mail, crime.
        private static JToken Utilities(EntityManager em, Entity building)
        {
            var result = new JObject();
            if (em.TryGetComponent(building, out ElectricityConsumer electricity))
                result["electricity"] = new JObject { ["needed"] = electricity.m_WantedConsumption, ["delivered"] = electricity.m_FulfilledConsumption };
            if (em.TryGetComponent(building, out WaterConsumer water))
                result["water"] = new JObject
                {
                    ["needed"] = water.m_WantedConsumption,
                    ["freshDelivered"] = water.m_FulfilledFresh,
                    ["sewageHandled"] = water.m_FulfilledSewage,
                    ["pollutionPercent"] = Math.Round(water.m_Pollution * 100f, 1),
                };
            if (em.TryGetComponent(building, out GarbageProducer garbage)) result["garbageWaiting"] = garbage.m_Garbage;
            if (em.TryGetComponent(building, out MailProducer mail))
                result["mail"] = new JObject { ["toSend"] = mail.m_SendingMail, ["toReceive"] = mail.m_ReceivingMail };
            if (em.TryGetComponent(building, out CrimeProducer crime)) result["crimeProbability"] = Math.Round(crime.m_Crime, 1);
            return result.Count > 0 ? result : null;
        }

        // --- Roads ---

        // A street (what clicking a road selects: an Aggregate of segments) or
        // one segment. Numbers as vanilla RoadSection.OnProcess: traffic flow
        // and volume averaged over the street's segments for 4 times of day,
        // length, condition from wear, upkeep.
        private static JObject RoadInfo(GameData g, Entity entity)
        {
            var em = g.EntityManager;
            var street = entity;
            if (em.TryGetComponent(entity, out Aggregated aggregated) && aggregated.m_Aggregate != Entity.Null)
                street = aggregated.m_Aggregate;

            var edges = new System.Collections.Generic.List<Entity>();
            if (em.TryGetBuffer(street, true, out DynamicBuffer<AggregateElement> elements))
                foreach (var element in elements) edges.Add(element.m_Edge);
            else
                edges.Add(entity);

            var result = new JObject { ["kind"] = "road", ["name"] = g.Name(street) };
            Try(result, "type", () =>
            {
                var prefab = g.PrefabName(em.GetComponentData<PrefabRef>(edges[0]).m_Prefab);
                return GameData.Localize($"Assets.NAME[{prefab}]", prefab);
            });

            float length = 0f, upkeep = 0f, wearSum = 0f, worstWear = 0f;
            var flow = new float[4];
            var volume = new float[4];
            int roads = 0;
            var problems = new JArray();
            foreach (var edge in edges)
            {
                if (em.TryGetComponent(edge, out Game.Net.Curve curve)) length += curve.m_Length;
                if (em.TryGetComponent(edge, out Road road))
                {
                    roads++;
                    var distance = (road.m_TrafficFlowDistance0 + road.m_TrafficFlowDistance1) * 16f;
                    var speed = NetUtils.GetTrafficFlowSpeed(road) * 100f;
                    for (int i = 0; i < 4; i++)
                    {
                        volume[i] += distance[i] * 4f / 24f;
                        flow[i] += speed[i];
                    }
                }
                if (em.TryGetComponent(edge, out NetCondition condition))
                {
                    wearSum += (condition.m_Wear.x + condition.m_Wear.y) * 0.5f;
                    worstWear = Math.Max(worstWear, Math.Max(condition.m_Wear.x, condition.m_Wear.y));
                }
                if (em.TryGetComponent(edge, out PrefabRef prefabRef) && em.TryGetComponent(prefabRef.m_Prefab, out PlaceableNetData placeable))
                    upkeep += placeable.m_DefaultUpkeepCost;
                if (g.Problems(edge) is JArray edgeProblems)
                    foreach (var p in edgeProblems)
                        if (!problems.Any(q => JToken.DeepEquals(q, p))) problems.Add(p);
            }

            result["segments"] = edges.Count;
            result["lengthKm"] = Math.Round(length / 1000f, 2);
            if (roads > 0)
            {
                var times = new[] { "00:00", "06:00", "12:00", "18:00" };
                var flowByTime = new JObject();
                var volumeByTime = new JObject();
                for (int i = 0; i < 4; i++)
                {
                    flowByTime[times[i]] = Math.Round(flow[i] / roads);
                    volumeByTime[times[i]] = Math.Round(volume[i] / roads);
                }
                result["trafficFlowPercent"] = flowByTime;
                result["averageTrafficFlowPercent"] = Math.Round(flow.Sum() / roads / 4f);
                result["trafficVolumePercent"] = volumeByTime;
                result["conditionPercent"] = Math.Round(100f - wearSum / 10f * 100f / roads);
                result["worstConditionPercent"] = Math.Round(100f - worstWear / 10f * 100f);
            }
            result["upkeepPerMonth"] = Math.Round(upkeep);
            result["problems"] = problems;
            result["note"] = "Traffic flow is percent of free-flowing speed on this street (100 = no congestion), as the road's info panel. Traffic volume is how busy it is.";
            return result;
        }

        // --- Lines ---

        private static JObject Line(GameData g, Entity line)
        {
            var em = g.EntityManager;
            var data = TransportUIUtils.BuildTransportLine(line, em, g.Prefabs);
            var result = new JObject
            {
                ["kind"] = "transit line",
                ["name"] = g.Name(line),
                ["type"] = data.type.ToString(),
            };
            if (data.isCargo) result["cargo"] = true;
            if (!data.active) result["inactive"] = true;
            result["schedule"] = data.schedule.ToString();
            result["stops"] = data.stops;
            result["vehicles"] = data.vehicles;
            result[data.isCargo ? "cargoOnBoard" : "passengersOnBoard"] = data.cargo;
            result["usagePercent"] = Math.Round(data.usage * 100f);
            result["lengthKm"] = Math.Round(data.length / 1000f, 1);
            Try(result, "ticketPrice", () => em.TryGetComponent(line, out TransportLine transport) ? transport.m_TicketPrice : (JToken)null);
            Try(result, "problems", () => g.Problems(line));
            return result;
        }

        // --- Districts ---

        private static JObject DistrictInfo(GameData g, Entity district)
        {
            var em = g.EntityManager;
            var result = new JObject { ["kind"] = "district", ["name"] = g.Name(district) };
            Try(result, "policies", () =>
            {
                var active = new JArray();
                if (em.TryGetBuffer(district, true, out DynamicBuffer<Policy> policies))
                {
                    foreach (var policy in policies.Where(p => (p.m_Flags & PolicyFlags.Active) != 0))
                    {
                        var name = g.PrefabName(policy.m_Policy);
                        active.Add(GameData.Localize($"Policy.TITLE[{name}]", name));
                    }
                }
                return active;
            });
            Try(result, "buildings", () => DistrictBuildings(g, district));
            return result;
        }

        // Residents and households in the district's buildings, as the
        // residents section does for a selected district.
        private static JToken DistrictBuildings(GameData g, Entity district)
        {
            var em = g.EntityManager;
            int buildings = 0, households = 0, residents = 0;
            using (var all = g.DistrictedBuildingQuery.ToEntityArray(Unity.Collections.Allocator.Temp))
            {
                foreach (var building in all)
                {
                    if (em.GetComponentData<CurrentDistrict>(building).m_District != district) continue;
                    buildings++;
                    if (!em.HasComponent<ResidentialProperty>(building) || !em.TryGetBuffer(building, true, out DynamicBuffer<Renter> renters)) continue;
                    foreach (var renter in renters)
                    {
                        if (!em.TryGetBuffer(renter.m_Renter, true, out DynamicBuffer<HouseholdCitizen> citizens)) continue;
                        households++;
                        residents += citizens.Length;
                    }
                }
            }
            return new JObject { ["buildings"] = buildings, ["households"] = households, ["residents"] = residents };
        }

        // --- Citizens ---

        private static JObject CitizenInfo(GameData g, Entity entity)
        {
            var em = g.EntityManager;
            var citizen = em.GetComponentData<Citizen>(entity);
            var result = new JObject
            {
                ["kind"] = "citizen",
                ["name"] = g.Name(entity),
                ["age"] = citizen.GetAge().ToString(),
                ["education"] = EducationName(citizen.GetEducationLevel()),
                ["happiness"] = citizen.Happiness,
                ["wellbeing"] = citizen.m_WellBeing,
                ["health"] = citizen.m_Health,
            };
            Try(result, "job", () => em.TryGetComponent(entity, out Worker worker) ? g.Name(worker.m_Workplace) : null);
            Try(result, "school", () => em.TryGetComponent(entity, out Game.Citizens.Student student) ? g.Name(student.m_School) : null);
            Try(result, "home", () => em.TryGetComponent(entity, out HouseholdMember member) && em.TryGetComponent(member.m_Household, out PropertyRenter home)
                ? g.Name(home.m_Property) : (em.TryGetComponent(entity, out HouseholdMember m) && em.HasComponent<HomelessHousehold>(m.m_Household) ? "homeless" : null));
            Try(result, "healthProblem", () => em.TryGetComponent(entity, out HealthProblem problem) && problem.m_Flags != HealthProblemFlags.None ? problem.m_Flags.ToString() : null);
            return result;
        }
    }
}
