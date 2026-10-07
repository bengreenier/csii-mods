using System;
using System.Collections.Generic;
using System.Linq;
using Chirpy.Chat;
using Colossal.Entities;
using Game;
using Game.City;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Simulation;
using Game.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace Chirpy
{
    // Read-only tools the model can call. They read the simulation systems and
    // the city entity directly (never the UI's bindings), always on the main
    // thread from OnUpdate. Every Game.dll member used here is listed in
    // docs/chirpy.md ("Game internals").
    public partial class ChirpyUISystem
    {
        private sealed class Tool
        {
            public string Name;
            public string Description;
            public JObject Parameters;
            public Func<JObject, JToken> Run;
        }

        private readonly List<Tool> _tools = new List<Tool>();
        private JArray _toolSchemas;

        private CitySystem _citySystem;
        private CityConfigurationSystem _cityConfigurationSystem;
        private SimulationSystem _simulationSystem;
        private TimeSystem _timeSystem;
        private CityStatisticsSystem _cityStatisticsSystem;
        private CityServiceBudgetSystem _budgetSystem;
        private TaxSystem _taxSystem;
        private LoanSystem _loanSystem;
        private ResidentialDemandSystem _residentialDemandSystem;
        private CommercialDemandSystem _commercialDemandSystem;
        private IndustrialDemandSystem _industrialDemandSystem;
        private ElectricityStatisticsSystem _electricityStatisticsSystem;
        private WaterStatisticsSystem _waterStatisticsSystem;
        private CitizenHappinessSystem _citizenHappinessSystem;
        private EntityQuery _happinessParameterQuery;

        private void CreateTools()
        {
            _citySystem = World.GetOrCreateSystemManaged<CitySystem>();
            _cityConfigurationSystem = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            _simulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            _timeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
            _cityStatisticsSystem = World.GetOrCreateSystemManaged<CityStatisticsSystem>();
            _budgetSystem = World.GetOrCreateSystemManaged<CityServiceBudgetSystem>();
            _taxSystem = World.GetOrCreateSystemManaged<TaxSystem>();
            _loanSystem = World.GetOrCreateSystemManaged<LoanSystem>();
            _residentialDemandSystem = World.GetOrCreateSystemManaged<ResidentialDemandSystem>();
            _commercialDemandSystem = World.GetOrCreateSystemManaged<CommercialDemandSystem>();
            _industrialDemandSystem = World.GetOrCreateSystemManaged<IndustrialDemandSystem>();
            _electricityStatisticsSystem = World.GetOrCreateSystemManaged<ElectricityStatisticsSystem>();
            _waterStatisticsSystem = World.GetOrCreateSystemManaged<WaterStatisticsSystem>();
            _citizenHappinessSystem = World.GetOrCreateSystemManaged<CitizenHappinessSystem>();
            _happinessParameterQuery = GetEntityQuery(ComponentType.ReadOnly<HappinessFactorParameterData>());

            AddTool("get_city_overview",
                "The city's name, in-game date and time, population, money, average happiness and health (0-100), milestone, XP and the XP the next milestone needs, and simulation speed.",
                null, _ => CityOverview());
            AddTool("get_demand",
                "Zoning demand for residential (low, medium, high density), commercial, industrial and office. Each value is 0-100; higher means more demand for new buildings of that zone. Also lists the top factors raising (+) or lowering (-) each demand.",
                null, _ => Demand());
            AddTool("get_budget",
                "Money per in-game month by income source and expense category (as in the budget panel), the current loan, and tax rates in percent.",
                null, _ => Budget());
            AddTool("get_utilities",
                "Electricity production and consumption, battery charge, fresh water capacity and consumption, and sewage capacity and treatment, as the game's raw values. Fulfilled less than consumption means a shortage.",
                null, _ => Utilities());
            AddTool("get_happiness_factors",
                "What raises (+) or lowers (-) citizens' average happiness, strongest first.",
                null, _ => HappinessFactors());

            var statNames = Enum.GetNames(typeof(StatisticType)).Where(n => n != nameof(StatisticType.Invalid) && n != nameof(StatisticType.Count)).ToArray();
            AddTool("get_statistic",
                "The latest value of one of the game's city statistics (the same series as the Statistics panel). Use it for anything the other tools don't cover, e.g. CrimeRate, Unemployed, TouristCount, HomelessCount, EducationCount.",
                new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject
                    {
                        ["name"] = new JObject { ["type"] = "string", ["enum"] = new JArray(statNames) },
                    },
                    ["required"] = new JArray("name"),
                },
                args => Statistic(args));
            CreateCityTools();

            _toolSchemas = new JArray(_tools.Select(t => new JObject
            {
                ["type"] = "function",
                ["function"] = new JObject
                {
                    ["name"] = t.Name,
                    ["description"] = t.Description,
                    ["parameters"] = t.Parameters ?? new JObject { ["type"] = "object", ["properties"] = new JObject() },
                },
            }));
        }

        private void AddTool(string name, string description, JObject parameters, Func<JObject, JToken> run)
        {
            _tools.Add(new Tool { Name = name, Description = description, Parameters = parameters, Run = run });
        }

        // Always returns JSON for the model, errors included, so it can explain
        // or retry instead of the turn failing.
        private string RunTool(ToolCall call)
        {
            try
            {
                var tool = _tools.FirstOrDefault(t => t.Name == call.Name);
                if (tool == null)
                    return Error($"Unknown tool '{call.Name}'.");
                if (GameManager.instance.gameMode != GameMode.Game || _citySystem.City == Entity.Null)
                    return Error("No city is loaded right now.");

                JObject args;
                try
                {
                    args = string.IsNullOrWhiteSpace(call.Arguments) ? new JObject() : JObject.Parse(call.Arguments);
                }
                catch (JsonException)
                {
                    return Error("The arguments weren't valid JSON.");
                }
                return tool.Run(args).ToString(Formatting.None);
            }
            catch (Exception e)
            {
                Mod.LOG.Error(e, $"Tool {call.Name} failed");
                return Error($"The tool failed: {e.Message}");
            }
        }

        private static string Error(string message) => new JObject { ["error"] = message }.ToString(Formatting.None);

        private JToken CityOverview()
        {
            var city = _citySystem.City;
            var result = new JObject
            {
                ["cityName"] = _cityConfigurationSystem.cityName,
                ["dateTime"] = _timeSystem.GetCurrentDateTime().ToString("yyyy-MM-dd HH:mm"),
            };
            if (EntityManager.TryGetComponent(city, out Population population))
            {
                result["population"] = population.m_Population;
                result["averageHappiness"] = population.m_AverageHappiness;
                result["averageHealth"] = population.m_AverageHealth;
            }
            if (EntityManager.TryGetComponent(city, out PlayerMoney money))
            {
                result["money"] = money.m_Unlimited ? (JToken)"unlimited" : money.money;
            }
            result["balancePerMonth"] = _budgetSystem.GetBalance();
            if (EntityManager.TryGetComponent(city, out MilestoneLevel milestone))
            {
                result["milestone"] = milestone.m_AchievedMilestone;
                var next = NextMilestoneXp(milestone.m_AchievedMilestone);
                result["nextMilestoneXp"] = next.HasValue ? (JToken)next.Value : "all milestones reached";
            }
            if (EntityManager.TryGetComponent(city, out XP xp))
                result["xp"] = xp.m_XP;
            result["households"] = _cityStatisticsSystem.GetStatisticValue(StatisticType.HouseholdCount);
            var speed = _simulationSystem.selectedSpeed;
            result["simulation"] = speed <= 0f ? "paused" : $"speed {speed:0.#}x";
            return result;
        }

        private JToken Demand()
        {
            var residential = _residentialDemandSystem.buildingDemand;
            return new JObject
            {
                ["residentialLow"] = Zone(residential.x, _residentialDemandSystem.GetLowDensityDemandFactors(out var d1), d1),
                ["residentialMedium"] = Zone(residential.y, _residentialDemandSystem.GetMediumDensityDemandFactors(out var d2), d2),
                ["residentialHigh"] = Zone(residential.z, _residentialDemandSystem.GetHighDensityDemandFactors(out var d3), d3),
                ["commercial"] = Zone(_commercialDemandSystem.buildingDemand, _commercialDemandSystem.GetDemandFactors(out var d4), d4),
                // As the vanilla demand bars: industry counts storage demand too.
                ["industrial"] = Zone(Math.Max(_industrialDemandSystem.industrialBuildingDemand, _industrialDemandSystem.storageBuildingDemand),
                    _industrialDemandSystem.GetIndustrialDemandFactors(out var d5), d5),
                ["office"] = Zone(_industrialDemandSystem.officeBuildingDemand, _industrialDemandSystem.GetOfficeDemandFactors(out var d6), d6),
            };
        }

        // The factor arrays are written by jobs: wait for them, as vanilla's
        // CityInfoUISystem does, before reading.
        private static JObject Zone(int demand, NativeArray<int> factors, JobHandle deps)
        {
            deps.Complete();
            var list = new List<KeyValuePair<string, int>>();
            for (var i = 0; i < factors.Length && i < (int)DemandFactor.Count; i++)
            {
                if (factors[i] != 0)
                    list.Add(new KeyValuePair<string, int>(((DemandFactor)i).ToString(), factors[i]));
            }
            return new JObject
            {
                ["demand"] = demand,
                ["factors"] = TopFactors(list, 5),
            };
        }

        private static JObject TopFactors(List<KeyValuePair<string, int>> factors, int count)
        {
            var result = new JObject();
            foreach (var f in factors.OrderByDescending(f => Math.Abs(f.Value)).Take(count))
                result[f.Key] = f.Value;
            return result;
        }

        private JToken Budget()
        {
            var income = new JObject();
            for (var i = 0; i < (int)IncomeSource.Count; i++)
            {
                var value = _budgetSystem.GetIncome((IncomeSource)i);
                if (value != 0) income[((IncomeSource)i).ToString()] = value;
            }
            var expenses = new JObject();
            for (var i = 0; i < (int)ExpenseSource.Count; i++)
            {
                var value = _budgetSystem.GetExpense((ExpenseSource)i);
                if (value != 0) expenses[((ExpenseSource)i).ToString()] = value;
            }

            var loan = _loanSystem.CurrentLoan;
            return new JObject
            {
                ["totalIncome"] = _budgetSystem.GetTotalIncome(),
                // GetTotalExpenses() is negative; report it as a positive cost like the items.
                ["totalExpenses"] = -_budgetSystem.GetTotalExpenses(),
                ["balance"] = _budgetSystem.GetBalance(),
                ["income"] = income,
                ["expenses"] = expenses,
                ["loan"] = new JObject
                {
                    ["amount"] = loan.m_Amount,
                    ["dailyInterestRatePercent"] = Math.Round(loan.m_DailyInterestRate * 100f, 3),
                    ["dailyPayment"] = loan.m_DailyPayment,
                    ["creditLimit"] = _loanSystem.Creditworthiness,
                },
                ["taxRatesPercent"] = new JObject
                {
                    ["residential"] = _taxSystem.GetTaxRate(TaxAreaType.Residential),
                    ["commercial"] = _taxSystem.GetTaxRate(TaxAreaType.Commercial),
                    ["industrial"] = _taxSystem.GetTaxRate(TaxAreaType.Industrial),
                    ["office"] = _taxSystem.GetTaxRate(TaxAreaType.Office),
                },
            };
        }

        private JToken Utilities()
        {
            var e = _electricityStatisticsSystem;
            var w = _waterStatisticsSystem;
            return new JObject
            {
                ["electricity"] = new JObject
                {
                    ["production"] = e.production,
                    ["consumption"] = e.consumption,
                    ["fulfilledConsumption"] = e.fulfilledConsumption,
                    ["batteryCharge"] = e.batteryCharge,
                    ["batteryCapacity"] = e.batteryCapacity,
                },
                ["water"] = new JObject
                {
                    ["capacity"] = w.freshCapacity,
                    ["consumption"] = w.freshConsumption,
                    ["fulfilledConsumption"] = w.fulfilledFreshConsumption,
                },
                ["sewage"] = new JObject
                {
                    ["capacity"] = w.sewageCapacity,
                    ["production"] = w.sewageConsumption,
                    ["fulfilledProduction"] = w.fulfilledSewageConsumption,
                },
            };
        }

        private JToken HappinessFactors()
        {
            if (_happinessParameterQuery.IsEmptyIgnoreFilter)
                return new JObject { ["error"] = "Happiness data isn't available yet." };

            var parameters = EntityManager.GetBuffer<HappinessFactorParameterData>(_happinessParameterQuery.GetSingletonEntity(), true);
            var locked = CheckedStateRef.GetComponentLookup<Locked>(true);
            var list = new List<KeyValuePair<string, int>>();
            for (var i = 0; i < (int)CitizenHappinessSystem.HappinessFactor.Count; i++)
            {
                var factor = (CitizenHappinessSystem.HappinessFactor)i;
                var value = (int)Math.Round(_citizenHappinessSystem.GetHappinessFactor(factor, parameters, ref locked).x);
                if (value != 0) list.Add(new KeyValuePair<string, int>(factor.ToString(), value));
            }
            return TopFactors(list, list.Count);
        }

        private JToken Statistic(JObject args)
        {
            var name = args.Value<string>("name");
            if (string.IsNullOrEmpty(name) || !Enum.TryParse(name, true, out StatisticType type) || type == StatisticType.Invalid || type == StatisticType.Count)
                return new JObject { ["error"] = $"Unknown statistic '{name}'." };
            return new JObject
            {
                ["name"] = type.ToString(),
                ["value"] = _cityStatisticsSystem.GetStatisticValueLong(type),
            };
        }
    }
}
