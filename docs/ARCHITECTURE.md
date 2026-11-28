# Flying Car V - architecture

## Problem

GTA V has flying vehicles, but no way to take a car you already drive and make it fly in a way that
feels like a real machine. Flying Car V turns any land vehicle into an electric vertical take-off and
landing craft (eVTOL). The kit is not a fixed power-up: it is **sized per vehicle** from the handling
mass and the model dimensions, so a motorcycle gets a light kit, a sedan a ~3.4 t craft and a bus a
heavy one (or a refusal, if the maths cannot close). The player experience is "easy to fly, honest
about energy": an assisted flight law makes it controllable on a keyboard or pad, while the numbers
(mass, hover power, endurance) come from the real physics of a 2026 battery-electric aircraft.

Everything physical lives in `src/AeroRules.cs`, which has no reference to GTA or SHVDN and is
compiled twice: into the script DLL and into the test bench `tests/AeroTests.cs`.

## Files

| File | Role |
| --- | --- |
| `src/AeroRules.cs` | Pure physics: `V3`/`Basis` math, `Atmo`, `KitConfig`, `KitSpec`, `Sizing`, `Rotor`, `Battery`, `Turbulence`, `FlightComputer`, `Airframe`. |
| `src/FlyingCar.cs` | `VoitureVolanteScript`: config, kit lifecycle (deploy / fold), pilot input, the per-frame physics bridge, ground sensing, damage, charging, parachute, log. |
| `src/FlyingCarView.cs` | Same partial class: visible rotors, navigation lights, downwash, vibration, alerts, TAWS / traffic / airspace advisories, player shield, HUD. |
| `tests/AeroTests.cs` | Off-game bench: sizing, battery, mixer, then a 6-DOF simulation of the flight laws. |
| `VoitureVolante.ini` | Default configuration (keys, flight limits, technology, charging, display, world). |

The assembly name (`VoitureVolante`), the namespace, the script class (`VoitureVolanteScript`), the
INI name and the interop key are kept from the original project.

## Main loop

`VoitureVolanteScript` runs with `Interval = 0` and does all its work in `OnTick -> Frame()`:

1. `dt = Game.LastFrameTime` clamped to 0.1 s. Nothing happens without a kit, while paused or while the
   vehicle has been destroyed (`RemoveKit`).
2. Deploy / fold animation (`Phase` 0 deploying, 1 ready, 2 folding, 5 s each way, `Deploy` 0..1).
3. `ReadPilot` turns game controls into a `Pilot` struct (forward, turn, vertical, present).
4. `Arming`: rotors arm only on an intent to climb, and stop after 4 s idle on the ground.
5. `Physics`: one call into `Airframe.Step` per 20 ms sub-step, then the resulting velocity and rotation
   velocity are written to the vehicle.
6. `Sense`: one raycast per frame in round robin (body, then each of the four rotors) gives height above
   ground or water, used by ground effect, the flare and the alerts.
7. Every 0.25 s: `Damage`, `Payload` (occupant mass), `Charging` (pump scan within 8 m).
8. Visuals, alerts, shield, HUD, publication of the interop flag, and a flight log line every 5 s.

## Key design decisions and why

**The mod owns aerodynamics, thrust and inertia; the game keeps gravity, collisions and wheel contact.**
Every frame the script computes force and torque, integrates them into a velocity and an angular velocity,
and assigns `Vehicle.Velocity` and `Vehicle.WorldRotationVelocity`. The game's own drag would fight the
model, so the script remembers the velocity it imposed (`VSet`, `WSet`) and next frame compares it with the
velocity read back, minus game gravity. If the residual is below 1 m/s the model works from its own
prediction (the game's drag is cancelled); above that, something hit the vehicle and the real velocity is
used (`ResCut` counts these frames). This keeps crashes real while flight stays smooth.

**Sizing from real mass, not a fixed number.** `Sizing.Size` iterates the "mass spiral" (heavier craft needs
more rotor power, which needs heavier motors and a heavier battery) until it converges within 10 g, up to
300 iterations. Rotor disc area comes from `RotorAreaPerFootprint x length x width / 4` per pod; battery
mass is `BatteryShare` of the take-off mass; motor mass from `MotorKwPerKg`. Output is the mass budget,
inertia tensor, pack (voltage, Ah, resistance), cooling and drag areas. If the spiral diverges or endurance
is under 45 s the conversion is refused with a message. This is why a 1.5 t car ends at about 3.4 t with
about 6 minutes of hover (checked by the bench), and why a 1.5 t car is not "just a car with propellers".

**Rotor physics, not a thrust constant.** Hover power uses momentum theory with a figure of merit;
translation, climb, vortex ring state and ground effect (Cheeseman-Bennett) modify thrust. Four ducted
coaxial pods (two motors each) are fault tolerant: a pod with one motor left carries 55 % of its share
(`Rotor.Share`), and `Airframe` redistributes thrust with a least-squares mixer under 0..max constraints.

**Battery as a model, not a bar.** Open-circuit voltage curve, internal resistance that grows when cold
and empty, I^2R heating, BMS derating above 55 C (never to zero in flight so you can still land),
and fast charging (constant power to 80 %, then taper). The pack is 216 cells in series.

**Two flight laws.** `FlightComputer.Command` implements:
- ASSISTED (default): the stick commands ground speed and vertical speed; neutral sticks capture position
  and altitude (`holdPos`, `holdAlt`). Descent is limited by a flare rule (`0.4 g` braking distance from
  the measured height) so a fast descent ends at about 0 m/s at touchdown. Tilt is capped (40 deg) and
  vortex ring state is not applied: the "easy to fly" requirement from the project owner. An integral
  term on vertical speed absorbs what the computer does not model (thrust loss in climb, ground effect).
- MANUAL: stick maps directly to attitude and collective, no protection, and vortex ring state is
  active. The attitude loop is a geometric controller on SO(3), shared by both laws.

**Unlimited battery and power multiplier are config, not hacks in the physics.** `UnlimitedBattery`
(default true) keeps the battery full and cold while voltage and current are still computed.
`PowerMultiplier` (default 3) calls `KitSpec.Boost` after sizing: motors, inverter, pack current and cooling
scale by k with no added mass, and the ASSISTED limits (`MaxClimb`, `MaxSpeed`, spool times) are scaled to
use the surplus. The bench checks both the x1 and x3 cases.

**Kit unbreakable, car not.** `KitIndestructible` sets `Airframe.NoWear`: arms, rotors and motors never
lose health, motors derate with heat instead of burning out, and hard landings do not damage the kit. The
vehicle body still deforms normally. With the option off, `Damage` reads
`GET_VEHICLE_DEFORMATION_AT_POS` at each arm position to damage or tear off a pod.

**Player shield.** While the player flies (and for 3 s after), `Shield` makes the player collision-,
fire- and explosion-proof and the car fire- and explosion-proof; the car remains deformable. This is the
project's "nothing can kill me" rule.

## Game-engine facts relied on

- `Vehicle.Velocity` and `WorldRotationVelocity` can be assigned each frame and are honoured by the physics.
- `Vehicle.IsInAir` is false while any wheel touches ground, which is what switches the law to `GROUND`.
- `HandlingData.Mass` is the source of the base mass (1500 kg fallback); `Model.GetDimensions` gives size.
- `World.WindDirection` / `WindSpeed` are treated as the wind at 10 m and scaled with a 1/7 power law.
- `World.Weather` offsets the sea-level temperature around a Los Angeles daily curve for air density.
- Raycasts with `IntersectFlags.Map | Objects | Vehicles` plus `GET_WATER_HEIGHT_NO_WAVES` for height.
- Gas station pump props (`prop_gas_pump_*`) near a stopped car define a charger.
- Rotor props (`prop_air_propeller01` and fallbacks) attached to the body, spun by attach rotation.
- `GET_VEHICLE_DEFORMATION_AT_POS` for damage; `Game.Player.Money` for paying kWh.
- SHVDN3 control actions `VehicleMoveUpOnly` / `DownOnly` are disabled in flight so the game's own
  in-air car rotation does not fight the flight computer.

## Interop

| Key | Type | Meaning |
| --- | --- | --- |
| `VoitureVolante.Airborne` | `bool` (published through `AppDomain.SetData`) | True while a kit is ready and the car is airborne. Published on change only. |

The mod reads no key from another mod.

## Test bench (`tests/AeroTests.cs`)

33 checks, run on every build, with no game involved. It proves: the sizing converges and the mass budget
closes for a sedan, bus and motorcycle; ISA density; battery peak power, voltage sag, discharge and heating
over 5 minutes, and zero power when empty; hover thrust equals weight; 30 s hover hold; position hold in
30 km/h wind with gusts; 128 km/h top speed in ASSISTED law with altitude held; coordinated turn direction;
climb and descent rates; take-off from the ground and a landing with 0 m/s at touchdown; 200 m fast descent
without crash (real and x3); yaw rate; MANUAL attitude; single-motor failure keeps flying; a lost pod falls;
the parachute stabilizes the descent near 7.5 m/s; vortex ring state appears in MANUAL only; empty battery
stops the rotors; ground effect only close to the ground; simulated endurance agrees with the sizing sheet;
and the x3 power mode.

It does not prove anything about the game: collision response, raycast behaviour, prop attachment, the
HUD and the feel of the controls are checked only by playing.

## Limitations

- The bench uses a flat ground at z = 0 and a rigid body; game collisions, slopes and water are not modelled.
- Velocity is overwritten each frame, so very large impacts depend on the 1 m/s residual test to be detected.
- Visual rotors depend on a stock prop model being found; if none is, rotors are invisible but physics work.
- The airspace, TAWS and traffic messages use approximate hard-coded Los Santos coordinates and are
  advisories only: nothing is enforced.
- Charging needs pump props near the car; stations that use other models will not be recognised.
- Built against SHVDN 3 (Legacy). A compile probe against SHVDN Enhanced fails on `GTA.Input` /
  `ControlAction`, so the Enhanced runtime is untested and the mod would need an input-API port.
