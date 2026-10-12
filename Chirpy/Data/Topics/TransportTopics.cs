using Chirpy.Data.Sources;
using Game.City;

namespace Chirpy.Data.Topics
{
    public static class TransportTopics
    {
        public static void Register(CatalogBuilder b, GameData g)
        {
            // Passenger counts per transport type are Statistics panel series;
            // curated here for the common ones, all of them stay reachable
            // through search.
            b.Topic("transport", "public transport and cycling",
                    "Passengers on buses, trams, subways, trains, taxis, ships, ferries and planes, and cycling: bikes on roads and bike paths, bike parking.",
                    "Passenger counts are the Statistics panel's (per in-game day for most); get_trend follows them.")
                .Keywords("bus", "buses", "tram", "trams", "subway", "metro", "train", "trains", "taxi", "ferry", "ships", "planes", "passengers", "transit", "bike", "bikes", "bicycle", "cycling", "commute")
                .Metric("busPassengers", "Bus passengers", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.PassengerCountBus),
                    StatisticsSource.Trend(g, StatisticType.PassengerCountBus), "bus passengers")
                .Metric("tramPassengers", "Tram passengers", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.PassengerCountTram),
                    StatisticsSource.Trend(g, StatisticType.PassengerCountTram), "tram passengers")
                .Metric("subwayPassengers", "Subway passengers", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.PassengerCountSubway),
                    StatisticsSource.Trend(g, StatisticType.PassengerCountSubway), "subway passengers")
                .Metric("trainPassengers", "Train passengers", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.PassengerCountTrain),
                    StatisticsSource.Trend(g, StatisticType.PassengerCountTrain), "train passengers")
                .Metric("taxiPassengers", "Taxi passengers", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.PassengerCountTaxi),
                    StatisticsSource.Trend(g, StatisticType.PassengerCountTaxi), "taxi passengers")
                .Metric("shipPassengers", "Ship passengers", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.PassengerCountShip),
                    StatisticsSource.Trend(g, StatisticType.PassengerCountShip), "ship passengers")
                .Metric("ferryPassengers", "Ferry passengers", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.PassengerCountFerry),
                    StatisticsSource.Trend(g, StatisticType.PassengerCountFerry), "ferry passengers")
                .Metric("airplanePassengers", "Airplane passengers", Unit.Count, () => StatisticsSource.Latest(g, StatisticType.PassengerCountAirplane),
                    StatisticsSource.Trend(g, StatisticType.PassengerCountAirplane), "airplane passengers")
                // CountVehicleDataSystem's [DebugWatchValue] counts.
                .Metric("bicyclesOnRoads", "Bicycles riding on car roads", Unit.Count, () => g.VehicleData.BicycleOnCarRoad)
                .Metric("bicyclesOnBikePaths", "Bicycles on bike-only paths", Unit.Count, () => g.VehicleData.BicycleOnBicycleOnlyRoad)
                .Metric("bikeParkingUsed", "Bicycle parking spaces in use", Unit.Count, () => g.VehicleData.OccupiedBicycleParkingSpace)
                .Metric("bikeParkingTotal", "All bicycle parking spaces", Unit.Count, () => g.VehicleData.TotalBicycleParkingSpace);
        }
    }
}
