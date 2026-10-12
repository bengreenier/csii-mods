using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Entities;

namespace Chirpy.Data.Things
{
    // Finds the thing a name refers to, for describe("Bus line 3"): transit
    // lines, districts and placed (non-zoned) buildings, by the name the game
    // shows. An exact match wins, then a name containing the text, then the
    // text containing a name.
    public static class Finder
    {
        public static Entity Find(GameData g, string text, out List<string> suggestions)
        {
            suggestions = new List<string>();
            var wanted = Normalize(text);
            if (wanted.Length == 0) return Entity.Null;

            var candidates = new List<(Entity entity, string name)>();
            Add(g, g.LineQuery, candidates);
            Add(g, g.DistrictQuery, candidates);
            Add(g, g.PlacedBuildingQuery, candidates);

            var exact = candidates.FirstOrDefault(c => Normalize(c.name) == wanted);
            if (exact.entity != Entity.Null) return exact.entity;

            var containing = candidates.Where(c => Normalize(c.name).Contains(wanted)).ToList();
            if (containing.Count == 1) return containing[0].entity;

            var contained = candidates.Where(c => c.name.Length >= 3 && wanted.Contains(Normalize(c.name))).OrderByDescending(c => c.name.Length).ToList();
            if (containing.Count == 0 && contained.Count > 0) return contained[0].entity;

            // Ambiguous or nothing: offer names to pick from.
            suggestions = (containing.Count > 0 ? containing : contained)
                .Select(c => c.name).Distinct().Take(8).ToList();
            return Entity.Null;
        }

        // Names of everything describe can find by name, for the Router.
        // Rendering every name takes a moment in a big city, so they're kept
        // for half a minute.
        private static List<string> s_Names;
        private static float s_NamesTime = -1000f;

        public static void ClearNames() => s_Names = null;

        public static List<string> Names(GameData g)
        {
            var now = UnityEngine.Time.realtimeSinceStartup;
            if (s_Names != null && now - s_NamesTime < 30f) return s_Names;
            var candidates = new List<(Entity entity, string name)>();
            Add(g, g.LineQuery, candidates);
            Add(g, g.DistrictQuery, candidates);
            Add(g, g.PlacedBuildingQuery, candidates);
            s_Names = candidates.Select(c => c.name).Distinct().ToList();
            s_NamesTime = now;
            return s_Names;
        }

        private static void Add(GameData g, EntityQuery query, List<(Entity, string)> candidates)
        {
            using (var entities = query.ToEntityArray(Allocator.Temp))
            {
                foreach (var entity in entities)
                {
                    var name = g.Name(entity);
                    if (!string.IsNullOrEmpty(name)) candidates.Add((entity, name));
                }
            }
        }

        private static string Normalize(string text) =>
            string.Join(" ", (text ?? "").ToLowerInvariant().Split(new[] { ' ', '\t', '"', '\'', '#' }, StringSplitOptions.RemoveEmptyEntries));
    }
}
