using System.Linq;
using System.Text.RegularExpressions;
using Colossal.Entities;
using Game.Common;
using Game.Prefabs;
using Game.Triggers;
using Game.UI.Localization;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;

namespace Chirpy.Data.Topics
{
    // The Chirper feed: what citizens and city accounts are posting, newest
    // first, with the text the game shows. Built as vanilla's ChirperUISystem
    // does (message id from the prefab's RandomLocalization plus the chirp's
    // index; LINK_n placeholders filled with the linked names).
    public static class ChirperTopics
    {
        // Chirps returned, newest first.
        private const int kMaxChirps = 12;

        private static readonly Regex kLink = new Regex(@"\{LINK_(\d+)\}");

        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("chirper", "Chirper",
                    "What citizens are posting on Chirper right now: their complaints and praise, newest first. Good for 'what do people think' or 'why are they unhappy'.",
                    "Each chirp names who posted it and how many likes it has.")
                .Keywords("chirper", "chirps", "chirp", "saying", "posts", "posting", "tweets", "complaining", "complain", "opinion", "think", "social", "media", "online", "internet", "feed")
                .Metric("chirps", "Recent chirps, newest first", Unit.Text, () => Chirps(g));
        }

        private static JArray Chirps(GameData g)
        {
            var em = g.EntityManager;
            var result = new JArray();
            using (var entities = g.ChirpQuery.ToEntityArray(Allocator.Temp))
            {
                var newest = entities
                    .Select(e => (entity: e, chirp: em.GetComponentData<Game.Triggers.Chirp>(e)))
                    .OrderByDescending(x => x.chirp.m_CreationFrame)
                    .Take(kMaxChirps);
                foreach (var (entity, chirp) in newest)
                {
                    var text = Text(g, entity);
                    if (string.IsNullOrEmpty(text)) continue;
                    var from = g.Name(chirp.m_Sender);
                    var entry = new JObject();
                    if (!string.IsNullOrEmpty(from)) entry["from"] = from;
                    entry["text"] = text;
                    entry["likes"] = chirp.m_Likes;
                    result.Add(entry);
                }
            }
            return result;
        }

        private static string Text(GameData g, Entity chirp)
        {
            var em = g.EntityManager;
            if (!em.TryGetComponent(chirp, out PrefabRef prefabRef)) return "";
            if (!em.TryGetBuffer(chirp, true, out DynamicBuffer<RandomLocalizationIndex> indices) || indices.Length == 0) return "";
            if (!g.Prefabs.TryGetPrefab(prefabRef.m_Prefab, out PrefabBase prefab) || !prefab.TryGet(out RandomLocalization localization)) return "";

            var id = LocalizationUtils.AppendIndex(localization.m_LocalizationID, indices[0]);
            var text = GameData.Localize(id, "");
            if (text.Length == 0) return "";

            em.TryGetBuffer(chirp, true, out DynamicBuffer<ChirpEntity> links);
            return kLink.Replace(text, match =>
            {
                var index = int.Parse(match.Groups[1].Value) - 1;
                return links.IsCreated && index >= 0 && index < links.Length ? g.Name(links[index].m_Entity, omitBrand: true) : "";
            });
        }
    }
}
