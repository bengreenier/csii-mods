using Chirpy.Data.Sources;
using Game.City;
using Newtonsoft.Json.Linq;

namespace Chirpy.Data.Topics
{
    // From the game's household, workplace and property counts (updated a few
    // times per in-game day).
    public static class PeopleTopics
    {
        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("population", "population details",
                    "Residents (and whether that's growing), births and deaths, by age group and education level, students, people moving in and away, homelessness.")
                .Keywords("old", "age", "ages", "young", "kids", "children", "teens", "adults", "seniors", "elderly", "births", "born", "deaths", "died", "homeless", "homelessness", "moving")
                .Metric("residents", "Residents", Unit.Count, () => g.CityComponent<Population>().m_Population,
                    StatisticsSource.Trend(g, StatisticType.Population), "population")
                .Metric("births", "Births (Statistics panel)", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.BirthRate),
                    StatisticsSource.Trend(g, StatisticType.BirthRate), "births")
                .Metric("deaths", "Deaths (Statistics panel)", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.DeathRate),
                    StatisticsSource.Trend(g, StatisticType.DeathRate), "deaths")
                .Metric("citizensMovedIn", "Citizens who moved in (Statistics panel)", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.CitizensMovedIn),
                    StatisticsSource.Trend(g, StatisticType.CitizensMovedIn), "citizens moving in")
                .Metric("citizensMovedAway", "Citizens who moved away (Statistics panel)", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.CitizensMovedAway),
                    StatisticsSource.Trend(g, StatisticType.CitizensMovedAway), "citizens moving away")
                .Metric("ages", "Residents by age group", Unit.Count, () => new JObject
                {
                    ["children"] = g.Households.ChildrenCount,
                    ["teens"] = g.Households.TeenCount,
                    ["adults"] = g.Households.AdultCount,
                    ["seniors"] = g.Households.SeniorCount,
                })
                .Metric("education", "Residents by education level", Unit.Count, () => new JObject
                {
                    ["uneducated"] = g.Households.UneducatedCount,
                    ["poorlyEducated"] = g.Households.PoorlyEducatedCount,
                    ["educated"] = g.Households.EducatedCount,
                    ["wellEducated"] = g.Households.WellEducatedCount,
                    ["highlyEducated"] = g.Households.HighlyEducatedCount,
                })
                .Metric("students", "Residents studying", Unit.Count, () => g.Households.StudentCount)
                .Metric("movingInCitizens", "People on their way to move in", Unit.Count, () => g.Households.MovingInCitizenCount)
                .Metric("movingAwayHouseholds", "Households moving away", Unit.Count, () => g.Households.MovingAwayHouseholdCount)
                .Metric("homelessCitizens", "Homeless people", Unit.Count, () => g.Households.HomelessCitizenCount,
                    StatisticsSource.Trend(g, StatisticType.HomelessCount), "homeless people")
                .Metric("homelessnessRate", "Share of residents who are homeless", Unit.Percent, () => GameData.Round(g.Households.HomelessnessRate))
                .Metric("touristCitizens", "Tourists staying in the city", Unit.Count, () => g.Households.TouristCitizenCount);

            b.Topic("employment", "jobs and workers",
                    "Workers, unemployment rate, and free and total jobs by education level. For 'are there enough jobs/workers'.")
                .Keywords("job", "jobs", "unemployed", "unemployment", "workers", "work", "workforce", "employment")
                .Metric("workingAgeCitizens", "Residents who can work", Unit.Count, () => g.Households.WorkableCitizenCount)
                .Metric("workers", "Residents with a job", Unit.Count, () => g.Households.CityWorkerCount)
                .Metric("unemploymentRate", "Share of working-age residents without a job", Unit.Percent, () => GameData.Round(g.Households.UnemploymentRate))
                .Metric("unemployed", "Residents without a job", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.Unemployed),
                    StatisticsSource.Trend(g, StatisticType.Unemployed), "unemployed residents")
                .Metric("commuterHouseholds", "Households commuting in from outside the city", Unit.Count, () => g.Households.CommuterHouseholdCount)
                .Metric("freeJobs", "Open jobs by education level they need", Unit.Count, () => GameData.WorkplacesByEducation(g.Workplaces.m_LastFreeWorkplaces))
                .Metric("totalJobs", "All jobs by education level they need", Unit.Count, () => GameData.WorkplacesByEducation(g.Workplaces.m_LastTotalWorkplaces));

            b.Topic("housing", "housing",
                    "Free and total homes by zone density (low, medium, high), shelter space and the cheapest free rent.")
                .Keywords("home", "homes", "house", "houses", "housing", "apartments", "rent", "vacancy", "vacant")
                .Metric("freeHomes", "Empty homes by density", Unit.Count, () => new JObject
                {
                    ["lowDensity"] = g.ResidentialProperties.FreeProperties.x,
                    ["mediumDensity"] = g.ResidentialProperties.FreeProperties.y,
                    ["highDensity"] = g.ResidentialProperties.FreeProperties.z,
                })
                .Metric("totalHomes", "All homes by density", Unit.Count, () => new JObject
                {
                    ["lowDensity"] = g.ResidentialProperties.TotalProperties.x,
                    ["mediumDensity"] = g.ResidentialProperties.TotalProperties.y,
                    ["highDensity"] = g.ResidentialProperties.TotalProperties.z,
                })
                .Metric("freeShelterSpace", "Free places in homeless shelters", Unit.Count, () => g.ResidentialProperties.FreeShelterCapacity)
                .Metric("totalShelterSpace", "All places in homeless shelters", Unit.Count, () => g.ResidentialProperties.TotalShelterCapacity)
                .Metric("cheapestFreeRent", "Lowest asking rent of an empty home", Unit.Money, () => g.ResidentialProperties.MinFreeAskingRent);
        }
    }
}
