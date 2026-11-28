# Dense Traffic LS - architecture

## The problem

GTA V caps ambient traffic inside the engine. The in-game density slider is already at its maximum on the
project owner's setup, and even then the streets of Los Santos feel emptier than real Los Angeles, especially at rush
hour. Other mods in this project (Human Traffic AI, RealCrash, Road Law LS, Breakdown LS) only act on cars the
game population owns, so "more traffic" has to be real ambient cars, not props that other mods ignore.

Dense Traffic LS adds real vehicles beyond the engine cap. It places them out of sight on road nodes, already
rolling, keeps them for a short time, and then hands them back to the game with `MarkAsNoLongerNeeded()`.
From that moment they are ordinary ambient traffic.

## Files

| File | Role |
|------|------|
| `src/TraficDenseScript.cs` | `TraficDense.TraficDenseScript`, the SHVDN `Script`. All game calls: survey, spawn, fade, lifecycle, log. |
| `src/TrafficRules.cs` | `TrafficRules`, pure functions with no GTA types (clock curve, areas, road classes, counts, choices, lifecycle decisions). |
| `tests/TrafficTests.cs` | Console test bench for `TrafficRules` (45 checks). |
| `TraficDense.ini` | Default configuration. |

The split exists so that every rule that can be wrong in a subtle way (numbers, thresholds, geometry) is
testable outside the game, and the script class is only glue.

## Main loop

`OnTick` runs every frame but is cheap: it smooths the frame rate (`fps += (1/dt - fps) * .02`) and runs `Fade()`.
The real work happens in `Step()` at most once every `SpawnIntervalMs` (700 ms by default), inside a try/catch
that logs `TICK_ERROR` and backs off 3 s instead of letting an exception reach the SHVDN script runner.

`Step()` does, in order:

1. `Manage()`: decide the fate of every car this mod placed (see Lifecycle).
2. Every 5 minutes write a `STATS` line to the log.
3. `PauseReason()`: if any pause condition holds, log `PAUSE <reason>` once and stop here.
4. Every 1.5 s `Survey()`: read the clock, weekend flag, rain, zone, street, and count nearby moving traffic.
5. `TrafficRules.ToSpawn(wanted, counted, pending, maxPending)` and, if positive, `Spawn()` one car.

One car per step is deliberate: spawning is the expensive part (model streaming, ped creation, node queries) and
a fixed trickle keeps frame time flat on a laptop with integrated graphics.

## How many cars: fill the gap

`Survey()` counts every vehicle within `CountRadiusMeters` (160 m) that is on a road class (no boats, aircraft,
trains, bicycles), is not the player's, and has a living non-player driver. Parked cars have no driver, so they
are not counted. The target is:

    wanted = peak * clock(hour, weekend) * max(areaFactor, roadFloor) * (1 - .12 * rain) * fpsFactor

- `clock` uses the same keypoints as Reality Engine V (Los Angeles traffic counts), copied into
  `WeekdayTraffic` and `WeekendTraffic`, so engine traffic and extra traffic rise and fall together.
  Weekdays peak 8h and 17-18:30 and bottom out near 3h; weekends are later and flatter.
- `areaFactor` maps GTA zone codes (`GET_NAME_OF_ZONE`) to Core 1.0, Urban .85, Suburb .6, Town .35, Wild .15.
  An unknown or empty zone counts as Suburb.
- `roadFloor` keeps freeways at .8 and highways at .45 even across empty country, because through traffic exists
  there in reality. Road class comes from the street name (`Fwy`, `Hwy`, `Blvd`, `Rd`...), the same classes as
  Human Traffic AI.
- `fpsFactor` is linear between `MinFps` (14) and `FullFps` (24): nothing is added at 14 fps and below.

The mod only fills `wanted - counted`, capped by `MaxPending - placed.Count`. Cars the game placed itself
reduce what is added, so the sum never overshoots the clock curve.

## Where and what: placing a car

`Spawn()` tries up to three candidates per step.

- Direction: if the player moves faster than 6 m/s, a random angle within +/-75 degrees of the heading, so the
  traffic is met ahead. Otherwise any direction.
- Distance: from `MinHiddenMeters` (110) or `MinVisibleMeters` (175) up to `MaxMeters` (235).
- Position: `GET_NTH_CLOSEST_VEHICLE_NODE_WITH_HEADING` at a random depth 0-3 for variety. A node with two lanes or
  more sits on the centre line, so the car is shifted 2.6 m to the right of the node heading when
  `IS_POINT_ON_ROAD` accepts it (`TrafficRules.RightOf`).
- Visibility: `IS_SPHERE_VISIBLE`. Hidden points are accepted from 110 m. Points in view are accepted only beyond
  175 m and the car fades in over 1.5 s (`Opacity` 0 to 255, `Fade()`), so nothing pops in front of the player.
- Clearance: no vehicle within 14 m and no ped within 4 m of the point.

Model choice (`ChooseModel`, `TrafficRules.ChooseKind`): by default a model from `models`, the list of
non-persistent civilian cars the engine currently streams around the player, weighted toward models copied less
often (`PickWeighted`, reset every 5 minutes) to avoid clone convoys. Copying streamed models costs no extra
memory. Weekday business hours add delivery vans (`Vans`) and box trucks (`Trucks`), and freeways at night get
trucks 30 % of the time. These models are requested and may take a few ticks; `loadingHash` tracks one pending
request with a 6 s timeout (`MODEL_TIMEOUT`). With nothing to copy (empty road) it falls back to plain `Sedans`.
The `Civilian` filter excludes police, emergency, military, buses and taxis.

`Place()` creates the vehicle and a random driver, optionally a passenger (`PassengerChance`: about 10 % on the
commute, 32 % evenings, up to 38 % weekend days), sets dirt (`Dirt`: dusty in the country, grimy in town, worse
after rain), driver ability and aggressiveness, `TASK_VEHICLE_DRIVE_WANDER` with driving flags `786603` (stop at
lights, steer around cars and peds) and `v.ForwardSpeed = speed`. The start speed is the road limit
(`LimitKmh`: 105 / 89 / 72 / 64 / 48 km/h) with +/-6 % variation, 60-80 % of it at rush hour and 18 % less in
heavy rain. A car created at rest would be rear-ended by the traffic behind; a car created at speed blends in.

## Lifecycle: persistent, then released

While in `placed` a car is persistent (it is a script-created vehicle), so the engine will not delete it. That is
what lets it survive the walk to the player. `TrafficRules.Decide` then resolves each car:

- within `ReleaseMeters` (95): `Release`: reset opacity, `MarkAsNoLongerNeeded()` on the occupants and the car.
- beyond `RemoveMeters` (300) and off screen: `Remove` (delete car and occupants).
- older than `MaxAgeSeconds` (50): released if on screen, deleted otherwise (never delete under the player's eyes).
- otherwise keep.

Independently, a car that crashed, lost its driver or was taken by the player is released immediately: it is no
longer ours to manage and is never deleted under the player.

Why release at 95 m: other mods (Human Traffic AI, RealCrash, ...) deliberately skip entities that are
`IsPersistent` so as not to disturb mission or script vehicles. Releasing makes the car look like ordinary
ambient traffic to them. `ReleaseMeters` is clamped below `MinHiddenMeters - 5` so a car is never released while
it could still be seen popping in.

## Pauses

`PauseReason()` stops adding cars when:

- the `LS_POPULATION_OVERRIDE` AppDomain flag is true (Extreme Weather storm; `ReleaseAll()` also runs so the
  streets are not held by this mod's cars),
- a cutscene is active, the player is dead, a Rockstar mission is active (`PauseDuringMissions`),
- the `LivingInteriors.Inside` flag is true (the player is inside an interior),
- the player is in an aircraft or boat or more than 40 m above ground.

During a pause existing cars are still managed (released or removed) so nothing is left behind.

## Interop with other mods

The mod never calls the density natives (`SET_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME` and friends). Reality
Engine V owns them; two mods fighting over a per-frame native would flicker. Dense Traffic LS only reads and fills.

AppDomain keys read (no hard references, no writes):

| Key | Type | Meaning |
|-----|------|---------|
| `LS_POPULATION_OVERRIDE` | bool | Another mod (Extreme Weather) empties the population: pause and release. |
| `LivingInteriors.Inside` | bool | The player is inside an interior: pause. |

It publishes no key.

## Logging and evidence

`scripts\TraficDense.log` receives `INIT`, `PAUSE`/`RESUME`, `MODEL_TIMEOUT`, `TICK_ERROR`, `CONFIG_ERROR` and,
every 5 minutes, `STATS zone=.. road=.. wanted=.. counted=.. pending=.. fps=.. placed=.. released=.. removed=..`.
`placed` counts cars created, `released` those handed to the game, `removed` those deleted before reaching
the player. A high `removed` share is normal: cars placed on side roads or in the wrong direction never arrive.
The log cannot show whether the engine later culls a released car; that requires watching `counted` rise and
persist, which is the open question in Limitations.

## Test bench

`tests/TrafficTests.cs` compiles `TrafficRules.cs` alone and runs 45 checks without the game. It proves the
clock curve keypoints and wrap-around, road classification and limits, zone grouping, linear FPS back-off and
its degenerate bounds, `Wanted` at peak/rain/freeway/low FPS, `ToSpawn` under the pending cap, the vehicle kind
choice (night freeway trucks, weekday deliveries), passenger odds, start speeds, weighted model choice
(including an empty list), dirt bounds, the visibility/distance rule, the rotation and right-lane geometry
(heading 0 is north, 90 is west) and the `Decide` thresholds. It does not prove anything about engine behaviour.

## Limitations

- Gameplay evidence is thin: one day of log, no formal measurement of whether released cars survive culling.
- `World.GetNearbyVehicles` and `GET_NTH_CLOSEST_VEHICLE_NODE_WITH_HEADING` are called every step; on a weak CPU
  this is the main cost, hence the FPS back-off.
- Lane placement uses a fixed 2.6 m right-hand offset; narrow or one-way roads can place a car slightly off lane.
- Street-name classification relies on English names; custom street names fall back to `Street`.
- Zone grouping is a hand-made list; unlisted zones are `Wild`.
- Built against ScriptHookVDotNet 3 (legacy). `Vehicle.Create` is not present in the SHVDN Enhanced API surface
  used for the compile probe, so Enhanced would need a small port.
