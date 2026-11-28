<p align="center"><img src="docs/media/banner.png" alt="Dense Traffic LS - Real extra cars beyond the engine traffic cap, following clock, district and rain." width="100%"></p>

<p align="center">
  <a href="https://github.com/martzloffeyden-hub/GTA-DENSE-TRAFFIC/releases/latest"><img alt="download" src="https://img.shields.io/badge/download-v1.0.0-FFC24D?style=for-the-badge&labelColor=0B1220"></a>
  <a href="#status"><img alt="status" src="https://img.shields.io/badge/status-loaded%20in%20game-FFC24D?style=for-the-badge&labelColor=0B1220"></a>
  <img alt="tests" src="https://img.shields.io/badge/tests-45%20checks-7CFFB2?style=for-the-badge&labelColor=0B1220">
  <img alt="warnings" src="https://img.shields.io/badge/warnings-0-7CFFB2?style=for-the-badge&labelColor=0B1220">
  <img alt="GTA V" src="https://img.shields.io/badge/GTA%20V-Legacy-E8F1FF?style=for-the-badge&labelColor=0B1220">
  <a href="#compatibility"><img alt="Enhanced" src="https://img.shields.io/badge/Enhanced-not%20yet-5A6478?style=for-the-badge&labelColor=0B1220"></a>
  <a href="LICENSE"><img alt="license" src="https://img.shields.io/badge/license-MIT-E8F1FF?style=for-the-badge&labelColor=0B1220"></a>
</p>

<p align="center">
  <a href="https://github.com/martzloffeyden-hub/GTA-DENSE-TRAFFIC/releases/latest"><b>Download</b></a> &nbsp;·&nbsp; <a href="#install">Install</a> &nbsp;·&nbsp; <a href="#configuration">Configuration</a> &nbsp;·&nbsp; <a href="docs/ARCHITECTURE.md">Architecture</a> &nbsp;·&nbsp; <a href="https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER">City life mods in Los Santos Atelier</a>
</p>

---

**Dense Traffic LS** · The streets of Los Angeles carry more traffic than the engine normally allows: rush hour fills the avenues, 3 a.m. is nearly empty, freeways stay busy and trucks own them at night. The extra cars are real ambient traffic that other mods treat like any car.

## Highlights

- Adds real moving cars beyond the engine cap, placed out of sight on road nodes and already rolling
- Amount follows the Reality Engine V weekday/weekend clock curve, the district type and rain
- Cars are released with MarkAsNoLongerNeeded at 95 m so other mods see ordinary ambient traffic
- Copies models the game already streams; adds delivery vans on weekdays and trucks on night freeways
- Backs off smoothly with frame rate (14-24 fps by default) for integrated graphics
- Pauses for storms, cutscenes, missions, interiors, aircraft and boats; never calls density natives

## Status

> [!NOTE]
> **Loaded in game, lightly played.** TraficDense.log in the game scripts folder has 42 lines, all dated 2026-11-16, 4 INIT sessions, no error lines. STATS lines show a session reaching placed=588 released=239 removed=349 with counted rising to 16-50, and pauses for missions. One day only, and the log cannot show whether the engine culls released cars. The DLL is currently in the disabled-scripts folder. Bug reports from longer sessions are very welcome.

## Install

**1. Script-mod basics** (GTA V Legacy, story mode):

|  | Version |  |
|---|---|---|
| ScriptHookV | matching your game build | [link](http://www.dev-c.com/gtav/scripthookv/) |
| ScriptHookVDotNet 3 | 3.7.0 nightly (built against nightly.188) | [link](https://github.com/scripthookvdotnet/scripthookvdotnet-nightly/releases) |
| Reality Engine V *(optional)* | any (optional, owns the density natives; its clock curve is copied here) |  |

**2. [Download Dense Traffic LS](https://github.com/martzloffeyden-hub/GTA-DENSE-TRAFFIC/releases/latest)** (`GTA-DENSE-TRAFFIC-v1.0.0.zip`), right-click the zip → *Properties* → *Unblock*, then copy its `scripts` folder into your GTA V folder. It adds:

```
scripts/TraficDense.dll
scripts/TraficDense.ini
```

**3. Play.** Load story mode: the mod starts on its own.

Uninstall: delete those files (or run `scripts\uninstall.ps1 -GameDir "<GTA V>"` from a clone, which moves them aside). Your existing `.ini` is never overwritten by `scripts\install.ps1`.

> [!WARNING]
> Single-player only. Never load script mods in GTA Online.

## How it works

Every 700 ms at most, the script counts moving traffic with a living NPC driver within 160 m and computes a target from a clock curve (same keypoints as Reality Engine V), a zone factor, a freeway/highway floor, rain and an FPS factor. If the target exceeds the count, and fewer than MaxPending placed cars are still on their way, it places one car: a node found with GET_NTH_CLOSEST_VEHICLE_NODE_WITH_HEADING 110-235 m away (ahead of the player when moving), shifted to the right-hand lane, hidden or fading in beyond 175 m, with a driver, optional passenger, TASK_VEHICLE_DRIVE_WANDER and an initial forward speed near the road limit. Placed cars stay persistent until they come within 95 m (released with MarkAsNoLongerNeeded), or are deleted if they stay hidden beyond 300 m or older than 50 s. The pure rules live in TrafficRules and are unit tested.

The full design (main loop, engine facts it relies on, decisions and their reasons) is in **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)**.

## Works with the rest of the Atelier

Mods in [Los Santos Atelier](https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER) never reference each other: they share values through `AppDomain.CurrentDomain.SetData/GetData`. Each one runs fine alone; together they react to each other.

|  | Key | Type / source | Meaning |
|---|---|---|---|
| reads | `LS_POPULATION_OVERRIDE` | from Extreme Weather | True while the population is emptied (storm): the mod pauses and releases all its cars. |
| reads | `LivingInteriors.Inside` | from Living Interiors | True while the player is inside an interior: the mod pauses. |

## Configuration

Everything lives in `scripts/TraficDense.ini` (created by the zip, commented in English, never overwritten by the installer).

<details><summary>All 16 settings</summary>

| Key | Default | Meaning |
|---|---|---|
| `[General]` `Enabled` | `true` | Master switch. |
| `[General]` `Notifications` | `true` | Show a ticker notification when the mod starts. |
| `[General]` `PauseDuringMissions` | `true` | Pause while a Rockstar mission is active. |
| `[Density]` `VehiclesAtPeak` | `40` | Moving vehicles wanted around the player at peak (downtown, rush hour, fair weather); 0 adds nothing; clamped 0-120. |
| `[Density]` `CountRadiusMeters` | `160.0` | Radius in which existing moving traffic is counted (60-300). |
| `[Density]` `MaxPending` | `8` | Most placed cars kept by the mod at once while they travel toward the player (1-30). |
| `[Density]` `SpawnIntervalMs` | `700` | Minimum milliseconds between two placements (200-10000). |
| `[Density]` `Passengers` | `true` | Add passengers with odds that depend on the hour and weekend. |
| `[Spawn]` `MinHiddenMeters` | `110.0` | Closest distance for a car placed out of the field of view (60-300). |
| `[Spawn]` `MinVisibleMeters` | `175.0` | Closest distance for a car placed in view; it fades in. |
| `[Spawn]` `MaxMeters` | `235.0` | Farthest placement distance (kept at least 20 m above MinHiddenMeters). |
| `[Spawn]` `ReleaseMeters` | `95.0` | Under this distance a car is handed to the game as normal traffic (20 m up to MinHiddenMeters - 5). |
| `[Spawn]` `RemoveMeters` | `300.0` | A car that never came near is deleted beyond this distance, out of sight only (at least MaxMeters + 30). |
| `[Spawn]` `MaxAgeSeconds` | `50` | Age after which an unreleased car is released if on screen, deleted otherwise (10-300). |
| `[Performance]` `MinFps` | `14.0` | At or below this frame rate nothing is added. |
| `[Performance]` `FullFps` | `24.0` | At or above this frame rate the full target traffic is used. |

</details>

INI key names are kept from the original release so existing configurations keep working.

## Compatibility

|  |  |
|---|---|
| GTA V Legacy | supported (built and checked against game build 1.0.3889) |
| ScriptHookVDotNet | 3.7.0 nightly (built against nightly.188) |
| GTA V Enhanced | not yet: GTA.Vehicle.Create (compile probe against ScriptHookVDotNet Enhanced 3.9.0) |

Every PC owner of GTA V Enhanced also owns GTA V Legacy (Steam, Epic and Rockstar Launcher list both), which is where the script-mod ecosystem lives.

## Build from source

```powershell
.\scripts\build.ps1 -GameDir "C:\Path\To\Grand Theft Auto V"
.\scripts\install.ps1 -GameDir "C:\Path\To\Grand Theft Auto V"
```

The build uses the .NET Framework 4 compiler that ships with Windows, treats every warning as an error, runs the test benches, checks the script entry points by reflection and writes `build\BUILD_REPORT.txt` with SHA-256 hashes. The game folder is only read, for compile-time references. Add `-ShvdnEnhancedDir <folder>` to probe the API against ScriptHookVDotNet Enhanced.

**Test bench:** 45 automated checks in `tests/TrafficTests.cs` - Pure rules without the game: clock curve and wrap-around, road classes and limits, zone grouping, FPS back-off, wanted count and spawn cap, vehicle kind and passenger odds, start speeds, weighted model choice, distance and lane geometry, and the keep/release/remove decision.

## Limitations

- Only one day of gameplay logs; no measurement yet of how long released cars survive engine culling.
- Lane placement uses a fixed 2.6 m right-hand offset, so narrow or one-way roads can be slightly off lane.
- Road class comes from English street names and zone grouping is a hand-made list; unlisted zones count as wild.
- Per-step nearby-vehicle and road-node queries cost CPU on weak machines; the FPS back-off is the safeguard.
- Does not compile against SHVDN Enhanced because Vehicle.Create is missing there.

## Roadmap

- Measure how many released cars the engine culls, using the STATS counters over longer sessions.
- Port vehicle creation to the SHVDN Enhanced API.
- Smarter lane detection from node lane count and direction instead of a fixed offset.

## Credits

Concept, game design, rules and in-game testing by **[martzloffeyden-hub](https://github.com/martzloffeyden-hub)**. Code, test benches and documentation written with **[Claude](https://www.anthropic.com/claude)** (Anthropic) in Claude Code, as an AI pair-programmer. Decisions that shaped this mod:

- The project owner set the goal of more traffic than the engine cap allows at the real rhythm of Los Angeles, after raising the in-game density slider to its maximum.
- The owner required that the extra cars be handed back to the game so other mods (Human Traffic AI, RealCrash, Road Law LS, Breakdown LS) treat them as ordinary traffic.
- The owner required the mod never to touch the density natives, which Reality Engine V owns, and to reuse its clock curve.
- Frame-rate back-off and small caps (pending cars, one spawn per 700 ms) come from the owner playing on a laptop with integrated graphics.

Part of **[Los Santos Atelier](https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER)**, an ecosystem of GTA V mods built by one player and Claude.

## Legal

Dense Traffic LS is an independent, non-commercial fan project. It is not affiliated with or endorsed by Rockstar Games or Take-Two Interactive. *Grand Theft Auto* and *GTA V* are trademarks of Take-Two Interactive. This repository contains no game files; the mod uses the game you own at runtime. Code is released under the [MIT License](LICENSE).
