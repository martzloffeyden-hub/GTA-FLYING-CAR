// Flying Car V: visible rotors, navigation lights (red left, green right, white rear, anti-collision strobes,
// landing light), rotor downwash (dust / spray, pedestrians knocked over), vibrations, cockpit alerts,
// instruments and player shield (house rule: a mod's hazards do not kill the player).
using System;
using System.Collections.Generic;
using System.Drawing;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using GTA.Chrono;

namespace VoitureVolante
{
    public sealed partial class VoitureVolanteScript
    {
        private Model rotorModel;
        private bool rotorSearched;
        private Vector3 rotorBaseRot;
        private readonly ParticleEffectAsset core = new ParticleEffectAsset("core");
        private static readonly string[] DustFx = { "ent_amb_wind_litter_dust_dir", "ent_amb_dust_motes", "ent_amb_foundry_dust" };
        private static readonly string[] WaterFx = { "ent_amb_rapid_area_spray", "ent_amb_water_splash_wide", "ent_amb_rapid_dir_spray" };
        private int dustIdx, waterIdx;
        private float fxT, pedT, tawsT, trafficT, geoT, rumbleT;
        private bool shaking;
        private HashSet<string> latched = new HashSet<string>(), latchedNow = new HashSet<string>();
        private readonly List<string> alerts = new List<string>();
        private readonly List<bool> alertRed = new List<bool>();
        private string trafficMsg, geoMsg;
        private bool terrain;

        // ================================================================== visible rotors
        private void FindRotorModel()
        {
            rotorSearched = true;
            foreach (string name in rotorModels)
            {
                Model m = new Model(name.Trim());
                if (!m.IsInCdImage || !m.Request(1500)) continue;
                Vector3 mn, mx;
                m.GetDimensions(out mn, out mx);
                Vector3 size = mx - mn;
                // the thinnest axis is the rotation axis: it is laid vertical on the vehicle
                rotorBaseRot = size.Z <= size.X && size.Z <= size.Y ? Vector3.Zero : size.Y <= size.X ? new Vector3(90f, 0f, 0f) : new Vector3(0f, 90f, 0f);
                rotorModel = m;
                Log(string.Format("Visual rotors: {0} ({1:0.00} x {2:0.00} x {3:0.00} m)", name.Trim(), size.X, size.Y, size.Z));
                return;
            }
            Log("No rotor model available: rotors invisible");
        }

        private void CreateRotors(Kit k)
        {
            if (!showRotors) return;
            if (!rotorSearched) FindRotorModel();
            if (rotorModel == null) return;
            for (int i = 0; i < 4; i++)
            {
                Prop p = Prop.Create(rotorModel, k.Veh.Position + new Vector3(0f, 0f, 3f), false, false);
                if (p == null) continue;
                p.IsInvincible = true;
                k.Rotors[i] = p;
                k.Spin[i] = i * 37f;
            }
        }

        private Vector3 PodOffset(int i)
        {
            V3 p = kit.Spec.Pod[i];
            float e = kit.Deploy * kit.Deploy * (3f - 2f * kit.Deploy);   // arms: damped motion
            Vector3 folded = new Vector3(Math.Sign(p.X) * kit.Spec.W * 0.22f, p.Y * 0.55f, kit.MaxZ + 0.05f);
            Vector3 open = new Vector3(p.X, p.Y, kit.MaxZ + 0.1f);
            return folded + (open - folded) * e;
        }

        // ================================================================== per-frame rendering
        private void Visuals(Vehicle v, float dt, bool inside)
        {
            Airframe a = kit.Air;
            for (int i = 0; i < 4; i++)
            {
                Prop p = kit.Rotors[i];
                if (p == null || !p.Exists()) continue;
                Rotor r = a.R[i];
                if (r.Lost) { if (p.IsVisible) p.IsVisible = false; continue; }
                // beyond ~5 rev/s a camera sees frozen or strobing blades: we keep a readable scroll rate
                float rps = r.Rpm / 60f;
                float vis = rps < 5f ? rps : 4.6f + 0.4f * (float)Math.Sin(now * 3f + i);
                kit.Spin[i] = (kit.Spin[i] + (i == 0 || i == 3 ? 1f : -1f) * vis * 360f * dt) % 360f;
                p.AttachTo(v, PodOffset(i), rotorBaseRot + new Vector3(0f, 0f, kit.Spin[i]));
            }
            ChuteVisual(v, dt);
            if (kit.Phase != 1) return;
            float avgN = (a.R[0].N + a.R[1].N + a.R[2].N + a.R[3].N) / 4f;
            if (navLights && (avgN > 0.05f || v.IsInAir)) Lights(v);
            if (avgN > 0.1f) Downwash(v, dt);
            CameraAndPad(v, inside, avgN, dt);
        }

        private void Lights(Vehicle v)
        {
            float x = kit.Spec.Pod[1].X + kit.Spec.RotorR, z = kit.MaxZ + 0.15f;
            World.DrawLightWithRange(v.GetOffsetPosition(new Vector3(-x, 0f, z)), Color.Red, 2.5f, 5f);
            World.DrawLightWithRange(v.GetOffsetPosition(new Vector3(x, 0f, z)), Color.Lime, 2.5f, 5f);
            World.DrawLightWithRange(v.GetOffsetPosition(new Vector3(0f, -kit.Spec.L * 0.5f - 0.1f, z - 0.3f)), Color.White, 2f, 4f);
            float t = now % 1.2f;
            if (t < 0.05f || (t > 0.15f && t < 0.2f))   // double white anti-collision flash
            {
                World.DrawLightWithRange(v.GetOffsetPosition(new Vector3(-x, 0f, z)), Color.White, 8f, 30f);
                World.DrawLightWithRange(v.GetOffsetPosition(new Vector3(x, 0f, z)), Color.White, 8f, 30f);
            }
            if (now % 1f < 0.12f) World.DrawLightWithRange(v.GetOffsetPosition(new Vector3(0f, 0f, kit.MaxZ + 0.2f)), Color.Red, 5f, 15f);
            float hour = GameClock.TimeOfDay.SecondsFromMidnight / 3600f;
            if ((hour < 6.5f || hour > 19.5f) && v.IsInAir && kit.Agl < 150f)
            {
                Vector3 from = v.GetOffsetPosition(new Vector3(0f, kit.Spec.L * 0.45f, kit.MinZ + 0.1f));
                Vector3 dir = (v.ForwardVector * 0.35f - v.UpVector).Normalized;
                World.DrawSpotLight(from, dir, Color.FromArgb(255, 255, 250, 235), 180f, 12f, 0f, 22f, 40f);
            }
        }

        // Rotor downwash: ground speed is ~2 vh (Froude), it spreads over ~3 diameters and fades out around 4 D.
        private void Downwash(Vehicle v, float dt)
        {
            Airframe a = kit.Air;
            float d = 2f * kit.Spec.RotorR;
            float fade = Atmo.Clamp(1f - kit.Agl / (4f * d), 0f, 1f);
            if (fade <= 0f || a.TotalThrust < 0.3f * a.S.Weight) return;
            float vh = (a.R[0].Vh + a.R[1].Vh + a.R[2].Vh + a.R[3].Vh) / 4f;
            Vector3 ground = v.Position + new Vector3(0f, 0f, kit.MinZ - kit.Agl + 0.2f);
            if (dust && now - fxT > 0.15f)
            {
                fxT = now;
                if (!core.IsLoaded) core.Request();
                else
                {
                    float ang = (float)(now * 2.3 % (2 * Math.PI)), rad = d * (1.2f + (float)Math.Sin(now * 5f));
                    Vector3 at = ground + new Vector3((float)Math.Cos(ang) * rad, (float)Math.Sin(ang) * rad, 0f);
                    Vector3 rot = new Vector3(0f, 0f, ang * 57.3f + 90f);
                    string[] set = kit.OverWater ? WaterFx : DustFx;
                    int idx = kit.OverWater ? waterIdx : dustIdx;
                    if (idx < set.Length && !World.CreateParticleEffectNonLooped(core, set[idx], at, rot, 1f + 2f * fade))
                    {
                        Log("Downwash effect unavailable: core/" + set[idx]);
                        if (kit.OverWater) waterIdx++; else dustIdx++;
                    }
                }
            }
            if (washPeds && now - pedT > 0.3f)
            {
                pedT = now;
                Ped me = Game.Player.Character;
                foreach (Ped p in World.GetNearbyPeds(ground, 3f * d))
                {
                    if (p == null || !p.Exists() || p.IsDead || p.IsInVehicle() || SameEntity(p, me)) continue;
                    Vector3 off = p.Position - ground;
                    off.Z = 0f;
                    float dist = off.Length();
                    float u = 2f * vh * fade * Math.Min(1f, 2f * kit.Spec.RotorR / (dist + 0.5f));
                    if (u < 9f) continue;   // ~ 32 km/h of wind: a pedestrian can no longer stand
                    Function.Call(Hash.SET_PED_TO_RAGDOLL, p.Handle, 1200, 2000, 0, false, false, false);
                    p.ApplyForce(off.Normalized * Math.Min(u * 1.5f, 20f) + new Vector3(0f, 0f, 1f), Vector3.Zero, ForceType.ExternalImpulse);
                }
            }
        }

        private void CameraAndPad(Vehicle v, bool inside, float avgN, float dt)
        {
            Airframe a = kit.Air;
            if (!inside) { if (shaking) { GameplayCamera.StopShaking(); shaking = false; } return; }
            float worst = 1f;
            for (int i = 0; i < 4; i++) if (!a.R[i].Lost) worst = Math.Min(worst, a.R[i].Health);
            float amp = 0.04f * avgN + 0.8f * a.VrsMax + 0.5f * (1f - worst) + 0.02f * a.Turb.Gust.Length()
                + (a.Airspeed > cfg.MaxSpeed * 1.1f ? 0.3f : 0f);
            if (amp > 0.03f)
            {
                if (!shaking) { GameplayCamera.Shake(CameraShake.RoadVibration, amp); shaking = true; }
                else GameplayCamera.ShakeAmplitude = Math.Min(1.5f, amp);
            }
            else if (shaking) { GameplayCamera.StopShaking(); shaking = false; }
            if (rumble && avgN > 0.1f && now - rumbleT > 0.1f)
            {
                rumbleT = now;
                Function.Call(Hash.SET_CONTROL_SHAKE, 0, 110, (int)Atmo.Clamp(40f + 120f * avgN + 200f * a.VrsMax, 0f, 255f));
            }
        }

        private void ChuteVisual(Vehicle v, float dt)
        {
            if (kit.Chute == null || !kit.Chute.Exists()) return;
            if (!v.IsInAir && v.Speed < 1f) kit.ChuteGroundT += dt; else kit.ChuteGroundT = 0f;
            if (kit.ChuteGroundT > 3f)
            {
                kit.Chute.Detach();
                kit.Chute.MarkAsNoLongerNeeded();
                kit.Chute = null;
                Screen.ShowSubtitle("On the ground. Parachute spent: folds then redeploys the kit (" + keyKit + ") to load a new one.", 7000);
            }
        }

        // ================================================================== alerts
        private void Alerts(Vehicle v, bool inside, float dt)
        {
            alerts.Clear();
            alertRed.Clear();
            if (kit.Phase != 1) return;
            Airframe a = kit.Air;
            bool air = v.IsInAir;
            float soc = a.Batt.Soc;
            float vz = v.Velocity.Z;

            if (autoChute && air && !a.ChuteOut && kit.Agl > 25f)
            {
                bool lost = a.R[0].Lost || a.R[1].Lost || a.R[2].Lost || a.R[3].Lost;
                if (a.MaxThrust < 0.6f * a.S.Weight && vz < -6f) FireChute("not enough thrust");
                else if (lost && vz < -7f) FireChute("pod lost");
                else if (v.UpVector.Z < 0.2f && kit.Agl > 30f) FireChute("vehicle flipped");
            }

            if (a.ChuteOut) Add("PARACHUTE DEPLOYED", true);
            if (soc <= 0.001f) Add("BATTERY EMPTY", true);
            else if (soc < 0.10f) Add("BATTERY " + (soc * 100f).ToString("0") + " % - LAND NOW", true);
            else if (soc < 0.20f) Add("BATTERY RESERVE", false);
            if (a.Batt.TempC > 60f) Add("BATTERY " + a.Batt.TempC.ToString("0") + " C - POWER REDUCED", true);
            else if (a.Batt.TempC > 50f) Add("BATTERY HOT", false);
            for (int i = 0; i < 4; i++)
            {
                Rotor r = a.R[i];
                if (r.Lost) Add("POD " + (i + 1) + " OUT OF SERVICE", true);
                else if (r.Motors < 2) Add("MOTOR " + (i + 1) + " FAILED (coaxial only)", false);
                else if (r.Health < 0.7f) Add("ROTOR " + (i + 1) + " DAMAGED " + (r.Health * 100f).ToString("0") + " %", false);
                if (r.MotorC > 150f) Add("MOTOR " + (i + 1) + " " + r.MotorC.ToString("0") + " C", r.MotorC > 170f);
            }
            if (air && a.Armed && a.CmdThrust > 0.98f * a.MaxThrust) Add("MAXIMUM POWER", false);
            if (a.VrsMax > 0.3f) Add("VORTEX RING STATE - MOVE FORWARD", true);
            if (a.Airspeed > cfg.MaxSpeed * 1.15f) Add("OVERSPEED (VNE)", true);
            if (air && kit.Agl < 30f && vz < -6f && !a.ChuteOut) Add("SINK RATE", true);

            if (air && now - tawsT > 0.25f)
            {
                tawsT = now;
                Vector3 vel = v.Velocity;
                float sp = vel.Length();
                terrain = false;
                if (sp > 8f)
                {
                    float look = Math.Min(250f, sp * 6f);
                    RaycastResult r = World.Raycast(v.Position, v.Position + vel.Normalized * look, IntersectFlags.Map | IntersectFlags.Objects, v);
                    terrain = r.DidHit && (r.HitPosition - v.Position).Length() / sp < 6f;
                }
            }
            if (air && terrain) Add("TERRAIN - PULL UP", true);

            if (air && now - trafficT > 1f) { trafficT = now; trafficMsg = Traffic(v); }
            if (air && trafficMsg != null) Add(trafficMsg, true);
            if (now - geoT > 1f) { geoT = now; geoMsg = Geofence(v.Position); }
            if (air && geoMsg != null) Add(geoMsg, false);

            // an alert sounds only when it appears; the figures (%, distance, C) do not make it sound again
            latchedNow.Clear();
            for (int i = 0; i < alerts.Count; i++)
            {
                string key = NoDigits(alerts[i]);
                latchedNow.Add(key);
                if (inside && !latched.Contains(key)) { Beep(alertRed[i]); Log("ALERT " + alerts[i]); }
            }
            HashSet<string> swap = latched;
            latched = latchedNow;
            latchedNow = swap;
        }

        private static string NoDigits(string s)
        {
            char[] c = new char[s.Length];
            int n = 0;
            foreach (char ch in s) if (ch < '0' || ch > '9') c[n++] = ch;
            return new string(c, 0, n);
        }

        private void Add(string msg, bool red) { alerts.Add(msg); alertRed.Add(red); }

        // Air traffic (ADS-B / TCAS type): point of maximum closest approach within 25 s.
        private string Traffic(Vehicle me)
        {
            Vector3 p0 = me.Position, v0 = me.Velocity;
            foreach (Vehicle o in World.GetNearbyVehicles(p0, 900f))
            {
                if (o == null || !o.Exists() || o.Handle == me.Handle || !(o.IsHelicopter || o.IsPlane || o.IsBlimp) || !o.IsInAir) continue;
                Vector3 dp = o.Position - p0, dv = o.Velocity - v0;
                float vv = Vector3.Dot(dv, dv);
                float t = vv < 0.01f ? 0f : Atmo.Clamp(-Vector3.Dot(dp, dv) / vv, 0f, 25f);
                if ((dp + dv * t).Length() < 150f)
                {
                    float brg = (float)(Math.Atan2(Vector3.Dot(dp, me.RightVector), Vector3.Dot(dp, me.ForwardVector)) * 57.3);
                    int clock = ((int)Math.Round((brg + 360f) % 360f / 30f) + 11) % 12 + 1;
                    return string.Format("TRAFFIC {0} O'CLOCK, {1:0} m, {2}", clock, dp.Length(), dp.Z > 30f ? "ABOVE" : dp.Z < -30f ? "BELOW" : "SAME LEVEL");
                }
            }
            return null;
        }

        // Regulated airspaces (approximate reference): information only, no constraint.
        private static string Geofence(Vector3 p)
        {
            if (Near(p, -1336f, -3044f, 1400f) && p.Z < 900f) return "LSIA AIRSPACE (CLASS B) - CONTACT THE TOWER";
            if (Near(p, -2150f, 3120f, 1150f)) return "RESTRICTED MILITARY ZONE - FORT ZANCUDO";
            if (Near(p, 1693f, 2584f, 380f) && p.Z < 500f) return "NO OVERFLIGHT - BOLINGBROKE PENITENTIARY";
            if (Near(p, 1747f, 3273f, 650f) && p.Z < 450f) return "SANDY SHORES AIRFIELD - SELF-ANNOUNCE";
            if (Near(p, 2121f, 4796f, 450f) && p.Z < 400f) return "MCKENZIE AIRFIELD - SELF-ANNOUNCE";
            return null;
        }

        private static bool Near(Vector3 p, float x, float y, float r) { float dx = p.X - x, dy = p.Y - y; return dx * dx + dy * dy < r * r; }

        // ================================================================== player shield
        private Ped shieldPed;
        private Vehicle shieldCar;
        private bool[] pedWas, carWas;

        private void Shield(Ped me, bool on)
        {
            on = on && shieldOn && me != null && kit != null;
            if (!on)
            {
                if (shieldPed != null) { Restore(shieldPed, pedWas); shieldPed = null; }
                if (shieldCar != null) { Restore(shieldCar, carWas, true); shieldCar = null; }
                return;
            }
            if (shieldPed == null || shieldPed.Handle != me.Handle)
            {
                if (shieldPed != null) Restore(shieldPed, pedWas);
                shieldPed = me;
                pedWas = new[] { me.IsCollisionProof, me.IsFireProof, me.IsExplosionProof };
                me.IsCollisionProof = true; me.IsFireProof = true; me.IsExplosionProof = true;
            }
            if (shieldCar == null || shieldCar.Handle != kit.Veh.Handle)
            {
                if (shieldCar != null) Restore(shieldCar, carWas, true);
                shieldCar = kit.Veh;
                // the body stays deformable (realism and arm damage): only fire and explosion are blocked
                carWas = new[] { false, shieldCar.IsFireProof, shieldCar.IsExplosionProof };
                shieldCar.IsFireProof = true; shieldCar.IsExplosionProof = true;
            }
        }

        private static void Restore(Entity e, bool[] was, bool carOnly = false)
        {
            if (e == null || !e.Exists() || was == null) return;
            if (!carOnly) e.IsCollisionProof = was[0];
            e.IsFireProof = was[1];
            e.IsExplosionProof = was[2];
        }

        // ================================================================== instruments
        private void Hud(Vehicle v)
        {
            Airframe a = kit.Air;
            float x = 1268f, y = 300f, lh = 17f;
            if (kit.Phase != 1)
            {
                Text(kit.Phase == 0 ? "UNFOLDING ARMS " + (kit.Deploy * 100f).ToString("0") + " %" : "FOLDING ARMS " + ((1f - kit.Deploy) * 100f).ToString("0") + " %", x, y, Color.Cyan);
                return;
            }
            string law = a.ChuteOut ? "PARACHUTE" : !a.Armed ? "ROTORS STOPPED" : a.Fc.Law;
            Text("FLYING CAR  " + law + (a.Fc.Manual ? "  [MANUAL]" : "  [ASSISTED]"), x, y, a.Fc.Manual ? Color.Orange : Color.Cyan);
            Vector3 vel = v.Velocity;
            Text(string.Format("ALT {0:0} m agl  {1:0} m msl   V/S {2:+0.0;-0.0} m/s", kit.Agl, v.Position.Z, vel.Z), x, y += lh, Color.White);
            Vector3 wind = World.WindDirection.Normalized * World.WindSpeed;
            Text(string.Format("SPD {0:0} km/h air  {1:0} gnd   WIND {2:0} km/h", a.Airspeed * 3.6f, new Vector3(vel.X, vel.Y, 0f).Length() * 3.6f, wind.Length() * 3.6f), x, y += lh, Color.White);
            Text(string.Format("THRUST {0:0} %   T/W max {1:0.00}   {2:0} kW   {3:0} kg", 100f * a.TotalThrust / a.S.Weight, a.MaxThrust / a.S.Weight, a.ElecW / 1000f, a.S.MassKg), x, y += lh, Color.White);
            Battery bt = a.Batt;
            float remainS = bt.Soc * a.S.BatteryWh * 0.97f / Math.Max(a.ElecW, 0.6f * a.S.HoverElecW) * 3600f;
            Color bc = bt.Soc < 0.1f ? Color.Red : bt.Soc < 0.2f ? Color.Orange : Color.White;
            string left = a.InfiniteEnergy ? "UNLIMITED" : string.Format("{0}:{1:00}", (int)(remainS / 60f), (int)(remainS % 60f));
            Text(string.Format("BATT {0:0} %  {1:0} V  {2:0} A  {3:0} C   LEFT {4}", bt.Soc * 100f, bt.Volts, bt.Amps, bt.TempC, left), x, y += lh, bc);
            Text(string.Format("ROTORS {0:0} {1:0} {2:0} {3:0} rpm", a.R[0].Rpm, a.R[1].Rpm, a.R[2].Rpm, a.R[3].Rpm), x, y += lh, Color.White);
            Text(string.Format("MOTORS {0:0} {1:0} {2:0} {3:0} C   AIR {4:0} C  rho {5:0.000}", a.R[0].MotorC, a.R[1].MotorC, a.R[2].MotorC, a.R[3].MotorC,
                AmbientC(v.Position.Z), Atmo.Density(v.Position.Z, SeaTempC())), x, y += lh, Color.White);
            if (kit.Charging)
                Text(string.Format("CHARGE {0:0} kW  {1:0} %", kit.ChargeW / 1000f, bt.Soc * 100f), x, y += lh, Color.LightGreen);
            for (int i = 0; i < alerts.Count && i < 4; i++)
                Text(alerts[i], x, y += lh, alertRed[i] ? (now % 0.8f < 0.5f ? Color.Red : Color.DarkRed) : Color.Orange);
        }

        private static void Text(string s, float x, float y, Color c)
        {
            new TextElement(s, new PointF(x, y), 0.30f, c, GTA.UI.Font.ChaletLondon, Alignment.Right, true, true).Draw();
        }
    }
}
