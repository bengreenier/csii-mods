using Game.City;
using Game.Simulation;
using Newtonsoft.Json.Linq;

namespace Chirpy.Data.Topics
{
    public static class CityTopics
    {
        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("city", "the city overview",
                    "Overview: name, date, population, money, average happiness and health, milestone and XP, simulation speed. Start here for 'how is my city doing'.")
                .Metric("cityName", "The city's name", Unit.Text, () => g.CityConfiguration.cityName)
                .Metric("dateTime", "In-game date and time", Unit.Text, () => g.Time.GetCurrentDateTime().ToString("yyyy-MM-dd HH:mm"))
                .Metric("population", "Residents", Unit.Count, () => g.CityComponent<Population>().m_Population)
                .Metric("households", "Households", Unit.Count, () => g.Statistics.GetStatisticValue(StatisticType.HouseholdCount))
                .Metric("averageHappiness", "Average citizen happiness", Unit.Score0To100, () => g.CityComponent<Population>().m_AverageHappiness)
                .Metric("averageHealth", "Average citizen health", Unit.Score0To100, () => g.CityComponent<Population>().m_AverageHealth)
                .Metric("money", "Money in the treasury", Unit.Money, () =>
                {
                    var money = g.CityComponent<PlayerMoney>();
                    return money.m_Unlimited ? (JToken)"unlimited" : money.money;
                })
                .Metric("balancePerMonth", "Income minus expenses", Unit.MoneyPerMonth, () => g.Budget.GetBalance())
                .Metric("milestone", "Milestones reached", Unit.Count, () => g.CityComponent<MilestoneLevel>().m_AchievedMilestone)
                .Metric("xp", "Total XP earned", Unit.Count, () => g.CityComponent<XP>().m_XP)
                .Metric("nextMilestoneXp", "Total XP the next milestone needs", Unit.Count, () =>
                {
                    var next = g.NextMilestoneXp(g.CityComponent<MilestoneLevel>().m_AchievedMilestone);
                    return next.HasValue ? (JToken)next.Value : "all milestones reached";
                })
                .Metric("simulation", "Simulation speed", Unit.Text, () =>
                {
                    var speed = g.Simulation.selectedSpeed;
                    return speed <= 0f ? "paused" : $"speed {speed:0.#}x";
                });
        }
    }
}
