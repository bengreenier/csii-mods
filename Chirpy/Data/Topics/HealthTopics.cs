using Chirpy.Data.Sources;
using Colossal.Entities;
using Game.Buildings;
using Game.Citizens;
using Game.City;
using Game.Prefabs;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;

namespace Chirpy.Data.Topics
{
    // Vanilla's healthcare info view (HealthcareInfoviewUISystem), recomputed:
    // sick residents, hospital patients vs capacity, deathcare processing and
    // cemetery space. Buildings at 0 efficiency (no power, no staff...) don't
    // count, as in the info view.
    public static class HealthTopics
    {
        private struct Health
        {
            public int Sick;
            public int Patients;
            public int PatientCapacity;
            public float DeathcareRate;
            public int CemeteryUsed;
            public int CemeteryCapacity;
        }

        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("healthcare", "healthcare and deathcare",
                    "Sick citizens, hospital and clinic patients vs capacity, how fast hearses and crematoriums handle the dead, and cemetery space.",
                    "Enough healthcare means patient capacity at or above the number of sick. Deathcare is enough when its processing rate keeps up with deaths. " +
                    "Average health is in the city topic; healthcare's budget, upkeep and staff are in the services topic.")
                .Keywords("hospital", "hospitals", "clinic", "clinics", "sick", "ill", "illness", "health", "doctor", "doctors", "cemetery", "cemeteries", "dead", "deathcare", "crematorium")
                .Metric("sickCitizens", "Residents who are sick or injured", Unit.Count, () => Read(g).Sick)
                .Metric("hospitalPatients", "Patients in hospitals and clinics", Unit.Count, () => Read(g).Patients)
                .Metric("hospitalCapacity", "Patient places in working hospitals and clinics", Unit.Count, () => Read(g).PatientCapacity)
                .Metric("hospitalPercentFull", "How full hospitals and clinics are", Unit.Percent, () => GameData.PercentFull(Read(g).Patients, Read(g).PatientCapacity))
                .Metric("recentDeaths", "Deaths (Statistics panel)", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.DeathRate))
                .Metric("deathcareProcessingRate", "How many bodies deathcare can handle (game units, compare with deaths)", Unit.Raw, () => GameData.Round(Read(g).DeathcareRate))
                .Metric("cemeteryUsed", "Bodies stored in cemeteries", Unit.Count, () => Read(g).CemeteryUsed)
                .Metric("cemeteryCapacity", "Cemetery space", Unit.Count, () => Read(g).CemeteryCapacity)
                .Metric("cemeteryPercentFull", "How full cemeteries are", Unit.Percent, () => GameData.PercentFull(Read(g).CemeteryUsed, Read(g).CemeteryCapacity));
        }

        private static Health Read(GameData g) => g.PerRead("health", () =>
        {
            var result = new Health { Sick = CountSick(g) };
            var em = g.EntityManager;

            using (var hospitals = g.HospitalQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (var hospital in hospitals)
                {
                    if (g.Efficiency(hospital) == 0f) continue;
                    result.Patients += g.BufferLength<Patient>(hospital);
                    result.PatientCapacity += g.PrefabDataWithUpgrades<HospitalData>(hospital).m_PatientCapacity;
                }
            }

            using (var facilities = g.DeathcareQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (var facility in facilities)
                {
                    var efficiency = g.Efficiency(facility);
                    if (efficiency == 0f) continue;
                    var data = g.PrefabDataWithUpgrades<DeathcareFacilityData>(facility);
                    if (data.m_LongTermStorage)
                    {
                        result.CemeteryUsed += em.GetComponentData<Game.Buildings.DeathcareFacility>(facility).m_LongTermStoredCount;
                        result.CemeteryCapacity += data.m_StorageCapacity;
                    }
                    result.DeathcareRate += efficiency * data.m_ProcessingRate;
                }
            }
            return result;
        });

        // Living residents of moved-in households who are sick or injured
        // (HealthcareInfoviewUISystem.CalculateAverageHealthJob).
        private static int CountSick(GameData g)
        {
            var em = g.EntityManager;
            var sick = 0;
            using (var households = g.ResidentHouseholdQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (var household in households)
                {
                    if ((em.GetComponentData<Household>(household).m_Flags & HouseholdFlags.MovedIn) == 0) continue;
                    foreach (var member in em.GetBuffer<HouseholdCitizen>(household, true))
                    {
                        var citizen = member.m_Citizen;
                        if (CitizenUtils.IsDead(em, citizen) || !IsResident(em, citizen)) continue;
                        if (em.TryGetComponent(citizen, out HealthProblem problem)
                            && (problem.m_Flags & (HealthProblemFlags.Sick | HealthProblemFlags.Injured)) != 0)
                            sick++;
                    }
                }
            }
            return sick;
        }

        // CitizenUtils.TryGetResident, through EntityManager.
        public static bool IsResident(EntityManager em, Entity citizen) =>
            em.TryGetComponent(citizen, out Citizen data)
            && (data.m_State & (CitizenFlags.MovingAwayReachOC | CitizenFlags.Tourist | CitizenFlags.Commuter)) == 0;
    }
}
