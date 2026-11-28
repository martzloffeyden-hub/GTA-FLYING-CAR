<p align="center"><img src="docs/media/banner.png" alt="Flying Car V - Any land vehicle becomes an eVTOL, sized from its real mass and dimensions" width="100%"></p>

<p align="center">
  <a href="https://github.com/martzloffeyden-hub/GTA-FLYING-CAR/releases/latest"><img alt="download" src="https://img.shields.io/badge/download-v1.0.0-FFC24D?style=for-the-badge&labelColor=0B1220"></a>
  <a href="#status"><img alt="status" src="https://img.shields.io/badge/status-field--tested-7CFFB2?style=for-the-badge&labelColor=0B1220"></a>
  <img alt="tests" src="https://img.shields.io/badge/tests-33%20checks-7CFFB2?style=for-the-badge&labelColor=0B1220">
  <img alt="warnings" src="https://img.shields.io/badge/warnings-0-7CFFB2?style=for-the-badge&labelColor=0B1220">
  <img alt="GTA V" src="https://img.shields.io/badge/GTA%20V-Legacy-E8F1FF?style=for-the-badge&labelColor=0B1220">
  <a href="#compatibility"><img alt="Enhanced" src="https://img.shields.io/badge/Enhanced-not%20yet-5A6478?style=for-the-badge&labelColor=0B1220"></a>
  <a href="LICENSE"><img alt="license" src="https://img.shields.io/badge/license-MIT-E8F1FF?style=for-the-badge&labelColor=0B1220"></a>
</p>

<p align="center">
  <a href="https://github.com/martzloffeyden-hub/GTA-FLYING-CAR/releases/latest"><b>Download</b></a> &nbsp;·&nbsp; <a href="#install">Install</a> &nbsp;·&nbsp; <a href="#controls">Controls</a> &nbsp;·&nbsp; <a href="#configuration">Configuration</a> &nbsp;·&nbsp; <a href="docs/ARCHITECTURE.md">Architecture</a> &nbsp;·&nbsp; <a href="https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER">Driving mods in Los Santos Atelier</a>
</p>

---

**Flying Car V** · Press a key at the wheel of a stopped car and four ducted coaxial pods unfold from the body. You climb, hover and fly it with an assisted flight law that holds position and altitude when you let go, or switch to a manual law with no protection. The kit is sized for each vehicle, so a 1.5 t sedan becomes a ~3.4 t craft with about 6 minutes of hover on a real battery model.

## Highlights

- Kit sized per vehicle from handling mass and model size: 4 ducted coaxial pods, Li-ion pack, motors, ballistic parachute
- Assisted law: speed commands, position and altitude hold, automatic flare, 40 deg tilt, no vortex ring state
- Manual law: direct attitude and collective, no protection, vortex ring state active
- Real-physics 6-DOF model in src/AeroRules.cs: ISA density, ground effect, wind and turbulence, battery sag and heat
- Fault tolerance: one motor out keeps flying, a lost pod forces the ballistic parachute (automatic)
- Fast DC charging at gas station pumps, paid per kWh, plus cockpit alerts, traffic and airspace advisories

## Status

> [!NOTE]
> **Field-tested.** Played in the project owner's game (GTA V Legacy) across several sessions. Game log shows 15 script starts over 3 days (2026-11-23 to 2026-11-25), 34 kit sizing sheets on 8 vehicle models, 546 in-flight log lines, 52 landings, 3 parachute deployments, 402 alerts, 0 logged errors. No fast-charging event was logged.

## Install

**1. Script-mod basics** (GTA V Legacy, story mode):

|  | Version |  |
|---|---|---|
| ScriptHookV | matching your game build | [link](http://www.dev-c.com/gtav/scripthookv/) |
| ScriptHookVDotNet 3 | 3.7.0 nightly (built against nightly.188) | [link](https://github.com/scripthookvdotnet/scripthookvdotnet-nightly/releases) |

**2. [Download Flying Car V](https://github.com/martzloffeyden-hub/GTA-FLYING-CAR/releases/latest)** (`GTA-FLYING-CAR-v1.0.0.zip`), right-click the zip → *Properties* → *Unblock*, then copy its `scripts` folder into your GTA V folder. It adds:

```
scripts/VoitureVolante.dll
scripts/VoitureVolante.ini
```

**3. Play.** Load story mode and press <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>V</kbd> to unfold the kit (at the wheel, stopped) or fold it back (on the ground).

Uninstall: delete those files (or run `scripts\uninstall.ps1 -GameDir "<GTA V>"` from a clone, which moves them aside). Your existing `.ini` is never overwritten by `scripts\install.ps1`.

> [!WARNING]
> Single-player only. Never load script mods in GTA Online.

## Controls

| Keys | Action |
|---|---|
| <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>V</kbd> | Unfold the kit (at the wheel, stopped) or fold it back (on the ground) |
| <kbd>Shift</kbd> | Climb; first press arms the rotors and takes off |
| <kbd>Ctrl</kbd> | Descend |
| <kbd>Accelerator</kbd> / <kbd>Brake</kbd> | Forward / backward flight |
| <kbd>A</kbd> / D (steering) | Turn (bank in the manual law) |
| <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>F</kbd> | Switch between ASSISTED and MANUAL flight law |
| <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>X</kbd> | Fire the ballistic parachute (in flight) |
| <kbd>Gamepad L3</kbd>+<kbd>R3</kbd> | Unfold / fold the kit |
| Gamepad L3+RB (R1) | Switch flight law |
| Gamepad L3+A (Cross) | Parachute |
| Gamepad left stick up / <kbd>down</kbd> | Climb (arms the rotors) / descend |
| Gamepad RT (R2) / LT (L2) | Forward / backward |

## How it works

VoitureVolanteScript runs every frame. Sizing.Size iterates a mass spiral (mass, rotor power, motor mass, battery mass) until it converges and returns a KitSpec with mass, inertia, pack and drag data. Each frame the script reads the vehicle velocity, runs Airframe.Step in 20 ms sub-steps (atmosphere, four rotors with momentum theory, ground effect and vortex ring state, battery, fault-tolerant thrust mixer, body drag and lift, wind plus Gauss-Markov turbulence, FlightComputer with an SO(3) attitude loop) and writes back Vehicle.Velocity and WorldRotationVelocity. The game keeps gravity, collisions and wheel contact; its own drag is cancelled by comparing the velocity the mod imposed with the velocity read back, and real impacts are detected when the residual exceeds 1 m/s. Height above ground or water comes from one raycast per frame in round robin.

The full design (main loop, engine facts it relies on, decisions and their reasons) is in **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)**.

## Works with the rest of the Atelier

Mods in [Los Santos Atelier](https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER) never reference each other: they share values through `AppDomain.CurrentDomain.SetData/GetData`. Each one runs fine alone; together they react to each other.

|  | Key | Type / source | Meaning |
|---|---|---|---|
| publishes | `VoitureVolante.Airborne` | bool | True while a kit is deployed and ready and the vehicle is in the air; published when the value changes |

**Player safety.** While the player flies (and for 3 s after landing) the player is collision, fire and explosion proof and the car is fire and explosion proof; the car body stays deformable. The kit itself is unbreakable by default. Downwash only pushes NPC pedestrians.

## Configuration

Everything lives in `scripts/VoitureVolante.ini` (created by the zip, commented in English, never overwritten by the installer).

<details><summary>All 35 settings</summary>

| Key | Default | Meaning |
|---|---|---|
| `[Keys]` `Kit` | `Control+Alt+V` | Key that unfolds or folds the kit |
| `[Keys]` `Mode` | `Control+Alt+F` | Key that switches ASSISTED and MANUAL flight law |
| `[Keys]` `Parachute` | `Control+Alt+X` | Key that fires the ballistic parachute |
| `[Keys]` `Climb` | `ShiftKey` | Keyboard climb key |
| `[Keys]` `Descend` | `ControlKey` | Keyboard descend key |
| `[Keys]` `InvertPadVertical` | `false` | True if the gamepad left stick should climb when pulled towards you |
| `[Keys]` `PadCombos` | `true` | Enable the gamepad combos L3+R3, L3+RB and L3+A |
| `[Flight]` `StartInManual` | `false` | Start each kit in the MANUAL law instead of ASSISTED |
| `[Flight]` `MaxSpeedKmh` | `130` | Maximum speed in the ASSISTED law (before the power multiplier effect) |
| `[Flight]` `MaxClimb` | `6` | Maximum climb rate in m/s (ASSISTED) |
| `[Flight]` `MaxDescent` | `15` | Maximum descent rate in m/s (ASSISTED) |
| `[Flight]` `MaxTiltAssisted` | `40` | Maximum tilt in degrees in the ASSISTED law |
| `[Flight]` `MaxTiltManual` | `35` | Maximum attitude in degrees in the MANUAL law |
| `[Flight]` `MaxYawRate` | `90` | Maximum yaw rate in degrees per second in hover |
| `[Flight]` `AutoParachute` | `true` | Fire the parachute automatically on insufficient thrust, a lost pod or a flipped vehicle |
| `[Technology]` `UnlimitedBattery` | `true` | Battery always full and cold; false gives the real endurance of a few minutes |
| `[Technology]` `PowerMultiplier` | `3` | Cheat: motor power multiplier with no added mass (1 = real) |
| `[Technology]` `CellWhKg` | `240` | Cell energy density in Wh/kg |
| `[Technology]` `BatteryShare` | `0.30` | Battery share of take-off mass |
| `[Technology]` `MotorKwPerKg` | `9` | Motor and inverter peak power per kg |
| `[Technology]` `ThrustToWeight` | `1.6` | Maximum thrust over weight (margin for maneuvering and failures) |
| `[Technology]` `RotorAreaPerFootprint` | `1.5` | Rotor disc area over vehicle footprint area |
| `[Technology]` `FigureOfMerit` | `0.70` | Efficiency of a ducted coaxial rotor |
| `[Technology]` `ParachuteDescent` | `7.5` | Descent speed under the parachute in m/s |
| `[Charging]` `ChargerKw` | `350` | Maximum DC charger power in kW |
| `[Charging]` `PricePerKwh` | `0.48` | Price per kWh in dollars |
| `[Display]` `Hud` | `true` | Show the on-screen instruments |
| `[Display]` `Rotors` | `true` | Show visible rotor props on the pods |
| `[Display]` `RotorModels` | `prop_air_propeller01,prop_ld_fan_01,prop_fan_01` | Prop models tried in order for the visible rotors |
| `[Display]` `NavigationLights` | `true` | Navigation lights, strobes and landing light |
| `[Display]` `Downwash` | `true` | Dust and spray effect under the rotors |
| `[Display]` `PadRumble` | `true` | Gamepad vibration in flight |
| `[World]` `DownwashPushesPeds` | `true` | Rotor downwash knocks pedestrians over (NPCs only) |
| `[World]` `PlayerShield` | `true` | Player and car are fire, explosion and collision proof while flying (the car body stays deformable) |
| `[World]` `KitIndestructible` | `true` | Arms, rotors and motors take no damage; the car keeps normal GTA damage |

</details>

INI key names are kept from the original release so existing configurations keep working.

## Compatibility

|  |  |
|---|---|
| GTA V Legacy | supported (built and checked against game build 1.0.3889) |
| ScriptHookVDotNet | 3.7.0 nightly (built against nightly.188) |
| GTA V Enhanced | not yet: GTA.Input namespace and ControlAction (input API differs in Enhanced) (compile probe against ScriptHookVDotNet Enhanced 3.9.0) |

Every PC owner of GTA V Enhanced also owns GTA V Legacy (Steam, Epic and Rockstar Launcher list both), which is where the script-mod ecosystem lives.

## Build from source

```powershell
.\scripts\build.ps1 -GameDir "C:\Path\To\Grand Theft Auto V"
.\scripts\install.ps1 -GameDir "C:\Path\To\Grand Theft Auto V"
```

The build uses the .NET Framework 4 compiler that ships with Windows, treats every warning as an error, runs the test benches, checks the script entry points by reflection and writes `build\BUILD_REPORT.txt` with SHA-256 hashes. The game folder is only read, for compile-time references. Add `-ShvdnEnhancedDir <folder>` to probe the API against ScriptHookVDotNet Enhanced.

**Test bench:** 33 automated checks in `tests/AeroTests.cs` - Kit sizing and mass closure for sedan, bus and motorcycle; ISA density; battery sag, discharge, heating; hover, wind hold, top speed, turn, climb, descent, take-off, flared landing and 200 m fast descent in a 6-DOF simulation; MANUAL attitude; single-motor failure, pod loss, parachute, vortex ring state, empty battery, ground effect, simulated endurance and the x3 power mode.

## Limitations

- The physics bench uses a flat ground and a rigid body; game collisions, slopes and water are verified only by playing
- Velocity is overwritten each frame, so impacts are detected through a 1 m/s residual threshold
- Visible rotors need one of the configured stock prop models; otherwise they are invisible while the physics still works
- Airspace, terrain and traffic messages use approximate coordinates and are advisory only
- Charging only recognises stock gas pump props within 8 m of the stopped car
- No Enhanced runtime support: the code uses GTA.Input.ControlAction, which does not compile against the Enhanced probe

## Roadmap

- Port the input layer so the mod compiles for SHVDN Enhanced
- Optional handling-aware tuning of tilt and speed limits per vehicle class
- Saved battery state across game sessions
- More charger prop models and a map of charging stations

## Credits

Concept, game design, rules and in-game testing by **[martzloffeyden-hub](https://github.com/martzloffeyden-hub)**. Code, test benches and documentation written with **[Claude](https://www.anthropic.com/claude)** (Anthropic) in Claude Code, as an AI pair-programmer. Decisions that shaped this mod:

- Chose the concept: any land vehicle becomes an eVTOL, sized from its handling mass and model dimensions
- Decided the kit is unbreakable while the car keeps normal GTA damage ([World] KitIndestructible)
- Decided the battery is unlimited by default ([Technology] UnlimitedBattery) with real endurance available by switching it off
- Set PowerMultiplier = 3 as the default cheat for punchier flight with no added mass
- Required easy flying: assisted law with braking-curve flare, 40 deg tilt and no vortex ring state, kept only in manual
- Asked for maximum realism elsewhere: about 6 minutes of hover for a 1.5 t car without unlimited battery
- Set the rule that the player cannot be killed by the mod's hazards (PlayerShield)

Part of **[Los Santos Atelier](https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER)**, an ecosystem of GTA V mods built by one player and Claude.

## Legal

Flying Car V is an independent, non-commercial fan project. It is not affiliated with or endorsed by Rockstar Games or Take-Two Interactive. *Grand Theft Auto* and *GTA V* are trademarks of Take-Two Interactive. This repository contains no game files; the mod uses the game you own at runtime. Code is released under the [MIT License](LICENSE).
