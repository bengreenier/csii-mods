# Chirpy

An in-game chat assistant. A local language model answers questions about the
loaded city by calling read-only "tools" that Chirpy implements in C#.

## How it fits together

```
UI module (Chirpy/UI)            C# (Chirpy/)                         Child process
chat-window.tsx  -- triggers -->  ChirpyUISystem (main thread)
                 <-- "chat" ---    |- .Chat.cs   conversation + tool loop
                                   |- .Tools.cs  get_data / get_trend / search
                                  Data/          catalog: topics of metrics read from game systems
                                  Assistant      download / start / stop
                                   |- Runtime/Downloader   HTTPS, resumable, SHA-256
                                   |- Runtime/LlamaServer  -- spawns -->  llama-server.exe
                                   '- Chat/ChatClient      -- HTTP SSE --> 127.0.0.1:<port>/v1
```

- **Why a separate process:** llama.cpp runs as the official `llama-server.exe`,
  not in the game's process. The C# binding (LLamaSharp) pulls in
  System.Text.Json 10, System.Memory and more, which can clash with the
  versions Unity's Mono ships. A native crash would also take down the game.
  The server speaks the OpenAI chat API, so the "External server" backend
  (Ollama, LM Studio, ...) uses the same client.
- **Threads:** HTTP, downloads and the server's startup run on background
  tasks. Everything that touches ECS or bindings runs in
  `ChirpyUISystem.OnUpdate`, which polls the tasks. Tools run there too, between
  model calls.
- **Lifetime:** `JobObject` puts llama-server in a Windows job object with
  `KILL_ON_JOB_CLOSE`, so the server dies with the game even after a crash.
  `Mod.OnDispose` stops it on a normal exit. It runs at below-normal priority.
- **Idle sleep:** a loaded model holds gigabytes of RAM or VRAM, so a timer
  in `Assistant` (every 30 s, on a thread-pool thread) stops the local server
  after `Setting.IdleMinutes` without use (default 10; 0 = never). Opening the
  chat and every request mark use. A request in flight (`RequestStarted`/
  `RequestEnded`) is never interrupted. The next message starts the server
  again. Settings > Utilities > "Stop the model now" does the same on demand.
- **Security:** the server listens only on 127.0.0.1, on a free port, with a
  random `--api-key` per start.

## Files on disk

Everything goes under `%USERPROFILE%/AppData/LocalLow/Colossal Order/Cities Skylines II/ModsData/Chirpy/`
(`EnvPath.kUserDataPath`). It's never put in `Mods/Chirpy`, because a dev
deploy or a Paradox Mods update replaces that folder.

| Path | What |
|---|---|
| `runtime/<build>-<cpu\|vulkan\|cuda>/` | Extracted llama.cpp release |
| `models/*.gguf` | Downloaded models |
| `*.part` | Partial downloads; the next download resumes them |
| `logs/llama-server.log` | The server's own log, overwritten on each start |
| `tools.json` | The system prompt and tool schemas last sent to the model, for the tool-choice evaluation |

A file only gets its final name after its SHA-256 matches, so a file that
exists is always complete. The settings' "Delete downloads" button removes
`runtime/` and `models/`.

## Updating the pinned downloads

`Runtime/Catalog.cs` pins every URL by SHA-256 and size.

- **llama.cpp:** pick a release tag `bNNNNN`. Read the `digest` and `size` of
  the `win-cpu-x64`, `win-vulkan-x64`, `win-cuda-12.4-x64` and
  `cudart-...-cuda-12.4-x64` assets from
  `https://api.github.com/repos/ggml-org/llama.cpp/releases/tags/<tag>`.
  Then check that the flags in `LlamaServer.StartAsync` still exist
  (`llama-server.exe --help`). A new build goes into a new
  `runtime/<build>-...` folder, so players download it once and the old folder
  stays until "Delete downloads".
- **Models:** the Hugging Face API
  (`/api/models/<repo>/tree/main`) gives each file's `size` and `lfs.oid`
  (its SHA-256). Use only single-file GGUFs. Before adding a model, check
  that it really calls tools through llama-server: LFM2.5-1.2B, for example,
  answered in prose even with `tool_choice: required`.

## Data catalog: what the model can look up

The model gets five generic tools, whatever data exists (`Chirpy/Data`):

| Tool | Arguments | Returns |
|---|---|---|
| `get_data` | `topic`: an enum of topic ids. Its description lists each topic as `id: description` | Every metric in the topic: `{"topic","notes","values":{id:value},"units":{id:unit}}` |
| `get_trend` | `metric` id, `days` (default 7) | Current value, change, min/max and up to 12 points, for metrics with history |
| `search` | `text` | Up to 10 matching metrics with ids, current values and whether they have history. If the words match a topic at least as well as any metric (`MetricSearch.BestTopic`), the whole topic instead |
| `describe` | `target`: `selected` or a name | One thing: a building, road (street), transit line, district or citizen. See below |
| `list` | `kind` (enum, e.g. `schools`, `hospitals`, `lines`) | Every building or line of that kind, those with problems or low efficiency first |

- **Schema wording matters for small models.** The topic list is on
  `get_data`'s `topic` parameter, and `search` is described as a last resort.
  With the list in the tool's own description, Qwen3 1.7B chose `search` far
  more often (68% vs 85% on the evaluation).
- **Topics hold metrics.** A metric is an id, a description, a `Unit`, a
  `Func<JToken>` that reads it, and optionally a `TrendSource` (history).
- **Core is game-free:** `Data/Core` has the types, `TopicReader`,
  `MetricSearch` and `TrendSummary`. It's tested by `Chirpy.Tests` (`dotnet test
  Chirpy.Tests`, also in CI).
- **Game-facing code:**
  - `Data/GameData.cs` holds every system, query and helper the readers use;
  - each file in `Data/Topics` registers one area's topics.
- **Robust reads:** `TopicReader` runs each metric in a try/catch, so a
  failure is `{"error": ...}` in place of that value, and the rest of the
  topic still arrives. Output is capped at about 3,000 characters per call:
  - metrics beyond the cap are listed under `omitted`, and stay reachable
    through `search`;
  - lists are cut to 20 items, plus a count of the rest.
- **When it's built:** the catalog is rebuilt when the UI system is created
  and after each city load (`OnGameLoadingComplete`). Bulk sources then see
  the loaded content, DLC and mods included.
- **`tools.json`:** each build writes `ModsData/Chirpy/tools.json`, holding the
  exact system prompt and tool schemas, for the evaluation below.
- **Chat labels:** the chat's grey "Checked ..." line comes from C#: the
  topic's `Title`, the metric's `Title` for trends, or the search text.
- **History:** every series in the game's Statistics panel is a metric in the
  `statistics` topic (`Data/Sources/StatisticsSource.cs`), with ids like
  `stat.crimeRate`. It's registered from the statistics prefabs after each
  load, so DLC and mod statistics appear by themselves.
  - That topic is **unlisted** (`listed: false`). It's too big to read whole:
    about 150 series, cut at the cap in arbitrary order. So it's not in
    `get_data`'s list, and `search` never returns it whole. Its metrics are
    still found by `search` and followed by `get_trend`.
  - Curated metrics can carry the same history:
    `StatisticsSource.Trend(g, StatisticType.X)` (e.g. the city topic's
    `population` and `money`, the crime topic, births and mail).
  - Each `get_data` result gives those metrics'
    `changeOverLast7Days` (change and percent) and lists them under
    `trendAvailableFor`. Small models answer "is it growing?" from the change
    rather than calling `get_trend`, so it has to be in the first result.

### One thing: describe and list (`Data/Things`)

- **`Describer`** branches on what the entity is. A building's extension
  becomes its main building, a walking or driving person (`Resident`)
  becomes their citizen, a vehicle on a line (`CurrentRoute`) becomes the
  line, and a road segment becomes its street (`Aggregated`).
  - **Buildings** start with an `issues` list: status (abandoned...),
    efficiency below 90% or lowered by something (with the causes),
    notification icons, understaffing, anything 95% full, businesses losing
    money. Small models overlooked these when they were spread through the
    result (one called a building at 0% efficiency "not malfunctioning").
  - **Capacities come with `percentFull`** (schools, hospitals, jails,
    cemeteries, homes...). One model called a school at 654 of 1,200 "full".
  - **Businesses** report the company panel's figures from
    `CompanyStatisticData` (income, profit, bank balance, wages, taxes).
    Not `Profitability.m_Profitability`: that's the change in worth since
    the last update, and read "bankrupt" for a company the panel showed
    making 1.2M profit.
  - **Streets** follow `RoadSection.OnProcess`: traffic flow and volume
    averaged over the street's segments for 4 times of day, length,
    condition from wear, upkeep. Checked equal to the panel.
- **`Finder`** finds a name among lines, districts and placed (non-zoned)
  buildings, with suggestions when ambiguous. `Finder.Names` (cached 30 s,
  cleared on load) feeds the router.
- **`Lister`** registers the kinds and lists them, problems first, capped.
- **Names** are rendered as the UI does (`NameRenderer`: custom names,
  localized ids, `{KEY}` formats), so they match what the player sees.

### Routing: lookups made before the model runs (`Data/Core/Router.cs`)

Small models pick the wrong tool or topic often enough to matter, so the
mod looks up what a question clearly needs first and hands the results to the
model as if it had asked (synthetic assistant `tool_calls` plus tool
messages). Up to 2 lookups:
- **A known name** in the question (whole words, longest wins) →
  `describe(name)`. Otherwise **selection words** ("this", "here", "it's",
  "selected"..., but not "this week" or "this city") → `describe(selected)`.
  A question about one thing gets **only** that lookup: city-wide topics beside
  it were answered as if about the thing. A lone "here" is weaker ("are
  people happy here?" may mean the city), so it keeps the city-wide lookups,
  and "in general"/"overall" cancel it. With nothing selected, a question
  clearly about the selection gets "Nothing is selected" without the model.
- **A kind noun** ("schools", "water pump", "routes") → `list(kind)`.
- **A topic** by word stems over its id, title and `Keywords` (weight 2) and
  description (weight 1), ties to more matched words; score ≥ 2. `Keywords`
  are routing-only and never sent to the model.
- Nothing routed → the first model call has `tool_choice: "required"` (local
  backend only), so it can't answer from nothing.

The prompt (`Data/Core/Prompt.cs`) is shared by the mod and the evaluation.

### Adding data

1. **A value in an existing topic:** add a `.Metric(...)` line in its
   `Data/Topics/*.cs`.
   - Read systems through `g` **inside** the lambda. Registration runs before
     a city exists, and must not dereference anything.
   - If the value comes from a job (`out JobHandle`), complete the handle
     before reading, as `GameData.Zone` does.
2. **A new topic:** call `b.Topic(id, title, description, notes)` in a topics
   file, plus `Register` in `Data/CatalogDefinition.cs` if it's a new file (shared by the mod and `Chirpy.Eval`).
   - The description is what the model picks topics by: one line, in player
     words, saying which questions it answers.
   - Keep topics to roughly 5-15 values. Split rather than grow past the cap.
3. **Many values at once:** enumerate the game's prefabs in a reader (as
   `services` and `problems` do), or register one metric per prefab when the
   catalog is built (as `StatisticsSource` does).
   - Put the enumeration in its own method, called only with a real
     `GameData`. Then declaring topics touches no game types, which the
     schema-only build relies on.
4. **A value the Statistics panel also graphs:** read it with
   `StatisticsSource.Latest(g, type)`, and pass `StatisticsSource.Trend(g,
   type)` so `get_trend` can follow it.
5. **Units:** pick the closest `Unit`. Use `Raw` when the game's unit isn't
   known. Put anything else the model must know (per month, sign
   conventions) in the topic's `notes`.
6. **Docs:** add each new game member to the table below.
7. **Check:** re-run the evaluation below.

### Evaluating tool choice

`Chirpy.Eval` (a net48 console app compiling `Chirpy/Data/**` and the chat
client) builds the real catalog without a game, runs the router, then asks a
model through llama-server exactly as the mod does. A question counts as a hit
if a routed lookup or the model's first call reaches the expected data (a
`search` counts when `BestTopic` gives the expected topic).

```bash
dotnet build Chirpy.Eval/Chirpy.Eval.csproj
dotnet run --no-build --project Chirpy.Eval -- --questions Chirpy/tools/eval-questions.json \
  --server <llama-server.exe> --model <model.gguf> [--only <text>] [--tools-out tools.json]
```

- Questions can set `"selection": true`, `"names": [...]` (things the city
  has, for name routing) and a `followUp`. `CHIRPY_EVAL_DEBUG=1` prints how
  searches resolved.
- **Sets:** `eval-questions.json` (60), `eval-holdout.json` (30),
  `eval-holdout-2.json` (25).
- **Result on 2026-10-11:** 115/115 on both Qwen3 4B and 1.7B, about 102 of
  them routed before the model ran. Caveat: both holdouts were written fresh
  but then used to drive fixes (holdout-2 only for evaluator correctness and
  search weights), so they're no longer truly unseen. The evaluation checks
  that the right data is reached, not the wording of the answer.
- `Chirpy.Tests/RouterTests.cs` pins the routing rules without a model.

## Game internals

Read by the topic readers in `Chirpy/Data`, always on the main thread. None
of these are documented modding APIs; check them after a game update.

| Member | Topic | Notes |
|---|---|---|
| `CitySystem.City` | all | City entity; `Entity.Null` before a city loads (tools refuse then) |
| `Game.City.Population` (`m_Population`, `m_AverageHappiness`, `m_AverageHealth`) on the city | city, happiness | Same source as vanilla's happiness bar |
| `Game.City.PlayerMoney` (`money`, `m_Unlimited`) | city | |
| `Game.City.MilestoneLevel.m_AchievedMilestone`, `Game.City.XP.m_XP` | city | |
| `MilestoneData.{m_Index, m_XpRequried}` (sic) on milestone prefabs | city | Next milestone = `m_AchievedMilestone + 1` |
| `CityConfigurationSystem.cityName` | city | |
| `TimeSystem.GetCurrentDateTime()` | city | |
| `SimulationSystem.selectedSpeed` | city | 0 = paused |
| `CityStatisticsSystem.GetStatisticValue(StatisticType.HouseholdCount)` | city | Latest sample; it completes its own writers |
| `CityServiceBudgetSystem.GetIncome/GetExpense/GetTotalIncome/GetTotalExpenses/GetBalance` | budget, taxes, city | Indexed by `IncomeSource`/`ExpenseSource`. Expense items are positive; `GetTotalExpenses()` is negative |
| `TaxSystem.GetTaxRate(TaxAreaType)` | taxes | Global rate plus the area's offset, in percent |
| `LoanSystem.CurrentLoan` (`Game.Tools`), `.Creditworthiness` | loan | |
| `ResidentialDemandSystem.buildingDemand` (int3), `CommercialDemandSystem.buildingDemand`, `IndustrialDemandSystem.{industrial,storage,office}BuildingDemand` | demand | **Raw** 0-100 targets. Vanilla's bars (`CityInfoUISystem`) ease toward them over time, so they can briefly differ |
| `*DemandSystem.Get*DemandFactors(out JobHandle)` | demand | Indexed by `DemandFactor`. **Complete the handle before reading**, as `CityInfoUISystem.WriteDemandFactors` does |
| `CountHouseholdDataSystem` (ages, education, `StudentCount`, `WorkableCitizenCount`, `CityWorkerCount`, `UnemploymentRate`, `HomelessCitizenCount`, `HomelessnessRate`, `MovingInCitizenCount`, `MovingAwayHouseholdCount`, `CommuterHouseholdCount`, `TouristCitizenCount`) | population, employment | Last completed count; plain fields, no job to wait for |
| `CountWorkplacesSystem.m_LastFreeWorkplaces/m_LastTotalWorkplaces` (`Game.Companies.Workplaces`) | employment | By education level |
| `CountResidentialPropertySystem.{FreeProperties, TotalProperties}` (int3: low, medium, high density), `{Free,Total}ShelterCapacity`, `MinFreeAskingRent` | housing | |
| `CitizenHappinessSystem.GetHappinessFactor(factor, HappinessFactorParameterData buffer, ref ComponentLookup<Locked>)` | happiness | `.x` is the value vanilla shows. Needs the `HappinessFactorParameterData` singleton |
| `ElectricityStatisticsSystem.{production, consumption, fulfilledConsumption, batteryCharge, batteryCapacity}` | electricity | Raw game units |
| `WaterStatisticsSystem.{fresh,sewage}{Capacity, Consumption}`, `fulfilled*` | water | Raw game units |
| Query `PrefabData + UIObjectData + ServiceData` | services | Vanilla `ServiceBudgetUISystem`'s query: the budget panel's services |
| `CityServiceBudgetSystem.GetServiceBudget/GetServiceEfficiency/GetEstimatedServiceBudget(out upkeep)/GetServiceBuildings/GetNumberOfServiceBuildings/GetWorkersAndWorkplaces` | services | Upkeep is a positive cost. Buildings and workers are summed over the service's building prefabs |
| Query `Icon + PrefabRef`, without `Deleted`/`Temp`, `m_ClusterLayer == Default` | problems | Notification icons. `Marker` (e.g. stops) and `Transaction` (money pop-ups) layers are skipped. Grouped by notification prefab |
| Locale keys `Notifications.TITLE[...]`, `Policy.TITLE[...]`, `Services.NAME[...]` via `localizationManager.activeDictionary` | problems, policies, services | The player's language; falls back to the prefab name |
| `DynamicBuffer<Game.Policies.Policy>` on the city, `PolicyFlags.Active` | policies | City-wide policies only (not district ones) |
| `Game.City.Tourism` on the city (`m_CurrentTourists`, `m_AverageTourists`, `m_Attractiveness`, `m_Lodging` = used, total) | tourism | |
| `ClimateSystem.{temperature, precipitation, cloudiness, isRaining, isSnowing, classification, currentSeasonName}` | weather | |
| Query `StatisticsData + PrefabData`; `PrefabSystem.TryGetPrefab<StatisticsPrefab>` (`m_StatisticsType`, `m_CollectionType`, `m_UnitType`); `ParametricStatistic.GetParameters()/GetParameterName(int)` | statistics | One metric per series and parameter, as `StatisticsUISystem.CacheParameterChildren` lists them. `Trade` is left out: vanilla converts it with resource market prices |
| `CityStatisticsSystem.CompleteWriters()`, `GetStatisticDataArrayLong(type, parameter)` | statistics, trends | Samples' `m_TotalValue`, oldest first, 32 per in-game day (`kUpdatesPerDay`). Vanilla's panel plots the same. `Wellbeing` and `Health` are sums: divided by the `Population` series, as `StatisticsUISystem.GetStatisticData` does |
| Locale key `StatisticsPanel.STAT_TITLE[<prefab name + parameter name>]` | statistics | Metric titles; falls back to the split prefab name |
| `StatisticType.{Population, Money, HouseholdCount, TouristCount, HomelessCount, Unemployed, CrimeRate, CrimeCount, EscapedArrestCount, PassengerCount*}` | city, population, employment, tourism, crime, transport | Curated metrics with history |
| `CountCompanyDataSystem.GetProduction(out JobHandle)`, `IndustrialDemandSystem/CommercialDemandSystem.GetConsumption(out JobHandle)` | resources | Indexed by `EconomyUtils.GetResourceIndex`. **Complete all three handles first**. Imports and exports use `OutsideConnectionsInfoviewUISystem.UpdateCache`'s arithmetic |
| Query `ResourceData + TaxableResourceData + PrefabData`; `ResourcePrefab.m_Resource`; locale key `Resources.TITLE[<prefab name>]` | resources | The outside-connections view's resource list |
| `CountVehicleDataSystem.{BicycleOnCarRoad, BicycleOnBicycleOnlyRoad, OccupiedBicycleParkingSpace, TotalBicycleParkingSpace}` | transport | `[DebugWatchValue]` counts |

**Recomputed info views (`Data/GameData.Infoviews.cs` and the topics
below).** These redo a vanilla info view's calculation from game data, the
way the view does when it's open. Each topic's code names its source system.
- Queries match the view's own, created with `EntityManager.CreateEntityQuery`.
- Reads go through `EntityManager`, which waits for jobs writing the
  components (the views `Complete()` their jobs).
- **Efficiency:** buildings at 0 efficiency (no power, no staff...) are
  skipped, as in the views. `GameData.Efficiency` copies
  `BuildingUtils.GetEfficiency(DynamicBuffer<Efficiency>)`, whose overload set
  needs `Span<>`, which isn't referenced.
- **Upgrades:** `GameData.PrefabDataWithUpgrades<T>` copies
  `UpgradeUtils.CombineStats`, skipping `BuildingOption.Inactive`.
- **One pass per read:** `GameData.PerRead` caches one calculation per frame,
  so several metrics share it.
- **Cost:** the healthcare and pollution topics walk every resident
  household on the main thread when asked. That's fine for a tool call
  (the views do the same in a job). It wouldn't be fine every frame.
- **Names:** `GameData.Name` renders `NameSystem.GetName` the way the UI
  renders names (`Data/NameRenderer.cs`).
  `NameSystem.GetRenderedLabelName` returns raw locale ids
  (`Assets.NAME[Commercial_GasStation]`) and tool prefab names for lines
  ("Bus Line Tool"), so it isn't used.
- **Verified in the game on 2026-10-11** in a 59k-population save
  (Buckfast), paused, each vanilla view refreshed by running the simulation
  for a few seconds with it open:
  - **exact matches:** healthcare (7 values), schools (8), garbage (after
    adding `ServiceDispatch` to the facility queries, as vanilla's are), jail,
    prison and criminal counts, traffic flow, parking spaces;
  - **timing only:** average crime probability and parked cars move with
    every simulation tick;
  - **pollution:** vanilla rounds the average penalty down to an integer
    (noise 1 of 20), while Chirpy keeps the fraction (7 of 100);
  - **parking income:** Chirpy reports the budget's parking income, and the
    roads view shows the parking-income statistic.

  Lines show the game's names ("Bus line 3"), and chirps show real text with
  citizen and business names filled in.
  - **Why the refresh matters:** with the simulation paused, a view keeps its
    values from the moment the city loaded. Its `UIUpdateState` only
    advances with simulation frames.

| Member | Topic | Notes |
|---|---|---|
| Households `Household + HouseholdCitizen + PropertyRenter`, without commuters, tourists, `MovingAway`; `HouseholdFlags.MovedIn`; `HealthProblemFlags.{Sick, Injured}`; resident = no `CitizenFlags.{MovingAwayReachOC, Tourist, Commuter}` | healthcare | `HealthcareInfoviewUISystem.CalculateAverageHealthJob` |
| `Game.Buildings.Hospital` + `Patient` buffer; `HospitalData.m_PatientCapacity` | healthcare | Patients vs capacity of working hospitals |
| `Game.Buildings.DeathcareFacility.m_LongTermStoredCount`; `DeathcareFacilityData.{m_ProcessingRate, m_StorageCapacity, m_LongTermStorage}` | healthcare | Processing scaled by efficiency; cemetery = long-term storage. Compared with `StatisticType.DeathRate` |
| `Game.Buildings.School` + `Student` buffer; `SchoolData.{m_EducationLevel, m_StudentCapacity}` | schools | Levels 1-4 = elementary to university. The view's "eligible" model is left out |
| `GarbageAccumulationSystem.garbageAccumulation` | garbage | Production, as the view's `productionRate` |
| `Game.Buildings.GarbageFacility`; `GarbageFacilityData.{m_ProcessingSpeed, m_GarbageCapacity, m_LongTermStorage}`; `Resources` (`Resource.Garbage`); sub-area `Storage.m_Amount` + `AreaUtils.CalculateStorageCapacity(Geometry, StorageAreaData)` | garbage | Landfill areas add capacity and stored garbage |
| `Game.Buildings.PoliceStation` / `Prison` (without `Owner`) + `Occupant` buffer; `PoliceStationData.m_JailCapacity`, `PrisonData.m_PrisonerCapacity`; `CrimeProducer.m_Crime`; `Criminal.m_Flags` (`Prisoner`/`Sentenced`, `Arrested`) | crime | `PoliceInfoviewUISystem` |
| `AirPollutionSystem/GroundPollutionSystem/NoisePollutionSystem.GetMap(true, out deps)` (deps completed); `CitizenHappinessSystem.Get{Air,Ground}PollutionBonuses/GetNoiseBonuses`; `CitizenHappinessParameterData.m_Max{AirAndGround,Noise}PollutionBonus`; `WaterConsumer.{m_FulfilledFresh, m_Pollution}` | pollution | Average happiness penalty at homes, scaled to 0-100 of the maximum. Water: polluted share of delivered water |
| `Game.Triggers.Chirp.{m_Sender, m_CreationFrame, m_Likes}`; `RandomLocalizationIndex` + prefab `RandomLocalization.m_LocalizationID` via `LocalizationUtils.AppendIndex`; `ChirpEntity` links; `NameSystem.GetRenderedLabelName` | chirper | Text placeholders `{LINK_n}` are filled with the linked names (the format is assumed from the UI bundle's `LINK_1` arguments) |
| Roads `Aggregated + Edge + Road` (without `Native`); `NetUtils.GetTrafficFlowSpeed(Road)` | traffic | float4 = 00:00, 06:00, 12:00, 18:00, as the view's chart. No roads: an error, not 0% (which reads as gridlock) |
| `ServiceDispatch` in the hospital, deathcare and garbage queries | healthcare, garbage | As vanilla's. Leaving it out counted an extra garbage facility (+250,000 processing in Buckfast) |
| `NameSystem.GetName(entity, omitBrand)` + `NameSystem.Name.Write` | lines, chirper | Rendered like the UI's names code: custom / localized / formatted with `{KEY}` arguments |
| `CarParkingFacility` / `CarParking` with `SubLane`/`SubNet`/`SubObject`; `ParkingLane` (skip `VirtualLane`), `ParkingLaneData.m_SlotInterval`, `NetUtils.GetParkingSlotCount`, `LaneObject` + `ParkedCar`, `GarageLane.{m_VehicleCapacity, m_VehicleCount}` | traffic | `RoadsInfoviewUISystem.UpdateParkingJob` |
| Lines `Route + TransportLine + RouteWaypoint + PrefabRef`; `TransportUIUtils.GetSortedLines` (`UITransportLineData`) | lines | A static helper that reads the route entities; not a binding |
| `CityServiceBudgetSystem.GetIncome(IncomeSource.FeeParking)` | traffic | Parking fee income |

**`[DebugWatchValue]` review (2026-10-06).** The game marks 46 members over
27 systems.
- **Used:**
  - `CountHouseholdDataSystem`, `CountResidentialPropertySystem` and the
    demand systems, through the population, employment, housing and demand
    topics;
  - `CountVehicleDataSystem`'s bicycle counts.
- **Left out:**
  - most of the rest are private debug fields;
  - `AgingSystem`'s per-tick counters are internal;
  - `CountStudyPositionsSystem.GetStudyPositionsByEducation` is a heuristic
    (`capacity / 2 - students` per school level), not free seats, so it would
    mislead.
- **Trade:** amounts aren't exposed beyond the import/export arithmetic
  above. `TradeSystem` has no aggregate getters, and the `Trade` statistic
  needs market prices.

**Next, not built yet:**
- economy detail: service fees, per-resource taxes, household wealth,
  workers vs jobs by education (tier 2);
- actions that change the city.

Input handling reuses Better Asset Menu's fixes; see `game-internals.md`:
- "Escape, Back and the pause menu": `isolateInput` and `modal-input.ts`.
- "Keyboard focus and hasInputFieldFocus": the toggle key is read directly
  while the chat's field has focus, unless the key types a character.

## Testing in game

Not covered by anything automated. Do these after changes:

1. **Window and keys:** in a city, Ctrl+H opens the chat with the text field
   focused. Ctrl+H closes it while you're typing. Escape closes it, and a
   second Escape opens the pause menu (it isn't stuck disabled). Typing
   `h`, `w`, `a` or `s` in the field doesn't move the camera or close the chat.
2. **First run:** the setup card lists the runtime and model with their
   sizes. Download shows progress. Cancel, then Start, then Download again
   resumes (check `Chirpy.Mod.log` and the `.part` size). Then "Loading..."
   leads to the welcome suggestions.
3. **Tools:** ask each suggestion. Compare the answers with the game's panels:
   - population and money with the top bar;
   - demand with the zoning demand panel;
   - the budget with the budget panel (are the values really per month?);
   - electricity and water with their info views (units).

   Lookups appear as grey "Checked ..." lines.
4. **Lifetime:** quitting to the main menu and loading another city resets
   the chat. Exiting the game leaves no `llama-server.exe` in Task Manager.
5. **Settings:** switching the model or the accelerator restarts the server
   on the next message. "Delete downloads" removes the files.
6. **Sleep:** set "Sleep after" to 5, leave the chat closed for 5 minutes or
   more: `Chirpy.Mod.log` says "Stopping the model after 5 minutes without
   use" and `llama-server.exe` is gone. The next message starts it again.
   Utilities > "Stop the model now" is greyed out while nothing runs.
7. **Data:** "What problems does my city have?" should name problems you
   can see as icons (compare with the notification icons on the map), and
   "How are my services?" should match the budget panel's service tab. The
   grey lines show topic titles ("Checked the budget"). `Chirpy.Mod.log` has
   one "Data catalog: N topics, M metrics" line per city load and no "Metric
   ... failed" warnings.
8. **Trends:**
   - "Is my population growing?" and "Has crime gone up lately?": compare the
     change Chirpy reports with the Statistics panel's graph over the same
     days.
   - "How many bus passengers do I have?" should find a `stat.` metric
     through search. Its number should match the panel's latest point.
   - After the first load, the M in "Data catalog" should be well over 100
     (the statistics series).
9. **Goods and transport:**
   - "What goods does my city import the most?" should match the
     outside-connections info view's top imports, which use the same
     arithmetic.
   - "Do people use public transport?" should match the passenger graphs in
     the Statistics panel.
10. **Recomputed info views:** open each info view while asking about the
    same thing, and compare:
    - healthcare: sick, patients, capacity, cemetery;
    - education: students and capacity per level;
    - garbage: production, processing, landfill;
    - police: jail, prison, criminals;
    - pollution: the bars should rank the same way, and 0-100 is Chirpy's
      scale;
    - traffic flow and parking: they should match the view's numbers.

    Also check:
    - the transportation overview's lines against "How are my lines doing?";
    - "What are people saying on Chirper?" against the Chirper panel: real
      sentences, with names filled in where the panel shows links;
    - a large city doesn't stall noticeably when Chirpy reads healthcare or
      pollution, which walk every household.

Logs: `Chirpy.Mod.log` (setup, server command line, failures),
`ModsData/Chirpy/logs/llama-server.log` (model loading, out-of-memory),
`UI.log` (UI errors).
