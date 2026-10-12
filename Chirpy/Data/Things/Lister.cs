using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.Entities;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;

namespace Chirpy.Data.Things
{
    // The list tool: every building of one kind with its key numbers, the
    // ones with problems first, so "which schools are full?" or "which
    // hospitals aren't working?" can be answered in one call.
    public static class Lister
    {
        private sealed class Kind
        {
            public string Id;
            public string Title;
            public string Description;
            public Func<GameData, EntityQuery> Query;
        }

        private static readonly Kind[] kKinds =
        {
            new Kind { Id = "hospitals", Title = "hospitals and clinics", Description = "Hospitals and clinics: patients vs capacity", Query = g => g.HospitalQuery },
            new Kind { Id = "schools", Title = "schools", Description = "Schools of every level: students vs capacity", Query = g => g.SchoolQuery },
            new Kind { Id = "police", Title = "police stations", Description = "Police stations: jail use", Query = g => g.PoliceStationQuery },
            new Kind { Id = "prisons", Title = "prisons", Description = "Prisons: prisoners vs capacity", Query = g => g.PrisonQuery },
            new Kind { Id = "fire", Title = "fire stations", Description = "Fire stations", Query = g => g.FireStationQuery },
            new Kind { Id = "deathcare", Title = "cemeteries and crematoriums", Description = "Cemeteries and crematoriums: processing and space", Query = g => g.DeathcareQuery },
            new Kind { Id = "garbage", Title = "garbage facilities", Description = "Landfills, incinerators and recycling: processing and storage", Query = g => g.GarbageFacilityQuery },
            new Kind { Id = "power", Title = "power plants", Description = "Power plants: production vs capacity", Query = g => g.PowerPlantQuery },
            new Kind { Id = "water", Title = "water pumps", Description = "Water pumping stations: pumped vs capacity, pollution", Query = g => g.WaterPumpQuery },
            new Kind { Id = "sewage", Title = "sewage outlets", Description = "Sewage outlets and treatment plants", Query = g => g.SewageOutletQuery },
            new Kind { Id = "lines", Title = "transit lines and routes", Description = "Bus, tram, subway, train, ship and plane lines: how full, vehicles, stops", Query = g => g.LineQuery },
        };

        public static void Register(CatalogBuilder b)
        {
            foreach (var kind in kKinds) b.Kind(kind.Id, kind.Title, kind.Description);
        }

        public static JObject List(GameData g, string kindId)
        {
            var kind = kKinds.First(k => string.Equals(k.Id, kindId, StringComparison.OrdinalIgnoreCase));
            var entries = new List<(JObject entry, int problems, int efficiency)>();
            using (var buildings = kind.Query(g).ToEntityArray(Allocator.Temp))
            {
                foreach (var building in buildings)
                {
                    var described = Describer.Describe(g, building);
                    var entry = new JObject { ["name"] = described["name"] };
                    var efficiency = 100;
                    if (described["efficiency"] is JObject eff)
                    {
                        efficiency = (int?)eff["percent"] ?? 100;
                        entry["efficiencyPercent"] = efficiency;
                        if (eff["changes"] is JObject changes && changes.Count > 0) entry["efficiencyLoweredBy"] = changes;
                    }
                    if (described["status"] != null) entry["status"] = described["status"];
                    if (described["service"] is JObject service)
                        foreach (var property in service.Properties()) entry[property.Name] = property.Value;
                    if (described["staff"] != null) entry["staff"] = described["staff"];
                    if ((string)described["kind"] == "transit line")
                    {
                        foreach (var key in new[] { "type", "inactive", "stops", "vehicles", "passengersOnBoard", "cargoOnBoard", "usagePercent", "ticketPrice" })
                            if (described[key] != null) entry[key] = described[key];
                    }
                    var problems = described["problems"] as JArray;
                    if (problems != null && problems.Count > 0) entry["problems"] = problems;
                    if (described["district"] != null) entry["district"] = described["district"];
                    entries.Add((entry, problems?.Count ?? 0, efficiency));
                }
            }

            var sorted = entries.OrderByDescending(e => e.problems).ThenBy(e => e.efficiency).Select(e => e.entry).ToList();
            return new JObject
            {
                ["kind"] = kind.Id,
                ["count"] = sorted.Count,
                ["note"] = "Buildings with problems or low efficiency first.",
                ["buildings"] = TopicReader.Cap(new JArray(sorted)),
            };
        }

        public static string Title(string kindId) =>
            kKinds.FirstOrDefault(k => string.Equals(k.Id, kindId, StringComparison.OrdinalIgnoreCase))?.Title ?? kindId;
    }
}
