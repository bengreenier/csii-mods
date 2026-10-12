using System;
using Game.UI.InGame;
using Newtonsoft.Json.Linq;

namespace Chirpy.Data.Topics
{
    // Every public transport and cargo line, as the transportation overview
    // lists them. TransportUIUtils.BuildTransportLine reads each line's route
    // entities directly (stops, vehicles, load, length), so it's used as is.
    public static class LineTopics
    {
        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("lines", "transit lines",
                    "Each bus, tram, subway, train, ship and plane line: stops, vehicles, how full the vehicles are, and whether it runs. For 'how is line X doing' or 'which lines are overcrowded'.",
                    "usagePercent is how full the line's vehicles are right now (passengers or cargo vs capacity). Length is in km. " +
                    "City-wide passenger totals are in the transport topic.")
                .Keywords("line", "lines", "route", "routes", "overcrowded", "crowded")
                .Metric("lines", "Each line, sorted as in the transportation overview", Unit.Mixed, () => Lines(g));
        }

        private static JArray Lines(GameData g)
        {
            var result = new JArray();
            var lines = TransportUIUtils.GetSortedLines(g.LineQuery, g.EntityManager, g.Prefabs);
            try
            {
                foreach (var line in lines)
                {
                    var entry = new JObject
                    {
                        ["name"] = g.Name(line.entity),
                        ["type"] = line.type.ToString(),
                    };
                    if (line.isCargo) entry["cargo"] = true;
                    if (!line.active) entry["inactive"] = true;
                    entry["schedule"] = line.schedule.ToString();
                    entry["stops"] = line.stops;
                    entry["vehicles"] = line.vehicles;
                    entry[line.isCargo ? "cargoOnBoard" : "passengersOnBoard"] = line.cargo;
                    entry["usagePercent"] = Math.Round(line.usage * 100f);
                    entry["lengthKm"] = Math.Round(line.length / 1000f, 1);
                    result.Add(entry);
                }
            }
            finally
            {
                lines.Dispose();
            }
            return result;
        }
    }
}
