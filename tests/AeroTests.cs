// Off-game test bench: sizing, mixing, battery, ground effect, then 6-DOF simulation
// (same convention as GTA: X right, Y forward, Z up) of the flight laws, failures and parachute.
using System;
using VoitureVolante;

internal static class AeroTests
{
    private static int fails;
    private const float Dt = 1f / 60f, Bottom = 0.45f;

    private static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
        if (!ok) fails++;
    }

    private sealed class Body
    {
        public V3 Pos, Vel, Omega;
        public Basis B = new Basis(new V3(1, 0, 0), new V3(0, 1, 0), new V3(0, 0, 1));
        public bool OnGround;
    }

    private static KitConfig cfg = new KitConfig();

    private static Airframe Make(float carKg)
    {
        KitSpec s = Sizing.Size(cfg, carKg, 80f, 4.6f, 1.95f, 1.45f);
        return new Airframe(s, cfg, 20f, 7);
    }

    private static float TiltDeg(Body b) { return (float)(Math.Acos(Atmo.Clamp(b.B.Z.Z, -1f, 1f)) * 57.2958); }

    // One step: model forces + gravity, semi-implicit integration, flat ground at z = 0 (tires).
    private static void StepSim(Airframe a, Body b, Pilot p, V3 wind)
    {
        float agl = b.Pos.Z - Bottom;
        float[] podAgl = new float[4];
        for (int i = 0; i < 4; i++) podAgl[i] = Math.Max(0.05f, b.Pos.Z + b.B.ToWorld(a.S.Pod[i]).Z);
        State st = new State
        {
            B = b.B, Pos = b.Pos, Vel = b.Vel, Omega = b.Omega, Wind = wind, Agl = agl, PodAgl = podAgl,
            Rho = Atmo.Density(b.Pos.Z, 20f), AirC = 20f, OnGround = b.OnGround
        };
        V3 f, t;
        a.Step(ref st, p, Dt, out f, out t);
        b.Vel = b.Vel + (f / a.S.MassKg + new V3(0, 0, -Atmo.G)) * Dt;
        V3 wB = b.B.ToBody(b.Omega);
        wB = wB + a.AngularAccel(t, wB) * Dt;
        b.Omega = b.B.ToWorld(wB);
        b.Pos = b.Pos + b.Vel * Dt;
        V3 x = b.B.X + V3.Cross(b.Omega, b.B.X) * Dt, y = b.B.Y + V3.Cross(b.Omega, b.B.Y) * Dt;
        x = x.Normalized();
        y = (y - x * V3.Dot(x, y)).Normalized();
        b.B = new Basis(x, y, V3.Cross(x, y));
        b.OnGround = false;
        if (b.Pos.Z <= Bottom)
        {
            b.Pos.Z = Bottom;
            if (b.Vel.Z < 0f) b.Vel.Z = 0f;
            b.Vel = new V3(b.Vel.X * 0.9f, b.Vel.Y * 0.9f, b.Vel.Z);
            V3 fy = b.B.Y.Flat().Normalized();
            if (fy.Length() < 0.5f) fy = new V3(0, 1, 0);
            b.B = new Basis(V3.Cross(fy, V3.Up), fy, V3.Up);
            b.Omega = V3.Zero;
            b.OnGround = f.Z < a.S.Weight;
        }
    }

    private static bool Run(Airframe a, Body b, Pilot p, V3 wind, float seconds)
    {
        int n = (int)(seconds / Dt);
        for (int i = 0; i < n; i++)
        {
            StepSim(a, b, p, wind);
            if (!b.Pos.Finite() || !b.Vel.Finite() || !b.Omega.Finite()) return false;
        }
        return true;
    }

    private static Body Hovering(Airframe a, float z)
    {
        a.Prime();
        return new Body { Pos = new V3(0, 0, z) };
    }

    private static Pilot Stick(float fwd, float turn, float vert)
    {
        return new Pilot { Fwd = fwd, Turn = turn, Vert = vert, Present = true };
    }

    private static int Main()
    {
        // ---- Sizing
        KitSpec s = Sizing.Size(cfg, 1500f, 80f, 4.6f, 1.95f, 1.45f);
        Console.WriteLine(string.Format("INFO mass {0:0} kg (battery {1:0}, motors {2:0}, structure {3:0}) rotors D={4:0.00} m, {5:0} kWh, hover {6:0} kW, endurance {7:0.0} min",
            s.MassKg, s.BatteryKg, s.MotorKg, s.StructKg, 2 * s.RotorR, s.BatteryWh / 1000, s.HoverElecW / 1000, s.EnduranceMin));
        Check(s.Feasible && s.MassKg > 2200f && s.MassKg < 4500f, "1500 kg sedan: realistic takeoff mass");
        Check(s.EnduranceMin > 3f && s.EnduranceMin < 15f, "hover endurance of a few minutes (real physics)");
        Check(Math.Abs(s.MassKg - (s.CarKg + s.PayloadKg + s.StructKg + s.AvionicsKg + s.MotorKg + s.ChuteKg + s.BatteryKg)) < 1f, "mass balance closes");
        KitSpec bus = Sizing.Size(cfg, 15000f, 400f, 12f, 2.6f, 3.3f);
        Check(bus.Feasible && bus.EnduranceMin < s.EnduranceMin * 1.6f, "bus: feasible but no more enduring");
        KitSpec moto = Sizing.Size(cfg, 200f, 80f, 2.1f, 0.8f, 1.2f);
        Check(moto.Feasible && moto.MassKg < 900f, "motorcycle: light kit");
        Check(Math.Abs(Atmo.Density(0f, 15f) - 1.225f) < 0.003f && Atmo.Density(2000f, 15f) < 1.01f, "ISA atmosphere");

        // ---- Battery
        Battery bat = new Battery(s, 25f);
        float pmax = bat.MaxPowerW();
        Check(pmax > s.HoverElecW * 1.1f, "full battery: peak power > hover");
        float v0 = bat.Ocv();
        bat.Draw(s.HoverElecW, 1f, 25f);
        Check(bat.Volts < v0 && bat.Volts > v0 * 0.8f, "voltage sag under load");
        for (int i = 0; i < 600; i++) bat.Draw(s.HoverElecW, 0.5f, 25f);
        Check(bat.Soc < 0.75f && bat.TempC > 30f, "5 min of hover: discharge and heating");
        bat.Soc = 0f;
        Check(bat.MaxPowerW() == 0f, "empty battery: no power at all");

        // ---- Mixing: requested torques reproduced
        Airframe mx = Make(1500f);
        Body mb = Hovering(mx, 50f);
        StepSim(mx, mb, Stick(0, 0, 0), V3.Zero);
        Check(Math.Abs(mx.TotalThrust - mx.S.Weight) < 0.08f * mx.S.Weight, "hover: thrust = weight");

        // ---- Hover without wind
        Airframe a = Make(1500f);
        Body b = Hovering(a, 30f);
        bool ok = Run(a, b, Stick(0, 0, 0), V3.Zero, 30f);
        Check(ok && Math.Abs(b.Pos.Z - 30f) < 0.8f && b.Pos.Flat().Length() < 1.5f && TiltDeg(b) < 3f,
            string.Format("hover hold 30 s (z={0:0.00}, drift {1:0.00} m, tilt {2:0.0} deg)", b.Pos.Z, b.Pos.Flat().Length(), TiltDeg(b)));

        // ---- Wind 8 m/s + turbulence
        a = Make(1500f);
        b = Hovering(a, 40f);
        ok = Run(a, b, Stick(0, 0, 0), new V3(8f, 3f, 0f), 40f);
        Check(ok && Math.Abs(b.Pos.Z - 40f) < 2f && b.Pos.Flat().Length() < 6f,
            string.Format("position hold in 30 km/h wind and gusts (drift {0:0.0} m, dz {1:0.0})", b.Pos.Flat().Length(), b.Pos.Z - 40f));

        // ---- Maximum speed
        a = Make(1500f);
        b = Hovering(a, 60f);
        float maxTilt = 0f;
        for (int i = 0; i < 40 * 60 && ok; i++) { StepSim(a, b, Stick(1, 0, 0), V3.Zero); maxTilt = Math.Max(maxTilt, TiltDeg(b)); }
        float vfwd = V3.Dot(b.Vel, b.B.Y.Flat().Normalized());
        Check(b.Vel.Finite() && Math.Abs(vfwd - cfg.MaxSpeed) < 4f && Math.Abs(b.Pos.Z - 60f) < 4f && maxTilt < cfg.TiltAssisted + 2f,
            string.Format("full speed ASSISTED ({0:0} km/h, dz {1:0.0} m, max tilt {2:0.0} deg)", vfwd * 3.6f, b.Pos.Z - 60f, maxTilt));

        // ---- Coordinated turn
        V3 h0 = b.B.Y.Flat().Normalized();
        ok = Run(a, b, Stick(1, 1, 0), V3.Zero, 10f);
        float turned = (float)(Math.Acos(Atmo.Clamp(V3.Dot(h0, b.B.Y.Flat().Normalized()), -1f, 1f)) * 57.3);
        Check(ok && turned > 30f && TiltDeg(b) < cfg.TiltAssisted + 2f && Math.Abs(b.Pos.Z - 60f) < 6f,
            string.Format("right turn 10 s ({0:0} deg of heading, tilt {1:0} deg)", turned, TiltDeg(b)));
        Check(V3.Cross(h0, b.B.Y.Flat()).Z < 0f, "the right turn does turn right");

        // ---- Climb / descent
        a = Make(1500f);
        b = Hovering(a, 300f);
        ok = Run(a, b, Stick(0, 0, 1), V3.Zero, 8f);
        Check(ok && Math.Abs(b.Vel.Z - cfg.MaxClimb) < 0.8f, string.Format("climb {0:0.0} m/s", b.Vel.Z));
        ok = Run(a, b, Stick(0, 0, -1), V3.Zero, 6f);
        Check(ok && Math.Abs(b.Vel.Z + cfg.MaxDescent) < 0.8f, string.Format("descent {0:0.0} m/s", b.Vel.Z));

        // ---- Takeoff from the ground then soft landing
        a = Make(1500f);
        a.Armed = true;
        b = new Body { Pos = new V3(0, 0, Bottom), OnGround = true };
        ok = Run(a, b, Stick(0, 0, 1), V3.Zero, 6f);
        Check(ok && b.Pos.Z > 15f, string.Format("takeoff from the ground ({0:0.0} m in 6 s)", b.Pos.Z));
        float touch = 0f;
        bool landed = false;
        for (int i = 0; i < 40 * 60; i++)
        {
            float vzBefore = b.Vel.Z;
            StepSim(a, b, Stick(0, 0, -1), V3.Zero);
            if (b.OnGround && !landed) { landed = true; touch = -vzBefore; }
        }
        Check(landed && touch < 1.2f, string.Format("landing with automatic flare ({0:0.00} m/s at touchdown)", touch));

        // ---- Fast descent from 200 m to the ground (real then x3 cheat): fast and without crash
        for (int pass = 0; pass < 2; pass++)
        {
            KitSpec ds = Sizing.Size(cfg, 1500f, 80f, 4.6f, 1.95f, 1.45f);
            if (pass == 1) ds.Boost(3f);
            a = new Airframe(ds, cfg, 20f, 7);
            b = Hovering(a, 200f);
            float t = 0f, peak = 0f;
            landed = false;
            touch = 0f;
            while (t < 60f && !landed)
            {
                float vzBefore = b.Vel.Z;
                StepSim(a, b, Stick(0, 0, -1), V3.Zero);
                t += Dt;
                peak = Math.Max(peak, -b.Vel.Z);
                if (b.OnGround) { landed = true; touch = -vzBefore; }
            }
            Check(landed && t < 25f && peak > 0.9f * cfg.MaxDescent && touch < 1.5f,
                string.Format("{0}: 200 m in {1:0.0} s, peak {2:0.0} m/s, touchdown {3:0.00} m/s", pass == 0 ? "real fast descent" : "fast descent x3", t, peak, touch));
        }

        // ---- Handling: turn on the spot
        a = Make(1500f);
        b = Hovering(a, 50f);
        h0 = b.B.Y.Flat().Normalized();
        Run(a, b, Stick(0, 1, 0), V3.Zero, 2.5f);
        turned = (float)(Math.Acos(Atmo.Clamp(V3.Dot(h0, b.B.Y.Flat().Normalized()), -1f, 1f)) * 57.3);
        Check(turned > 150f && Math.Abs(b.Pos.Z - 50f) < 1.5f, string.Format("yaw in hover: {0:0} deg in 2.5 s", turned));

        // ---- MANUAL mode: commanded attitude
        a = Make(1500f);
        a.Fc.Manual = true;
        b = Hovering(a, 80f);
        ok = Run(a, b, Stick(1, 0, 0), V3.Zero, 4f);
        Check(ok && Math.Abs(TiltDeg(b) - cfg.TiltManual) < 4f, string.Format("MANUAL: attitude {0:0} deg", TiltDeg(b)));

        // ---- Single motor failure (coaxial redundancy)
        a = Make(1500f);
        b = Hovering(a, 50f);
        Run(a, b, Stick(0, 0, 0), V3.Zero, 2f);
        a.R[1].Motors = 1;
        ok = Run(a, b, Stick(0, 0, 0), V3.Zero, 20f);
        Check(ok && Math.Abs(b.Pos.Z - 50f) < 3f && TiltDeg(b) < 8f, string.Format("one motor failed: flight maintained (dz {0:0.0}, tilt {1:0})", b.Pos.Z - 50f, TiltDeg(b)));

        // ---- Pod loss: impossible to hold, without numerical instability
        a = Make(1500f);
        b = Hovering(a, 200f);
        a.R[2].Motors = 0;
        ok = Run(a, b, Stick(0, 0, 0), V3.Zero, 6f);
        Check(ok && b.Vel.Z < -1f, string.Format("pod lost: fall ({0:0.0} m/s)", b.Vel.Z));

        // ---- Ballistic parachute
        a = Make(1500f);
        b = Hovering(a, 400f);
        a.DeployChute();
        ok = Run(a, b, Stick(0, 0, 0), V3.Zero, 25f);
        Check(ok && Math.Abs(b.Vel.Z + cfg.ChuteDescent) < 1.2f && TiltDeg(b) < 25f,
            string.Format("parachute: stabilized descent {0:0.0} m/s, tilt {1:0} deg", b.Vel.Z, TiltDeg(b)));

        // ---- Vortex ring state in MANUAL (fast vertical descent)
        a = Make(1500f);
        a.Fc.Manual = true;
        b = Hovering(a, 600f);
        float vrs = 0f;
        for (int i = 0; i < 12 * 60; i++) { StepSim(a, b, Stick(0, 0, -0.75f), V3.Zero); vrs = Math.Max(vrs, a.VrsMax); }
        Check(vrs > 0.3f, string.Format("fast vertical descent in MANUAL: vortex ring state ({0:0.00})", vrs));

        // ---- Empty battery in flight: no thrust
        a = Make(1500f);
        b = Hovering(a, 300f);
        a.Batt.Soc = 0f;
        Run(a, b, Stick(0, 0, 0), V3.Zero, 3f);
        Check(a.TotalThrust < 0.05f * a.S.Weight, "empty battery: the rotors stop");

        // ---- Ground effect
        a = Make(1500f);
        b = Hovering(a, Bottom + 0.3f);
        StepSim(a, b, Stick(0, 0, 0), V3.Zero);
        float geLow = a.GeMax;
        b = Hovering(a, 25f);
        StepSim(a, b, Stick(0, 0, 0), V3.Zero);
        // rotors 10 cm above the roof: z/R ~ 1.6 wheels on ground -> ~ +2.5 % (Cheeseman-Bennett), nothing at 25 m
        Check(geLow > 1.015f && a.GeMax < 1.002f, string.Format("ground effect: {0:0.000} wheels on ground, {1:0.000} at 25 m", geLow, a.GeMax));

        // ---- Simulated endurance
        a = Make(1500f);
        b = Hovering(a, 100f);
        float tFly = 0f;
        while (tFly < 1800f && a.Batt.Soc > 0.05f && a.Batt.MaxPowerW() > 0f) { StepSim(a, b, Stick(0, 0, 0), V3.Zero); tFly += Dt; }
        Console.WriteLine(string.Format("INFO simulated hover down to 5 %: {0:0.0} min, battery {1:0} C, motors {2:0} C", tFly / 60f, a.Batt.TempC, a.R[0].MotorC));
        Check(tFly / 60f > 0.6f * s.EnduranceMin && tFly / 60f < 1.3f * s.EnduranceMin, "simulated endurance consistent with the sheet");

        // ---- Cheat mode: power x3
        KitSpec boosted = Sizing.Size(cfg, 1500f, 80f, 4.6f, 1.95f, 1.45f);
        boosted.Boost(3f);
        a = new Airframe(boosted, cfg, 20f, 7);
        b = Hovering(a, 50f);
        ok = Run(a, b, Stick(0, 0, 0), V3.Zero, 15f);
        Check(ok && Math.Abs(b.Pos.Z - 50f) < 0.8f && TiltDeg(b) < 3f && 4f * boosted.TmaxPod / boosted.Weight > 3.2f,
            string.Format("power x3: thrust/weight {0:0.00}, stable hover (dz {1:0.00})", 4f * boosted.TmaxPod / boosted.Weight, b.Pos.Z - 50f));
        a.Fc.Manual = true;
        ok = Run(a, b, Stick(0, 0, 1), V3.Zero, 1.5f);
        float boostedVz = b.Vel.Z;
        Airframe plain = Make(1500f);
        plain.Fc.Manual = true;
        Body pb = Hovering(plain, 50f);
        Run(plain, pb, Stick(0, 0, 1), V3.Zero, 1.5f);
        Check(ok && boostedVz > 2.5f * pb.Vel.Z, string.Format("full collective 1.5 s: {0:0.0} m/s at x3 versus {1:0.0} m/s", boostedVz, pb.Vel.Z));

        Console.WriteLine(fails == 0 ? "ALL_TESTS_PASSED" : fails + " TEST(S) FAILED");
        return fails == 0 ? 0 : 1;
    }
}
