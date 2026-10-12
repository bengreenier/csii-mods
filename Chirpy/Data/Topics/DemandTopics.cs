using System;

namespace Chirpy.Data.Topics
{
    public static class DemandTopics
    {
        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("demand", "zoning demand",
                    "Demand for new residential (low, medium, high density), commercial, industrial and office buildings, and the factors raising or lowering each.",
                    "Each demand is 0-100 (higher = more wanted). Factors: positive raises demand, negative lowers it. " +
                    "These are the game's targets; the demand bars in the game ease toward them, so they can briefly differ.")
                .Keywords("zone", "zones", "zoning", "build", "demand", "growth")
                .Metric("residentialLow", "Low-density residential demand and factors", Unit.Mixed,
                    () => GameData.Zone(g.ResidentialDemand.buildingDemand.x, g.ResidentialDemand.GetLowDensityDemandFactors(out var deps), deps))
                .Metric("residentialMedium", "Medium-density residential demand and factors", Unit.Mixed,
                    () => GameData.Zone(g.ResidentialDemand.buildingDemand.y, g.ResidentialDemand.GetMediumDensityDemandFactors(out var deps), deps))
                .Metric("residentialHigh", "High-density residential demand and factors", Unit.Mixed,
                    () => GameData.Zone(g.ResidentialDemand.buildingDemand.z, g.ResidentialDemand.GetHighDensityDemandFactors(out var deps), deps))
                .Metric("commercial", "Commercial demand and factors", Unit.Mixed,
                    () => GameData.Zone(g.CommercialDemand.buildingDemand, g.CommercialDemand.GetDemandFactors(out var deps), deps))
                // As the vanilla demand bars: industry counts storage demand too.
                .Metric("industrial", "Industrial demand and factors", Unit.Mixed,
                    () => GameData.Zone(Math.Max(g.IndustrialDemand.industrialBuildingDemand, g.IndustrialDemand.storageBuildingDemand),
                        g.IndustrialDemand.GetIndustrialDemandFactors(out var deps), deps))
                .Metric("office", "Office demand and factors", Unit.Mixed,
                    () => GameData.Zone(g.IndustrialDemand.officeBuildingDemand, g.IndustrialDemand.GetOfficeDemandFactors(out var deps), deps));
        }
    }
}
