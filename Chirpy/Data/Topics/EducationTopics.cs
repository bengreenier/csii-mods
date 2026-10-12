using Game.Prefabs;
using Newtonsoft.Json.Linq;
using Unity.Collections;

namespace Chirpy.Data.Topics
{
    // Vanilla's education info view (EducationInfoviewUISystem): students and
    // student capacity of working schools per level. Its "eligible" counts (a
    // probability model over every citizen) are left out.
    public static class EducationTopics
    {
        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("schools", "schools",
                    "Students vs student places at elementary schools, high schools, colleges and universities.",
                    "A level is full when students reach capacity; new students then can't enroll. Residents' education levels are in the population topic; school budgets and staff are in the services topic.")
                .Keywords("school", "schools", "students", "university", "universities", "college", "colleges", "enroll", "classroom")
                .Metric("elementarySchool", "Elementary school students and capacity", Unit.Count, () => Level(g, 1))
                .Metric("highSchool", "High school students and capacity", Unit.Count, () => Level(g, 2))
                .Metric("college", "College students and capacity", Unit.Count, () => Level(g, 3))
                .Metric("university", "University students and capacity", Unit.Count, () => Level(g, 4));
        }

        private static JObject Level(GameData g, int level)
        {
            var totals = g.PerRead("schools", () =>
            {
                // Index = SchoolData.m_EducationLevel (1-4): x = students, y = capacity.
                var result = new (int students, int capacity)[5];
                using (var schools = g.SchoolQuery.ToEntityArray(Allocator.Temp))
                {
                    foreach (var school in schools)
                    {
                        if (g.Efficiency(school) == 0f) continue;
                        var data = g.PrefabDataWithUpgrades<SchoolData>(school);
                        if (data.m_EducationLevel < 1 || data.m_EducationLevel > 4) continue;
                        result[data.m_EducationLevel].students += g.BufferLength<Game.Buildings.Student>(school);
                        result[data.m_EducationLevel].capacity += data.m_StudentCapacity;
                    }
                }
                return result;
            });
            return new JObject
            {
                ["students"] = totals[level].students,
                ["capacity"] = totals[level].capacity,
                ["percentFull"] = GameData.PercentFull(totals[level].students, totals[level].capacity),
            };
        }
    }
}
