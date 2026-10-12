using System.Collections.Generic;
using System.Linq;
using Game.Notifications;
using Game.Prefabs;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;

namespace Chirpy.Data.Topics
{
    // Notification icons over buildings and roads, grouped by type. Any
    // notification type the game (or a mod) adds shows up by itself.
    public static class ProblemTopics
    {
        // Problem types listed, most common first.
        private const int kMaxProblemTypes = 15;

        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("problems", "the city's problems",
                    "Problems shown as icons over buildings and roads right now (no electricity, garbage, traffic jams, sick citizens...), most common first. For 'what's wrong'.")
                .Keywords("wrong", "problem", "problems", "issue", "issues", "broken", "fix")
                .Metric("problems", "Each kind of problem and how many places have it", Unit.Mixed, () => Problems(g));
        }

        private static JToken Problems(GameData g)
        {
            var counts = new Dictionary<Entity, (int count, IconPriority priority)>();
            using (var icons = g.IconQuery.ToComponentDataArray<Icon>(Allocator.Temp))
            using (var prefabs = g.IconQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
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
                var name = g.PrefabName(pair.Key);
                problems.Add(new JObject
                {
                    ["problem"] = GameData.Localize($"Notifications.TITLE[{name}]", name),
                    ["places"] = pair.Value.count,
                    ["severity"] = pair.Value.priority.ToString(),
                });
            }
            if (counts.Count > kMaxProblemTypes)
                problems.Add($"...and {counts.Count - kMaxProblemTypes} rarer kinds");
            return problems;
        }
    }
}
