// Flying Car V: turns any land vehicle into an eVTOL (4 ducted coaxial pods on deployable arms,
// high-voltage battery, fly-by-wire controls, ballistic parachute).
// The game keeps gravity, collisions and wheel contact; aerodynamics, thrust and inertia in flight
// come from the AeroRules model (the game's own drag is cancelled as long as nothing touches the vehicle).
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using GTA.Chrono;
using GTA.Input;
using Screen = GTA.UI.Screen;

namespace VoitureVolante
{
    internal sealed class Kit
    {
        public Vehicle Veh;
        public KitSpec Spec;
        public Airframe Air;
        public int Phase;              // 0 deploying, 1 ready, 2 folding
        public float PhaseT, Deploy;   // Deploy: 0 arms folded .. 1 deployed
        public readonly Prop[] Rotors = new Prop[4];
        public readonly float[] Spin = new float[4];
        public Prop Chute;
        public float ChuteGroundT;
        public Vector3 VSet, WSet;
        public bool HaveSet, WasAir;
        public float MinZ, MaxZ, Agl = 99f, GroundIdleT, LastAirT, LastVz;
        public readonly float[] PodAgl = { 99f, 99f, 99f, 99f };
        public int Ray, Occupants;
        public bool Charging, OverWater;
        public float ChargeW, ChargeCost;
        public float ResSum, ResMax, LastBody;
        public bool WasPersistent;
        public int ResN, ResCut;
    }

    public sealed partial class VoitureVolanteScript : Script
    {
        private const string IniPath = @"scripts\VoitureVolante.ini", LogPath = @"scripts\VoitureVolante.log";
        private const float G = Atmo.G;
        private static readonly Model[] Pumps =
        {
            "prop_gas_pump_1a", "prop_gas_pump_1b", "prop_gas_pump_1c", "prop_gas_pump_1d",
            "prop_gas_pump_old2", "prop_gas_pump_old3", "prop_vintage_pump"
        };

        private readonly KitConfig cfg = new KitConfig();
        private Keys keyKit = Keys.Control | Keys.Alt | Keys.V, keyMode = Keys.Control | Keys.Alt | Keys.F, keyChute = Keys.Control | Keys.Alt | Keys.X;
        private Keys keyClimb = Keys.ShiftKey, keyDescend = Keys.ControlKey;
        private bool showHud = true, showRotors = true, navLights = true, dust = true, washPeds = true, autoChute = true;
        private bool shieldOn = true, manualDefault, invertPad, rumble = true, indestructible = true, padCombos = true, unlimited = true;
        private float powerMult = 3f;
        private float chargerKw = 350f, pricePerKwh = 0.48f;
        private string[] rotorModels = { "prop_air_propeller01", "prop_ld_fan_01", "prop_fan_01" };

        private Kit kit;
        private readonly Dictionary<int, float[]> memory = new Dictionary<int, float[]>();  // charge/temperature per vehicle
        private Pilot pilot;
        private float now, lastTod = -1f, lastLogAt, lastErrAt, slowT, chargeScanT;
        private bool published;

        public VoitureVolanteScript()
        {
            Interval = 0;
            ReadConfig();
            Tick += OnTick;
            KeyDown += OnKeyDown;
            Aborted += OnAborted;
            Log("Started. Kit " + keyKit + ", mode " + keyMode + ", parachute " + keyChute);
        }

        // ================================================================== configuration
        private void ReadConfig()
        {
            try
            {
                ScriptSettings c = ScriptSettings.Load(IniPath);
                keyKit = ReadKeys(c, "Keys", "Kit", keyKit);
                keyMode = ReadKeys(c, "Keys", "Mode", keyMode);
                keyChute = ReadKeys(c, "Keys", "Parachute", keyChute);
                keyClimb = ReadKeys(c, "Keys", "Climb", keyClimb);
                keyDescend = ReadKeys(c, "Keys", "Descend", keyDescend);
                invertPad = c.GetValue("Keys", "InvertPadVertical", false);
                manualDefault = c.GetValue("Flight", "StartInManual", false);
                cfg.MaxSpeed = Atmo.Clamp(c.GetValue("Flight", "MaxSpeedKmh", 130f), 30f, 400f) / 3.6f;
                cfg.MaxClimb = Atmo.Clamp(c.GetValue("Flight", "MaxClimb", 6f), 1f, 20f);
                cfg.MaxDescent = Atmo.Clamp(c.GetValue("Flight", "MaxDescent", 15f), 1f, 40f);
                cfg.TiltAssisted = Atmo.Clamp(c.GetValue("Flight", "MaxTiltAssisted", 40f), 5f, 60f);
                cfg.TiltManual = Atmo.Clamp(c.GetValue("Flight", "MaxTiltManual", 35f), 5f, 60f);
                cfg.YawRate = Atmo.Clamp(c.GetValue("Flight", "MaxYawRate", 90f), 5f, 180f);
                autoChute = c.GetValue("Flight", "AutoParachute", true);
                cfg.CellWhKg = Atmo.Clamp(c.GetValue("Technology", "CellWhKg", 240f), 100f, 1000f);
                cfg.BatteryShare = Atmo.Clamp(c.GetValue("Technology", "BatteryShare", 0.30f), 0.10f, 0.50f);
                cfg.MotorKwPerKg = Atmo.Clamp(c.GetValue("Technology", "MotorKwPerKg", 9f), 2f, 30f);
                cfg.ThrustToWeight = Atmo.Clamp(c.GetValue("Technology", "ThrustToWeight", 1.6f), 1.2f, 3f);
                cfg.DiskPerFootprint = Atmo.Clamp(c.GetValue("Technology", "RotorAreaPerFootprint", 1.5f), 0.5f, 4f);
                cfg.FigureOfMerit = Atmo.Clamp(c.GetValue("Technology", "FigureOfMerit", 0.70f), 0.4f, 0.85f);
                cfg.ChuteDescent = Atmo.Clamp(c.GetValue("Technology", "ParachuteDescent", 7.5f), 4f, 12f);
                chargerKw = Atmo.Clamp(c.GetValue("Charging", "ChargerKw", 350f), 7f, 1000f);
                pricePerKwh = Atmo.Clamp(c.GetValue("Charging", "PricePerKwh", 0.48f), 0f, 5f);
                showHud = c.GetValue("Display", "Hud", true);
                showRotors = c.GetValue("Display", "Rotors", true);
                navLights = c.GetValue("Display", "NavigationLights", true);
                dust = c.GetValue("Display", "Downwash", true);
                rumble = c.GetValue("Display", "PadRumble", true);
                washPeds = c.GetValue("World", "DownwashPushesPeds", true);
                shieldOn = c.GetValue("World", "PlayerShield", true);
                indestructible = c.GetValue("World", "KitIndestructible", true);
                unlimited = c.GetValue("Technology", "UnlimitedBattery", true);
                powerMult = Atmo.Clamp(c.GetValue("Technology", "PowerMultiplier", 3f), 1f, 10f);
                cfg.MaxClimb *= powerMult;                       // the ASSISTED law uses the power surplus
                cfg.MaxSpeed *= (float)Math.Sqrt(powerMult);
                cfg.SpoolUp /= (float)Math.Sqrt(powerMult);      // more motor torque: rotors change speed faster
                cfg.SpoolDown /= (float)Math.Sqrt(powerMult);
                padCombos = c.GetValue("Keys", "PadCombos", true);
                string models = c.GetValue("Display", "RotorModels", string.Join(",", rotorModels));
                rotorModels = models.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            }
            catch (Exception e) { Log("INI unreadable, using defaults: " + e.Message); }
        }

        private Keys ReadKeys(ScriptSettings c, string section, string name, Keys fallback)
        {
            string raw = c.GetValue(section, name, "");
            if (string.IsNullOrEmpty(raw)) return fallback;
            try { return (Keys)Enum.Parse(typeof(Keys), raw.Replace("+", ",").Replace("Ctrl", "Control"), true); }
            catch { Log("Invalid key " + name + " = " + raw); return fallback; }
        }

        // ================================================================== keys
        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                if (e.KeyData == keyKit) ToggleKit();
                else if (e.KeyData == keyMode) ToggleMode();
                else if (e.KeyData == keyChute) ManualChute();
            }
            catch (Exception ex) { Log("KEY " + ex); }
        }

        private void ToggleMode()
        {
            if (kit == null || kit.Phase != 1) return;
            kit.Air.Fc.Manual = !kit.Air.Fc.Manual;
            kit.Air.Fc.Reset();
            Screen.ShowSubtitle(kit.Air.Fc.Manual
                ? "~o~MANUAL law~s~: direct attitude and collective, no envelope protection."
                : "~g~ASSISTED law~s~: commanded speed, position and altitude hold, protections.", 4000);
            Beep(false);
        }

        private void ManualChute()
        {
            if (kit == null || kit.Phase != 1 || kit.Air.ChuteOut) return;
            if (!kit.Veh.IsInAir) { Screen.ShowSubtitle("Parachute: useless on the ground.", 2000); return; }
            FireChute("pilot command");
        }

        private static bool Eligible(Vehicle v)
        {
            return !(v.IsAircraft || v.IsHelicopter || v.IsPlane || v.IsBlimp || v.IsTrain || v.IsBoat || v.IsSubmarine || v.IsTrailer);
        }

        private void ToggleKit()
        {
            Ped me = Game.Player.Character;
            Vehicle v = me.CurrentVehicle;
            if (v == null || !v.Exists() || !SameEntity(v.Driver, me)) { Screen.ShowSubtitle("Get into a vehicle to install the kit.", 3000); return; }
            if (kit != null && kit.Veh.Handle == v.Handle)
            {
                if (kit.Phase == 2) return;
                if (v.IsInAir || kit.Air.TotalThrust > 0.2f * kit.Spec.Weight) { Screen.ShowSubtitle("Cannot fold in flight: land first.", 3000); return; }
                kit.Phase = 2;
                kit.PhaseT = 0f;
                kit.Air.Armed = false;
                Screen.ShowSubtitle("Stopping rotors and folding arms...", 3000);
                Beep(false);
                return;
            }
            if (!Eligible(v)) { Screen.ShowSubtitle("This vehicle already flies or does not drive: kit not compatible.", 3000); return; }
            if (v.Speed > 1.5f) { Screen.ShowSubtitle("Stop to unfold the arms (mechanical lock).", 3000); return; }
            if (kit != null) RemoveKit("other vehicle converted");

            Vector3 mn, mx;
            v.Model.GetDimensions(out mn, out mx);
            float carKg = 1500f;
            try { HandlingData hd = v.HandlingData; if (hd != null && hd.IsValid && hd.Mass > 30f) carKg = hd.Mass; }
            catch (Exception e) { Log("Mass unreadable: " + e.Message); }
            int occ = OccupantCount(v);
            KitSpec spec = Sizing.Size(cfg, carKg, occ * 80f, mx.Y - mn.Y, mx.X - mn.X, mx.Z - mn.Z);
            LogSheet(v, spec, occ);
            if (!spec.Feasible) { Screen.ShowSubtitle("~r~Conversion impossible~s~: " + spec.Why + ".", 5000); return; }
            spec.Boost(powerMult);
            if (powerMult > 1.001f) Log(string.Format("CHEAT power x{0:0.0}: max thrust {1:0} kN (thrust/weight {2:0.00})", powerMult, 4f * spec.TmaxPod / 1000f, 4f * spec.TmaxPod / spec.Weight));

            kit = new Kit { Veh = v, Spec = spec, MinZ = mn.Z, MaxZ = mx.Z, Occupants = occ, WasPersistent = v.IsPersistent, LastBody = v.BodyHealth };
            kit.Air = new Airframe(spec, cfg, AmbientC(v.Position.Z), v.Handle);
            kit.Air.Fc.Manual = manualDefault;
            float[] m;
            if (memory.TryGetValue(v.Handle, out m)) { kit.Air.Batt.Soc = m[0]; kit.Air.Batt.TempC = m[1]; }
            v.IsPersistent = true;
            kit.Air.NoWear = indestructible;
            kit.Air.InfiniteEnergy = unlimited;
            CreateRotors(kit);
            Screen.ShowSubtitle(string.Format("Unfolding arms... {0:0} kg, {1:0} kWh, ~{2:0.0} min of hover.",
                spec.MassKg, spec.BatteryWh / 1000f, spec.EnduranceMin), 5000);
            Beep(false);
        }

        private static int OccupantCount(Vehicle v)
        {
            int n = 0;
            Ped[] all = v.Occupants;
            for (int i = 0; i < all.Length; i++) if (all[i] != null && all[i].Exists()) n++;
            return Math.Max(1, n);
        }

        private void RemoveKit(string why)
        {
            if (kit == null) return;
            Kit k = kit;
            kit = null;
            try
            {
                if (k.Air != null) memory[k.Veh.Handle] = new[] { k.Air.Batt.Soc, k.Air.Batt.TempC };
                for (int i = 0; i < 4; i++) if (k.Rotors[i] != null && k.Rotors[i].Exists()) k.Rotors[i].Delete();
                if (k.Chute != null && k.Chute.Exists()) k.Chute.Delete();
                Shield(null, false);
                if (k.Veh.Exists() && !k.WasPersistent) k.Veh.IsPersistent = false;  // personal / mission vehicle: left as is
            }
            catch (Exception e) { Log("Cleanup: " + e.Message); }
            Publish(false);
            Log("Kit removed (" + why + ")");
        }

        // ================================================================== loop
        private void OnTick(object sender, EventArgs e)
        {
            try { PadCombos(); Frame(); }
            catch (Exception ex)
            {
                if (now - lastErrAt > 5f) { lastErrAt = now; Log("ERROR " + ex); }
            }
        }

        private void Frame()
        {
            float dt = Atmo.Clamp(Game.LastFrameTime, 0f, 0.1f);
            now += dt;
            if (kit == null) { Publish(false); return; }
            Vehicle v = kit.Veh;
            if (!v.Exists() || v.IsDead) { RemoveKit("vehicle destroyed or gone"); return; }
            if (Game.IsPaused || dt <= 0f) return;
            Ped me = Game.Player.Character;
            bool inside = me.Exists() && me.IsInVehicle(v);
            bool driving = inside && SameEntity(v.Driver, me);

            if (kit.Phase == 0)
            {
                kit.PhaseT += dt;
                kit.Deploy = Math.Min(1f, kit.PhaseT / 5f);
                if (kit.Deploy >= 1f)
                {
                    kit.Phase = 1;
                    Screen.ShowSubtitle("Arms locked. ~b~" + KeyName(keyClimb) + "~s~ (or left stick up): arm and take off.", 6000);
                    Beep(false);
                }
            }
            else if (kit.Phase == 2)
            {
                kit.PhaseT += dt;
                kit.Deploy = Math.Max(0f, 1f - kit.PhaseT / 5f);
                if (kit.Deploy <= 0f) { RemoveKit("arms folded"); Screen.ShowSubtitle("Kit folded: the vehicle is road-going again.", 3000); return; }
            }

            pilot = ReadPilot(driving, v);
            if (kit.Phase == 1) Arming(v, dt);
            Physics(v, dt);
            Sense(v);
            if (now - slowT > 0.25f) { slowT = now; Damage(v); Payload(v); Charging(v); }
            ChargingTick(dt);
            Visuals(v, dt, inside);
            Alerts(v, inside, dt);
            Shield(inside ? me : null, inside && (v.IsInAir || kit.Air.ChuteOut || now - kit.LastAirT < 3f));
            if (inside && showHud) Hud(v);
            Publish(v.IsInAir && kit.Phase == 1);
            if (now - lastLogAt > 5f && (v.IsInAir || kit.Air.ChuteOut)) { lastLogAt = now; LogFlight(v); }
        }

        // Arming: a climb intent is required; on the ground with no input for 4 s, the rotors stop.
        private void Arming(Vehicle v, float dt)
        {
            Airframe a = kit.Air;
            if (a.ChuteOut) return;
            if (!a.Armed)
            {
                if (pilot.Present && pilot.Vert > 0.3f && !kit.Charging)
                {
                    if (a.Batt.MaxPowerW() < 0.5f * a.S.HoverElecW) { Screen.ShowSubtitle("~r~Battery too low~s~ to take off.", 3000); return; }
                    a.Armed = true;
                    a.Fc.Reset();
                    Screen.ShowSubtitle("~g~Rotors armed.~s~", 2000);
                    Beep(false);
                }
                return;
            }
            bool ground = !v.IsInAir;
            if (ground && a.Fc.Law == "GROUND" && (!pilot.Present || pilot.Vert <= 0.05f)) kit.GroundIdleT += dt;
            else kit.GroundIdleT = 0f;
            if (kit.GroundIdleT > 4f) { a.Armed = false; kit.GroundIdleT = 0f; Screen.ShowSubtitle("Rotors off (on ground).", 2000); }
        }

        // ================================================================== pilot controls
        private Pilot ReadPilot(bool driving, Vehicle v)
        {
            Pilot p = new Pilot();
            if (!driving || kit.Phase != 1) return p;
            p.Present = true;
            bool air = v.IsInAir;
            if (air || kit.Air.Armed)
            {
                // the game's "in the air" control of cars would spin the body: these are our flight controls
                Off(ControlAction.VehicleMoveLeftRight);
                Off(ControlAction.VehicleMoveUpDown);
                Off(ControlAction.VehicleMoveUpOnly);
                Off(ControlAction.VehicleMoveDownOnly);
            }
            if (air)
            {
                Off(ControlAction.VehicleAccelerate);
                Off(ControlAction.VehicleBrake);
                Off(ControlAction.VehicleHandbrake);
            }
            p.Fwd = Atmo.Clamp(In(ControlAction.VehicleAccelerate) - In(ControlAction.VehicleBrake), -1f, 1f);
            p.Turn = Atmo.Clamp(In(ControlAction.VehicleMoveLeftRight), -1f, 1f);
            float up = Math.Abs(In(ControlAction.VehicleMoveUpOnly));
            float down = Math.Abs(In(ControlAction.VehicleMoveDownOnly));
            if (invertPad) { float t = up; up = down; down = t; }
            bool alt = Game.IsKeyPressed(Keys.Menu);   // Ctrl+Alt+... = shortcut, not a descent
            if (Game.IsKeyPressed(keyClimb)) up = 1f;
            if (Game.IsKeyPressed(keyDescend) && !alt) down = 1f;
            else if (alt && keyDescend == Keys.ControlKey) down = 0f;
            p.Vert = Atmo.Clamp(up - down, -1f, 1f);
            return p;
        }

        private static void Off(ControlAction a) { Controls.DisableControlActionThisFrame(ControlType.PlayerControl, a, false); }
        private static float In(ControlAction a) { return Controls.GetDisabledControlNormal(ControlType.PlayerControl, a); }

        // ================================================================== physics
        private void Physics(Vehicle v, float dt)
        {
            Airframe a = kit.Air;
            Vector3 vel = v.Velocity, wGame = v.WorldRotationVelocity;
            bool air = v.IsInAir, hit = v.HasCollided;
            Vector3 vBase = vel, wBase = wGame;
            if (kit.HaveSet && air && !hit)
            {
                // Difference between what we imposed (+ game gravity) and the velocity read back: game drag or impact.
                Vector3 pred = kit.VSet + new Vector3(0f, 0f, -G * dt);
                float res = (vel - pred).Length();
                kit.ResSum += res;
                kit.ResN++;
                if (res > kit.ResMax) kit.ResMax = res;
                if (res < 1.0f) vBase = pred; else kit.ResCut++;
                if ((wGame - kit.WSet).Length() < 0.8f) wBase = kit.WSet;
            }
            if (air) { kit.WasAir = true; kit.LastAirT = now; kit.LastVz = vel.Z; }
            else if (kit.WasAir)
            {
                kit.WasAir = false;
                HardLanding(-kit.LastVz);
            }

            Basis b = new Basis(ToV3(v.RightVector), ToV3(v.ForwardVector), ToV3(v.UpVector));
            Vector3 pos = v.Position;
            float seaC = SeaTempC();
            State st = new State
            {
                B = b, Pos = ToV3(pos), Omega = ToV3(wBase), Wind = ToV3(World.WindDirection.Normalized * World.WindSpeed),
                Agl = kit.Agl, PodAgl = kit.PodAgl, OnGround = !air,
                Rho = Atmo.Density(pos.Z, seaC), AirC = Atmo.AirTempC(pos.Z, seaC)
            };
            int n = Math.Max(1, (int)Math.Ceiling(dt / 0.02f));
            float h = dt / n;
            V3 vv = ToV3(vBase), dv = V3.Zero, wb = b.ToBody(ToV3(wBase));
            for (int i = 0; i < n; i++)
            {
                st.Vel = vv + dv + new V3(0f, 0f, -G * h * i);
                st.Omega = b.ToWorld(wb);
                V3 f, t;
                a.Step(ref st, pilot, h, out f, out t);
                dv = dv + f * (h / a.S.MassKg);
                wb = wb + a.AngularAccel(t, wb) * h;
            }
            if (!string.IsNullOrEmpty(a.Event)) { Log("FAILURE " + a.Event); Screen.ShowSubtitle("~r~" + a.Event + "~s~", 4000); }

            bool drive = air || a.ChuteOut || a.TotalThrust > 0.03f * a.S.Weight;
            if (!drive || !dv.Finite() || !wb.Finite()) { kit.HaveSet = false; return; }
            Vector3 vSet = vBase + ToVector(dv);
            Vector3 wSet = air ? ToVector(b.ToWorld(wb)) : wGame + ToVector(b.ToWorld(wb) - ToV3(wBase));
            v.Velocity = vSet;
            v.WorldRotationVelocity = wSet;
            kit.VSet = vSet;
            kit.WSet = wSet;
            kit.HaveSet = true;
        }

        private void HardLanding(float vz)
        {
            if (vz < 4f) return;
            float hit = kit.Air.NoWear || vz < 6f ? 0f : vz < 9f ? 0.3f : 0.65f;   // unbreakable kit: arms intact
            string msg = string.Format("Landing {0}: {1:0.0} m/s", vz < 6f ? "firm" : "HARD", vz);
            if (hit > 0f) for (int i = 0; i < 4; i++) kit.Air.R[i].Health = Math.Max(0f, kit.Air.R[i].Health - hit);
            Screen.ShowSubtitle((hit > 0f ? "~r~" : "~o~") + msg + (hit > 0f ? " - arms damaged~s~" : "~s~"), 4000);
            Log(msg);
        }

        // Height above ground (or water) under the body and under each rotor: one ray per frame, round robin.
        private void Sense(Vehicle v)
        {
            int i = kit.Ray++ % 5;
            Vector3 from = i == 4 ? v.Position : v.GetOffsetPosition(new Vector3(kit.Spec.Pod[i].X, kit.Spec.Pod[i].Y, kit.MaxZ + 0.1f));
            float range = i == 4 ? 400f : 60f;
            // under a rotor, the ray starts from the visual propeller: no objects, otherwise it would hit itself
            IntersectFlags what = i == 4 ? IntersectFlags.Map | IntersectFlags.Objects | IntersectFlags.Vehicles : IntersectFlags.Map | IntersectFlags.Vehicles;
            RaycastResult r = World.Raycast(from, from + new Vector3(0f, 0f, -range), what, v);
            float ground = r.DidHit ? r.HitPosition.Z : from.Z - range;
            OutputArgument wh = new OutputArgument();
            bool water = Function.Call<bool>(Hash.GET_WATER_HEIGHT_NO_WAVES, from.X, from.Y, from.Z, wh);
            float wz = water ? wh.GetResult<float>() : float.MinValue;
            if (water && wz > ground) ground = wz;
            if (i == 4) { kit.Agl = Math.Max(0f, v.Position.Z + kit.MinZ - ground); kit.OverWater = water && wz >= ground - 0.01f; }
            else kit.PodAgl[i] = Math.Max(0.05f, from.Z - ground);
        }

        // Body deformation at each arm location -> rotor damaged or torn off; repair = new.
        private void Damage(Vehicle v)
        {
            Airframe a = kit.Air;
            if (a.NoWear) return;   // unbreakable kit: the body deforms, the arms and rotors stay intact
            // repair (garage, Pay'n'Spray) = the body becomes new although it was not
            bool repaired = v.BodyHealth >= 999f && v.EngineHealth >= 999f && kit.LastBody < 990f;
            kit.LastBody = v.BodyHealth;
            for (int i = 0; i < 4; i++)
            {
                Rotor r = a.R[i];
                if (repaired) { r.Health = 1f; if (r.Motors < 2) r.Motors = 2; if (r.MotorC > 120f) r.MotorC = 120f; continue; }
                V3 p = kit.Spec.Pod[i];
                float x = Atmo.Clamp(p.X, -kit.Spec.W * 0.5f, kit.Spec.W * 0.5f) * 0.95f, y = Atmo.Clamp(p.Y, -kit.Spec.L * 0.5f, kit.Spec.L * 0.5f) * 0.95f;
                Vector3 d = Function.Call<Vector3>(Hash.GET_VEHICLE_DEFORMATION_AT_POS, v.Handle, x, y, kit.MaxZ * 0.6f);
                float health = Atmo.Clamp(1f - Math.Max(0f, d.Length() - 0.08f) * 2.5f, 0f, 1f);
                if (health < r.Health - 0.02f)
                {
                    bool wasLost = r.Lost;
                    r.Health = health;
                    if (r.Lost && !wasLost) { Log("Pod " + (i + 1) + " torn off (deformation " + d.Length().ToString("0.00") + ")"); Screen.ShowSubtitle("~r~POD " + (i + 1) + " LOST~s~", 4000); }
                }
            }
        }

        // Passengers getting in / out: the mass changes (not the sizing).
        private void Payload(Vehicle v)
        {
            int occ = OccupantCount(v);
            if (occ == kit.Occupants) return;
            kit.Occupants = occ;
            kit.Spec.SetPayload(occ * 80f);
        }

        // ================================================================== gamepad (combos with L3, gamepad only)
        // L3 + R3: kit   |   L3 + RB: flight law   |   L3 + A: parachute
        private void PadCombos()
        {
            if (!padCombos || Function.Call<bool>(Hash.IS_USING_KEYBOARD_AND_MOUSE, 2)) return;
            if (Chord(ControlAction.VehicleHorn, ControlAction.VehicleLookBehind)) ToggleKit();
            else if (Chord(ControlAction.VehicleHorn, ControlAction.VehicleHandbrake)) ToggleMode();
            else if (Chord(ControlAction.VehicleHorn, ControlAction.VehicleDuck)) ManualChute();
        }

        private static bool Chord(ControlAction a, ControlAction b)
        {
            return Controls.IsDisabledControlPressed(ControlType.PlayerControl, a) && Controls.IsDisabledControlPressed(ControlType.PlayerControl, b)
                && (Controls.IsDisabledControlJustPressed(ControlType.PlayerControl, a) || Controls.IsDisabledControlJustPressed(ControlType.PlayerControl, b));
        }

        // ================================================================== charging (DC charger at gas stations)
        private void Charging(Vehicle v)
        {
            bool can = kit.Phase == 1 && !kit.Air.Armed && !v.IsInAir && v.Speed < 0.3f && kit.Air.Batt.Soc < 0.999f;
            if (can && now - chargeScanT > 1f)
            {
                chargeScanT = now;
                can = World.GetNearbyProps(v.Position, 8f, Pumps).Length > 0;
                if (can != kit.Charging)
                {
                    kit.Charging = can;
                    if (can) Screen.ShowSubtitle(string.Format("Fast charger plugged in: {0:0} kW max, {1:0.00} $/kWh.", chargerKw, pricePerKwh), 4000);
                    else EndCharge();
                }
            }
            else if (!can && kit.Charging) { kit.Charging = false; EndCharge(); }
        }

        private void EndCharge()
        {
            Log(string.Format("Charging finished at {0:0} %", kit.Air.Batt.Soc * 100f));
            kit.ChargeW = 0f;
        }

        private void ChargingTick(float dt)
        {
            float tod = (float)GameClock.TimeOfDay.SecondsFromMidnight;
            float game = lastTod < 0f ? 0f : tod - lastTod;
            if (game < 0f) game += 86400f;
            if (game > 600f) game = 0f;   // clock jump (sleep, mission): ignored
            lastTod = tod;
            if (kit == null || !kit.Charging || game <= 0f) return;
            Battery bt = kit.Air.Batt;
            kit.ChargeW = bt.ChargeW(chargerKw * 1000f);
            bt.Charge(kit.ChargeW, game, AmbientC(kit.Veh.Position.Z));
            kit.ChargeCost += kit.ChargeW * game / 3.6e6f * pricePerKwh;
            if (kit.ChargeCost >= 1f)
            {
                int pay = (int)kit.ChargeCost;
                if (Game.Player.Money < pay) { kit.Charging = false; Screen.ShowSubtitle("~r~Payment declined~s~: charging interrupted.", 3000); EndCharge(); return; }
                Game.Player.Money -= pay;
                kit.ChargeCost -= pay;
            }
        }

        // ================================================================== parachute
        private void FireChute(string why)
        {
            kit.Air.DeployChute();
            Log("PARACHUTE (" + why + ") at " + kit.Agl.ToString("0") + " m above ground, " + kit.Veh.Velocity.Z.ToString("0.0") + " m/s");
            Screen.ShowSubtitle("~r~BALLISTIC PARACHUTE~s~: rotors cut, extraction rocket.", 5000);
            Beep(true);
            try
            {
                Model m = new Model("p_cargo_chute_s");
                if (m.IsInCdImage && m.Request(1000))
                {
                    kit.Chute = Prop.Create(m, kit.Veh.Position + new Vector3(0f, 0f, 6f), false, false);
                    if (kit.Chute != null) kit.Chute.AttachTo(kit.Veh, new Vector3(0f, 0f, kit.MaxZ + 1.2f), Vector3.Zero);
                    m.MarkAsNoLongerNeeded();
                }
            }
            catch (Exception e) { Log("Canopy: " + e.Message); }
        }

        // ================================================================== utilities
        private float SeaTempC()
        {
            string w = World.Weather.ToString();
            float off = w == "ExtraSunny" ? 2f : w == "Raining" || w == "ThunderStorm" || w == "Clearing" ? -3f : w == "Foggy" ? -2f
                : w == "Snowing" || w == "Blizzard" || w == "Snowlight" || w == "Christmas" ? -14f : 0f;
            return Atmo.SeaTempC(GameClock.TimeOfDay.SecondsFromMidnight / 3600f, off);
        }

        private float AmbientC(float z) { return Atmo.AirTempC(z, SeaTempC()); }

        private static bool SameEntity(Entity a, Entity b) { return a != null && b != null && a.Exists() && b.Exists() && a.Handle == b.Handle; }
        private static V3 ToV3(Vector3 v) { return new V3(v.X, v.Y, v.Z); }
        private static Vector3 ToVector(V3 v) { return new Vector3(v.X, v.Y, v.Z); }

        private static string KeyName(Keys k) { return k == Keys.ShiftKey ? "Shift" : k == Keys.ControlKey ? "Ctrl" : k.ToString(); }

        private static void Beep(bool warning)
        {
            Audio.PlaySoundFrontendAndForget(warning ? "CHECKPOINT_MISSED" : "TIMER_STOP", "HUD_MINI_GAME_SOUNDSET", false);
        }

        private void Publish(bool airborne)
        {
            if (airborne == published) return;
            published = airborne;
            try { AppDomain.CurrentDomain.SetData("VoitureVolante.Airborne", airborne); } catch { }
        }

        private void OnAborted(object sender, EventArgs e)
        {
            try { GameplayCamera.StopShaking(); } catch { }
            RemoveKit("script stopped");
        }

        private void LogSheet(Vehicle v, KitSpec s, int occ)
        {
            Log(string.Format(
                "SHEET {0}: vehicle {1:0} kg + {2} occupant(s), {3:0.00}x{4:0.00}x{5:0.00} m -> MTOW {6:0} kg (structure {7:0}, motors {8:0}, battery {9:0}, parachute {10:0}) ; " +
                "4 coaxial pods D={11:0.00} m, {12:0} rpm max, max thrust {13:0} kN ; battery {14:0} kWh {15:0} V ({16:0} Ah, {17:0.000} ohm) ; " +
                "hover {18:0} kW, endurance {19:0.0} min ; {20}",
                v.DisplayName, s.CarKg, occ, s.L, s.W, s.H, s.MassKg, s.StructKg, s.MotorKg, s.BatteryKg, s.ChuteKg,
                2f * s.RotorR, s.MaxRpm, 4f * s.TmaxPod / 1000f, s.BatteryWh / 1000f, s.PackSeries * 3.6f, s.PackAh, s.PackOhm,
                s.HoverElecW / 1000f, s.EnduranceMin, s.Feasible ? "FEASIBLE" : "INFEASIBLE: " + s.Why));
        }

        private void LogFlight(Vehicle v)
        {
            Airframe a = kit.Air;
            Log(string.Format("FLIGHT {0} agl={1:0} m z={2:0} vs={3:0.0} air={4:0} km/h thrust={5:0}% P={6:0} kW soc={7:0.0}% batt={8:0}C mot={9:0}C rho={10:0.000} ge={11:0.00} vrs={12:0.00} err avg={13:0.000} max={14:0.00} cut={15}/{16}",
                a.Fc.Law, kit.Agl, v.Position.Z, v.Velocity.Z, a.Airspeed * 3.6f, 100f * a.TotalThrust / a.S.Weight, a.ElecW / 1000f,
                a.Batt.Soc * 100f, a.Batt.TempC, MaxMotorC(), Atmo.Density(v.Position.Z, SeaTempC()), a.GeMax, a.VrsMax,
                kit.ResN > 0 ? kit.ResSum / kit.ResN : 0f, kit.ResMax, kit.ResCut, kit.ResN));
            kit.ResSum = 0f; kit.ResN = 0; kit.ResCut = 0; kit.ResMax = 0f;
        }

        private float MaxMotorC()
        {
            float m = 0f;
            for (int i = 0; i < 4; i++) m = Math.Max(m, kit.Air.R[i].MotorC);
            return m;
        }

        private static void Log(string line)
        {
            try { File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + line + Environment.NewLine); }
            catch { }
        }
    }
}
