# Chirpy

An in-game chat assistant. A local language model answers questions about the
loaded city by calling read-only "tools" that Chirpy implements in C#.

## How it fits together

```
UI module (Chirpy/UI)            C# (Chirpy/)                         Child process
chat-window.tsx  -- triggers -->  ChirpyUISystem (main thread)
                 <-- "chat" ---    |- .Chat.cs   conversation + tool loop
                                   |- .Tools.cs  reads game systems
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

## Game internals

Read by `ChirpyUISystem.Tools.cs`, always on the main thread. None of these are
documented modding APIs; check them after a game update.

| Member | Tool | Notes |
|---|---|---|
| `CitySystem.City` | all | City entity; `Entity.Null` before a city loads |
| `Game.City.Population` (`m_Population`, `m_AverageHappiness`, `m_AverageHealth`) on the city | overview | Same source as vanilla's happiness bar |
| `Game.City.PlayerMoney` (`money`, `m_Unlimited`) | overview | |
| `Game.City.MilestoneLevel.m_AchievedMilestone`, `Game.City.XP.m_XP` | overview | |
| `CityConfigurationSystem.cityName` | overview | |
| `TimeSystem.GetCurrentDateTime()` | overview | |
| `SimulationSystem.selectedSpeed` | overview | 0 = paused |
| `CityStatisticsSystem.GetStatisticValue(Long)(StatisticType)` | overview, statistic | Latest sample, as in the Statistics panel; it completes its own writers |
| `ResidentialDemandSystem.buildingDemand` (int3), `CommercialDemandSystem.buildingDemand`, `IndustrialDemandSystem.{industrial,storage,office}BuildingDemand` | demand | **Raw** 0-100 targets. Vanilla's bars (`CityInfoUISystem`) ease toward them over time, so they can briefly differ |
| `*DemandSystem.Get*DemandFactors(out JobHandle)` | demand | Indexed by `DemandFactor`. **Complete the handle before reading**, as `CityInfoUISystem.WriteDemandFactors` does |
| `CityServiceBudgetSystem.GetIncome/GetExpense/GetTotalIncome/GetTotalExpenses/GetBalance` | budget, overview | Indexed by `IncomeSource`/`ExpenseSource`. Expense items are positive; `GetTotalExpenses()` is negative |
| `LoanSystem.CurrentLoan` (`Game.Tools`), `.Creditworthiness` | budget | |
| `TaxSystem.GetTaxRate(TaxAreaType)` | budget | Global rate plus the area's offset, in percent |
| `ElectricityStatisticsSystem.{production, consumption, fulfilledConsumption, batteryCharge, batteryCapacity}` | utilities | Raw game units |
| `WaterStatisticsSystem.{fresh,sewage}{Capacity, Consumption}`, `fulfilled*` | utilities | Raw game units |
| `CitizenHappinessSystem.GetHappinessFactor(factor, HappinessFactorParameterData buffer, ref ComponentLookup<Locked>)` | happiness | `.x` is the value vanilla shows. Needs the `HappinessFactorParameterData` singleton |
| `MilestoneData.{m_Index, m_XpRequried}` (sic) on milestone prefabs | overview | Next milestone = `m_AchievedMilestone + 1` |
| `CountHouseholdDataSystem` (`ChildrenCount`... `HighlyEducatedCount`, `StudentCount`, `WorkableCitizenCount`, `CityWorkerCount`, `UnemploymentRate`, `HomelessCitizenCount`, `MovingInCitizenCount`, `MovingAwayHouseholdCount`) | population details | Last completed count; plain fields, no job to wait for |
| `CountWorkplacesSystem.m_LastFreeWorkplaces/m_LastTotalWorkplaces` (`Game.Companies.Workplaces`) | population details | By education level |
| `CountResidentialPropertySystem.FreeProperties/TotalProperties` (int3: low, medium, high density) | population details | |
| Query `PrefabData + UIObjectData + ServiceData` | services | Vanilla `ServiceBudgetUISystem`'s query: the budget panel's services |
| `CityServiceBudgetSystem.GetServiceBudget/GetServiceEfficiency/GetEstimatedServiceBudget(out upkeep)/GetServiceBuildings/GetNumberOfServiceBuildings/GetWorkersAndWorkplaces` | services | Upkeep is a positive cost. Buildings and workers are summed over the service's building prefabs |
| Query `Icon + PrefabRef`, without `Deleted`/`Temp`, `m_ClusterLayer == Default` | problems | Notification icons. `Marker` (e.g. stops) and `Transaction` (money pop-ups) layers are skipped. Grouped by notification prefab |
| Locale keys `Notifications.TITLE[...]`, `Policy.TITLE[...]`, `Services.NAME[...]` via `localizationManager.activeDictionary` | problems, policies, services | The player's language; falls back to the prefab name |
| `DynamicBuffer<Game.Policies.Policy>` on the city, `PolicyFlags.Active` | policies | City-wide policies only (not district ones) |
| `Game.City.Tourism` on the city (`m_CurrentTourists`, `m_AverageTourists`, `m_Attractiveness`, `m_Lodging` = used, total) | tourism | |
| `ClimateSystem.{temperature, precipitation, cloudiness, isRaining, isSnowing, classification, currentSeasonName}` | weather | |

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
7. **New tools:** "What problems does my city have?" should name problems you
   can see as icons (compare with the notification icons on the map), and
   "How are my services?" should match the budget panel's service tab.

Logs: `Chirpy.Mod.log` (setup, server command line, failures),
`ModsData/Chirpy/logs/llama-server.log` (model loading, out-of-memory),
`UI.log` (UI errors).
