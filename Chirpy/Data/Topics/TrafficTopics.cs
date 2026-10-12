using Colossal.Entities;
using Game.City;
using Game.Net;
using Game.Prefabs;
using Game.Vehicles;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Chirpy.Data.Topics
{
    // Vanilla's traffic and roads info views, recomputed: average traffic
    // flow over the city's streets (TrafficInfoviewUISystem) and car parking
    // in lots, garages and along streets (RoadsInfoviewUISystem).
    public static class TrafficTopics
    {
        private struct Parking
        {
            public int Spaces;
            public int Parked;
        }

        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("traffic", "traffic and parking",
                    "How freely traffic flows across the day (traffic jams), and car parking spaces used vs total, plus parking fee income.",
                    "Traffic flow is percent of free-flowing speed averaged over all streets: 100 = no congestion, low values mean jams. " +
                    "Parking near 100% used means drivers struggle to park. Notification icons for traffic jams are in the problems topic.")
                .Keywords("traffic", "jam", "jams", "congestion", "congested", "cars", "parking", "park", "roads")
                .Metric("trafficFlow", "Average traffic flow at midnight, 6:00, noon and 18:00", Unit.Percent, () => Flow(g))
                .Metric("carParkingSpaces", "Car parking spaces (lots, garages and streets)", Unit.Count, () => ReadParking(g).Spaces)
                .Metric("parkedCars", "Cars parked in those spaces", Unit.Count, () => ReadParking(g).Parked)
                .Metric("parkingFeeIncome", "Income from parking fees", Unit.MoneyPerMonth, () => g.Budget.GetIncome(IncomeSource.FeeParking));
        }

        private static JObject Flow(GameData g)
        {
            var sum = float4.zero;
            int count;
            using (var roads = g.RoadQuery.ToComponentDataArray<Road>(Allocator.Temp))
            {
                count = roads.Length;
                foreach (var road in roads)
                    sum += NetUtils.GetTrafficFlowSpeed(road) * 100f;
            }
            // An average of nothing would read as 0% (= gridlock).
            if (count == 0) throw new System.InvalidOperationException("The city has no roads yet.");
            // The info view's chart labels the four samples 00:00, 06:00, 12:00, 18:00.
            var average = sum / count;
            return new JObject
            {
                ["00:00"] = GameData.Round(average.x, 0),
                ["06:00"] = GameData.Round(average.y, 0),
                ["12:00"] = GameData.Round(average.z, 0),
                ["18:00"] = GameData.Round(average.w, 0),
                ["dayAverage"] = GameData.Round(math.csum(average) / 4f, 0),
            };
        }

        private static Parking ReadParking(GameData g) => g.PerRead("parking", () =>
        {
            var em = g.EntityManager;
            var result = new Parking();
            using (var facilities = g.ParkingQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (var facility in facilities)
                {
                    var slots = 0;
                    var parked = 0;
                    if (em.TryGetBuffer(facility, true, out DynamicBuffer<Game.Net.SubLane> lanes)) CountLanes(em, lanes, ref slots, ref parked);
                    if (em.TryGetBuffer(facility, true, out DynamicBuffer<Game.Net.SubNet> nets)) CountNets(em, nets, ref slots, ref parked);
                    if (em.TryGetBuffer(facility, true, out DynamicBuffer<Game.Objects.SubObject> objects)) CountObjects(em, objects, ref slots, ref parked);
                    // As vanilla: a facility with a lane of unknown size counts no spaces.
                    if (slots > 0) result.Spaces += slots;
                    result.Parked += parked;
                }
            }
            return result;
        });

        private static void CountObjects(EntityManager em, DynamicBuffer<Game.Objects.SubObject> objects, ref int slots, ref int parked)
        {
            for (var i = 0; i < objects.Length; i++)
            {
                var subObject = objects[i].m_SubObject;
                if (em.TryGetBuffer(subObject, true, out DynamicBuffer<Game.Net.SubLane> lanes)) CountLanes(em, lanes, ref slots, ref parked);
                if (em.TryGetBuffer(subObject, true, out DynamicBuffer<Game.Objects.SubObject> nested)) CountObjects(em, nested, ref slots, ref parked);
            }
        }

        private static void CountNets(EntityManager em, DynamicBuffer<Game.Net.SubNet> nets, ref int slots, ref int parked)
        {
            for (var i = 0; i < nets.Length; i++)
            {
                if (em.TryGetBuffer(nets[i].m_SubNet, true, out DynamicBuffer<Game.Net.SubLane> lanes)) CountLanes(em, lanes, ref slots, ref parked);
            }
        }

        // RoadsInfoviewUISystem.UpdateParkingJob.CheckParkingLanes.
        private static void CountLanes(EntityManager em, DynamicBuffer<Game.Net.SubLane> lanes, ref int slots, ref int parked)
        {
            for (var i = 0; i < lanes.Length; i++)
            {
                var lane = lanes[i].m_SubLane;
                if (em.TryGetComponent(lane, out Game.Net.ParkingLane parkingLane))
                {
                    if ((parkingLane.m_Flags & ParkingLaneFlags.VirtualLane) != 0) continue;
                    var prefab = em.GetComponentData<PrefabRef>(lane).m_Prefab;
                    var laneData = em.GetComponentData<ParkingLaneData>(prefab);
                    if (laneData.m_SlotInterval != 0f)
                        slots += NetUtils.GetParkingSlotCount(em.GetComponentData<Curve>(lane), parkingLane, laneData);
                    else
                        slots = -1000000;
                    foreach (var laneObject in em.GetBuffer<LaneObject>(lane, true))
                    {
                        if (em.HasComponent<ParkedCar>(laneObject.m_LaneObject)) parked++;
                    }
                }
                else if (em.TryGetComponent(lane, out GarageLane garage))
                {
                    slots += garage.m_VehicleCapacity;
                    parked += garage.m_VehicleCount;
                }
            }
        }
    }
}
