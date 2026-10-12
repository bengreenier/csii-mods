namespace Chirpy.Data.Topics
{
    // Raw game units: the info views format these, and the conversion isn't
    // checked (docs/chirpy.md). Comparing production with consumption is what
    // matters.
    public static class UtilityTopics
    {
        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("electricity", "electricity",
                    "Electricity production, consumption, how much demand is met, and battery storage.",
                    "Fulfilled consumption below consumption means a shortage.")
                .Keywords("electricity", "power", "electric", "blackout", "energy", "battery")
                .Metric("production", "Electricity produced", Unit.Raw, () => g.Electricity.production)
                .Metric("consumption", "Electricity needed", Unit.Raw, () => g.Electricity.consumption)
                .Metric("fulfilledConsumption", "Electricity delivered", Unit.Raw, () => g.Electricity.fulfilledConsumption)
                .Metric("batteryCharge", "Energy stored in batteries", Unit.Raw, () => g.Electricity.batteryCharge)
                .Metric("batteryCapacity", "Battery storage capacity", Unit.Raw, () => g.Electricity.batteryCapacity);

            b.Topic("water", "water and sewage",
                    "Fresh water capacity and consumption, sewage capacity and how much of each demand is met.",
                    "Fulfilled below consumption (or production for sewage) means a shortage. Per-pump numbers, including water pollution at each pump, come from list with kind water.")
                .Keywords("water", "sewage", "drinking", "shortage", "pump", "pumps")
                .Metric("waterCapacity", "Fresh water pumping capacity", Unit.Raw, () => g.Water.freshCapacity)
                .Metric("waterConsumption", "Fresh water needed", Unit.Raw, () => g.Water.freshConsumption)
                .Metric("waterFulfilled", "Fresh water delivered", Unit.Raw, () => g.Water.fulfilledFreshConsumption)
                .Metric("sewageCapacity", "Sewage treatment capacity", Unit.Raw, () => g.Water.sewageCapacity)
                .Metric("sewageProduction", "Sewage produced", Unit.Raw, () => g.Water.sewageConsumption)
                .Metric("sewageHandled", "Sewage handled", Unit.Raw, () => g.Water.fulfilledSewageConsumption);
        }
    }
}
