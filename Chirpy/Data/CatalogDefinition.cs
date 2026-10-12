using Chirpy.Data.Sources;
using Chirpy.Data.Things;
using Chirpy.Data.Topics;

namespace Chirpy.Data
{
    // Every topic, bulk source and list kind, in the order the model sees
    // them. Shared by the mod (ChirpyUISystem) and the evaluation
    // (Chirpy.Eval, which passes no GameData), so both offer the same tools.
    public static class CatalogDefinition
    {
        public static Catalog Build(GameData g)
        {
            var b = new CatalogBuilder();
            CityTopics.Register(b, g);
            EconomyTopics.Register(b, g);
            DemandTopics.Register(b, g);
            PeopleTopics.Register(b, g);
            HappinessTopics.Register(b, g);
            SafetyTopics.Register(b, g);
            HealthTopics.Register(b, g);
            EducationTopics.Register(b, g);
            GarbageTopics.Register(b, g);
            PollutionTopics.Register(b, g);
            ChirperTopics.Register(b, g);
            ServiceTopics.Register(b, g);
            ProblemTopics.Register(b, g);
            UtilityTopics.Register(b, g);
            ResourceTopics.Register(b, g);
            TransportTopics.Register(b, g);
            TrafficTopics.Register(b, g);
            LineTopics.Register(b, g);
            MiscTopics.Register(b, g);
            StatisticsSource.Register(b, g);
            Lister.Register(b);
            return b.Build();
        }
    }
}
