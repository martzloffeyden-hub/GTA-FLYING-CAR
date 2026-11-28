// Flying Car V - pure physics, no game reference (verified by tests\AeroTests.exe).
// Body frame identical to GTA: X right, Y forward, Z up. SI units (m, kg, s, N, W).
// Model: ISA atmosphere, kit sizing (mass / power / battery convergence), 4 ducted
// coaxial pods (Froude + Glauert theory, Cheeseman-Bennett ground effect, vortex ring state,
// translational lift, thrust loss in climb, H-force), Li-ion battery (open-circuit voltage, internal
// resistance, heating, BMS limits), motors (efficiency, heating, failure), body (per-axis drag,
// lift, moment), turbulence (Gauss-Markov), ballistic parachute, fly-by-wire controls, mixing.
using System;

namespace VoitureVolante
{
    public struct V3
    {
        public float X, Y, Z;
        public V3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public static readonly V3 Zero = new V3(0f, 0f, 0f);
        public static readonly V3 Up = new V3(0f, 0f, 1f);
        public static V3 operator +(V3 a, V3 b) { return new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static V3 operator -(V3 a, V3 b) { return new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static V3 operator -(V3 a) { return new V3(-a.X, -a.Y, -a.Z); }
        public static V3 operator *(V3 a, float k) { return new V3(a.X * k, a.Y * k, a.Z * k); }
        public static V3 operator *(float k, V3 a) { return new V3(a.X * k, a.Y * k, a.Z * k); }
        public static V3 operator /(V3 a, float k) { return new V3(a.X / k, a.Y / k, a.Z / k); }
        public static float Dot(V3 a, V3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
        public static V3 Cross(V3 a, V3 b) { return new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X); }
        public float Length() { return (float)Math.Sqrt(X * X + Y * Y + Z * Z); }
        public V3 Normalized() { float l = Length(); return l < 1e-6f ? Zero : this / l; }
        public V3 Flat() { return new V3(X, Y, 0f); }
        public bool Finite() { return Ok(X) && Ok(Y) && Ok(Z); }
        private static bool Ok(float f) { return !float.IsNaN(f) && !float.IsInfinity(f); }
    }

    // Vehicle axes expressed in the world frame (columns of the body -> world rotation matrix).
    public struct Basis
    {
        public V3 X, Y, Z;
        public Basis(V3 x, V3 y, V3 z) { X = x; Y = y; Z = z; }
        public V3 ToWorld(V3 b) { return X * b.X + Y * b.Y + Z * b.Z; }
        public V3 ToBody(V3 w) { return new V3(V3.Dot(w, X), V3.Dot(w, Y), V3.Dot(w, Z)); }
    }

    public static class Atmo
    {
        public const float G = 9.8f, Rho0 = 1.225f, Deg = 0.0174532925f;

        // Standard atmosphere (ISA) shifted by the day's temperature: -6.5 K/km lapse rate, barometric pressure.
        public static float Density(float altitudeM, float seaTempC)
        {
            float h = Clamp(altitudeM, -200f, 9000f);
            double t = seaTempC + 273.15 - 0.0065 * h;
            double p = 101325.0 * Math.Pow(1.0 - 2.25577e-5 * h, 5.25588);
            return (float)(p / (287.05 * t));
        }

        public static float AirTempC(float altitudeM, float seaTempC) { return seaTempC - 0.0065f * Math.Max(0f, altitudeM); }

        // Los Angeles: 19 C average, +-6 C between dawn and 3 pm; the weather adds its deviation.
        public static float SeaTempC(float hour, float weatherOffsetC)
        {
            return 19f + 6f * (float)Math.Cos(2.0 * Math.PI * (hour - 15.0) / 24.0) + weatherOffsetC;
        }

        // Boundary layer: 1/7 power law, the game wind is taken at 10 m, capped at 1.7 times.
        public static float WindFactor(float agl)
        {
            return Math.Min(1.7f, (float)Math.Pow(Math.Max(agl, 1f) / 10.0, 1.0 / 7.0));
        }

        public static float Clamp(float v, float a, float b) { return v < a ? a : v > b ? b : v; }
    }

    public sealed class KitConfig
    {
        // Stock 2026 technology: high-power 21700 cells (4.5 Ah, 9 mOhm, 10C continuous, 20C peak).
        public float CellWhKg = 240f, CellsShareOfPack = 0.74f, CellAh = 4.5f, CellOhm = 0.009f;
        public float CellsSeries = 216f, CellMaxC = 10f, CellPeakC = 20f;
        public float BatteryShare = 0.30f, BatteryCooling = 10f;      // share of mass; W/K per kWh
        public float MotorKwPerKg = 9f, MotorEff = 0.95f, InverterEff = 0.98f;
        public float FigureOfMerit = 0.70f, InducedFactor = 1.15f, ThrustToWeight = 1.6f, DiskPerFootprint = 1.5f;
        public float TipSpeed = 190f, SpoolUp = 0.22f, SpoolDown = 0.32f, VaneYaw = 0.10f;
        public float ChuteDescent = 7.5f;
        // Flight laws (ASSISTED mode) and maximum attitudes
        public float MaxSpeed = 36f, MaxBack = 8f, MaxClimb = 6f, MaxDescent = 15f;
        public float TiltAssisted = 40f, TiltManual = 35f, YawRate = 90f;
    }

    public sealed class KitSpec
    {
        public bool Feasible = true;
        public string Why = "";
        public float CarKg, PayloadKg, StructKg, MotorKg, BatteryKg, ChuteKg, AvionicsKg, MassKg;
        public float L, W, H, RotorR, DiskArea;
        public readonly V3[] Pod = new V3[4];                 // rotor centers, body frame
        public float TmaxPod, HoverShaftPod, ProfilePod, HoverN, RatedPod, MaxRpm, YawArm;
        public readonly float[] YawAuth = new float[4];
        public float BatteryWh, PackOhm, PackAh, PackSeries, PackPeakA, BatteryHeatCap, BatteryCoolWK;
        public float MotorHeatCap, MotorCoolWK, MotorLossShare;
        public float Jx, Jy, Jz;
        public float CdAx, CdAy, CdAz, LiftArea, ChuteCdA, ChuteZ;
        public float HoverElecW, EnduranceMin;
        public float Weight { get { return MassKg * Atmo.G; } }

        // Passengers boarded / left after sizing: only the mass changes.
        public void SetPayload(float kg) { MassKg += kg - PayloadKg; PayloadKg = kg; }

        // Cheat mode: motors, inverters, battery and cooling k times more powerful, with no extra mass.
        // Same rotor: thrust ~ power^(2/3) and speed ~ thrust^(1/2).
        public void Boost(float k)
        {
            if (k <= 1.001f) return;
            float thrust = (float)Math.Pow(k, 2.0 / 3.0);
            TmaxPod *= thrust;
            MaxRpm *= (float)Math.Sqrt(thrust);
            RatedPod *= k;
            PackPeakA *= k;
            PackOhm /= k;
            MotorCoolWK *= k;
            HoverN = (float)Math.Sqrt(Weight / 4f / TmaxPod);
        }
    }

    public static class Sizing
    {
        public static KitSpec Size(KitConfig c, float carKg, float payloadKg, float length, float width, float height)
        {
            KitSpec s = new KitSpec();
            s.CarKg = Atmo.Clamp(carKg, 50f, 60000f);
            s.PayloadKg = Math.Max(0f, payloadKg);
            s.L = Atmo.Clamp(length, 1f, 25f);
            s.W = Atmo.Clamp(width, 0.5f, 5f);
            s.H = Atmo.Clamp(height, 0.6f, 6f);
            float aPod = c.DiskPerFootprint * s.L * s.W / 4f;
            s.RotorR = Atmo.Clamp((float)Math.Sqrt(aPod / Math.PI), 0.35f, 1.8f);
            s.DiskArea = (float)Math.PI * s.RotorR * s.RotorR;
            float d = 2f * s.RotorR;
            // Arms unfolded: pods at the four corners, partly outside the body; the discs overlap the body,
            // so the rotor plane is 10 cm above the roof (center of gravity ~ 45 % of the height).
            float px = s.W * 0.5f + 0.30f * d, py = Math.Max(0.3f, s.L * 0.5f - 0.15f * d), pz = 0.55f * s.H + 0.1f;
            s.Pod[0] = new V3(-px, py, pz);
            s.Pod[1] = new V3(px, py, pz);
            s.Pod[2] = new V3(-px, -py, pz);
            s.Pod[3] = new V3(px, -py, pz);
            s.StructKg = 4f * (14f * d + 11f * d * d);   // folding carbon arms, fairing, two rotors per pod
            s.AvionicsKg = 30f;                           // triplex computers, sensors, high-voltage wiring
            float baseKg = s.CarKg + s.PayloadKg + s.StructKg + s.AvionicsKg;
            float tw15 = (float)Math.Pow(c.ThrustToWeight, 1.5);
            float m = baseKg / (1f - c.BatteryShare);
            bool converged = false;
            // Mass spiral: heavier -> more power -> heavier motors -> heavier battery.
            for (int it = 0; it < 300; it++)
            {
                float th = m * Atmo.G / 4f;
                float vh = (float)Math.Sqrt(th / (2f * Atmo.Rho0 * s.DiskArea));
                float rated = 1.1f * tw15 * th * vh / c.FigureOfMerit;
                s.MotorKg = 4f * rated / (c.MotorKwPerKg * 1000f);
                s.ChuteKg = 8f + 0.02f * m;
                float next = baseKg + s.MotorKg + s.ChuteKg + c.BatteryShare * m;
                if (float.IsNaN(next) || next > 8f * baseKg + 2000f) break;
                bool done = Math.Abs(next - m) < 0.01f;
                m = next;
                if (done) { converged = true; break; }
            }
            s.MassKg = m;
            s.BatteryKg = c.BatteryShare * m;
            float thH = m * Atmo.G / 4f;
            float vhH = (float)Math.Sqrt(thH / (2f * Atmo.Rho0 * s.DiskArea));
            s.HoverShaftPod = thH * vhH / c.FigureOfMerit;
            s.ProfilePod = Math.Max(0.05f * s.HoverShaftPod, s.HoverShaftPod - c.InducedFactor * thH * vhH);
            s.TmaxPod = c.ThrustToWeight * thH;
            s.HoverN = (float)Math.Sqrt(1.0 / c.ThrustToWeight);
            s.RatedPod = 1.1f * tw15 * s.HoverShaftPod;
            s.MaxRpm = c.TipSpeed / ((float)Math.PI * d) * 60f;
            for (int i = 0; i < 4; i++)
            {
                float r = (float)Math.Sqrt(s.Pod[i].X * s.Pod[i].X + s.Pod[i].Y * s.Pod[i].Y);
                s.YawAuth[i] = c.VaneYaw * r + 0.03f * d;  // guide vanes in the jet + coaxial differential torque
            }
            s.YawArm = 0.035f * d;                         // reaction torque of a single rotor
            float packWhKg = c.CellWhKg * c.CellsShareOfPack;
            s.BatteryWh = s.BatteryKg * packWhKg;
            s.PackSeries = c.CellsSeries;
            s.PackAh = s.BatteryWh / (3.6f * s.PackSeries);
            float parallel = Math.Max(1f, s.PackAh / c.CellAh);
            s.PackOhm = c.CellOhm * s.PackSeries / parallel;
            s.PackPeakA = c.CellPeakC * s.PackAh;
            s.BatteryHeatCap = s.BatteryKg * 1050f;
            s.BatteryCoolWK = c.BatteryCooling * s.BatteryWh / 1000f;
            float eta = c.MotorEff * c.InverterEff;
            s.MotorLossShare = 1f / eta - 1f;
            s.MotorHeatCap = Math.Max(5f, s.MotorKg / 4f) * 900f;
            s.MotorCoolWK = s.HoverShaftPod * s.MotorLossShare / (75f * (0.3f + 0.7f * s.HoverN)); // +75 K in hover
            float podKg = (s.StructKg + s.MotorKg) / 4f, boxKg = m - 4f * podKg;
            s.Jx = boxKg * (s.L * s.L + s.H * s.H) / 12f;
            s.Jy = boxKg * (s.W * s.W + s.H * s.H) / 12f;
            s.Jz = boxKg * (s.L * s.L + s.W * s.W) / 12f;
            for (int i = 0; i < 4; i++)
            {
                V3 p = s.Pod[i];
                s.Jx += podKg * (p.Y * p.Y + p.Z * p.Z);
                s.Jy += podKg * (p.X * p.X + p.Z * p.Z);
                s.Jz += podKg * (p.X * p.X + p.Y * p.Y);
            }
            float lips = 4f * 0.5f * 0.25f * d;           // fairing lips (the rear pods are hidden)
            s.CdAy = 0.32f * s.W * s.H * 0.85f + 0.9f * lips;
            s.CdAx = 0.85f * s.L * s.H * 0.85f + 0.9f * lips;
            s.CdAz = 1.0f * s.L * s.W * 0.9f;
            s.LiftArea = s.L * s.W;
            s.ChuteCdA = 2f * m * Atmo.G / (Atmo.Rho0 * c.ChuteDescent * c.ChuteDescent);
            s.ChuteZ = 0.5f * s.H + 1.5f;
            s.HoverElecW = 4f * s.HoverShaftPod / eta;
            s.EnduranceMin = s.BatteryWh * 0.9f / s.HoverElecW * 60f;
            if (!converged) { s.Feasible = false; s.Why = "diverging mass spiral (vehicle too heavy for its footprint)"; }
            else if (s.EnduranceMin < 0.75f) { s.Feasible = false; s.Why = "endurance under 45 s"; }
            return s;
        }
    }

    public sealed class Rotor
    {
        public float N, Thrust, ShaftW, ElecW, MotorC = 25f, Health = 1f, Vh, Vrs, Ge = 1f, Rpm;
        public int Motors = 2;
        public float Share { get { return Motors >= 2 ? 1f : Motors == 1 ? 0.55f : 0f; } } // coaxial: a single motor carries 55 %
        public bool Lost { get { return Motors == 0 || Health < 0.2f; } }
    }

    public sealed class Battery
    {
        public float Soc = 1f, TempC, Volts, Amps, LossW;
        private readonly KitSpec s;
        private static readonly float[] OcvSoc = { 0f, .05f, .1f, .2f, .3f, .4f, .5f, .6f, .7f, .8f, .9f, 1f };
        private static readonly float[] OcvV = { 3.00f, 3.30f, 3.45f, 3.55f, 3.62f, 3.68f, 3.74f, 3.82f, 3.90f, 3.98f, 4.07f, 4.18f };

        public Battery(KitSpec spec, float tempC) { s = spec; TempC = tempC; Volts = Ocv(); }

        // Open-circuit voltage curve of an NMC cell.
        public static float CellOcv(float soc)
        {
            soc = Atmo.Clamp(soc, 0f, 1f);
            for (int i = 1; i < OcvSoc.Length; i++)
                if (soc <= OcvSoc[i]) return OcvV[i - 1] + (OcvV[i] - OcvV[i - 1]) * (soc - OcvSoc[i - 1]) / (OcvSoc[i] - OcvSoc[i - 1]);
            return OcvV[OcvV.Length - 1];
        }

        public float Ocv() { return s.PackSeries * CellOcv(Soc); }

        // Internal resistance: higher when cold and at end of discharge.
        public float Ohm()
        {
            return s.PackOhm * (float)Math.Exp(0.025 * (25.0 - Atmo.Clamp(TempC, -20f, 80f))) * (1f + 1.5f * Math.Max(0f, 0.15f - Soc) / 0.15f);
        }

        // BMS: reduces current above 55 C (25 % at 65 C), never to zero in flight so that landing is possible.
        public float ThermalDerate() { return TempC < 55f ? 1f : Math.Max(0.25f, 1f - (TempC - 55f) * 0.075f); }

        public float MaxPowerW()
        {
            if (Soc <= 0f) return 0f;
            float ocv = Ocv(), r = Ohm(), vMin = s.PackSeries * 2.8f;
            float i = Math.Min((ocv - vMin) / r, s.PackPeakA * ThermalDerate());
            return i <= 0f ? 0f : (ocv - i * r) * i;
        }

        // Requested power -> real current (voltage sag), state of charge, Joule heating.
        public void Draw(float watts, float dt, float ambientC)
        {
            float ocv = Ocv(), r = Ohm();
            float disc = Math.Max(0f, ocv * ocv - 4f * r * Math.Max(0f, watts));
            Amps = (ocv - (float)Math.Sqrt(disc)) / (2f * r);
            Volts = ocv - Amps * r;
            LossW = Amps * Amps * r;
            Soc = Math.Max(0f, Soc - Amps * dt / 3600f / s.PackAh);
            TempC += (LossW - s.BatteryCoolWK * (TempC - ambientC)) * dt / s.BatteryHeatCap;
        }

        // Fast charging: constant power up to 80 %, then taper (constant-voltage phase), BMS if hot.
        public float ChargeW(float chargerW)
        {
            float taper = Soc < 0.8f ? 1f : Math.Max(0.04f, (1f - Soc) / 0.2f);
            if (TempC > 45f) taper *= Math.Max(0.2f, 1f - (TempC - 45f) / 15f);
            return Soc >= 0.999f ? 0f : Math.Min(chargerW, 2.5f * s.BatteryWh) * taper;
        }

        public void Charge(float watts, float dt, float ambientC)
        {
            Soc = Math.Min(1f, Soc + watts * 0.95f * dt / 3600f / s.BatteryWh);
            TempC += (0.03f * watts - s.BatteryCoolWK * (TempC - ambientC)) * dt / s.BatteryHeatCap;
            Amps = -watts / Math.Max(1f, Ocv());
            Volts = Ocv();
        }
    }

    // Atmospheric turbulence: Gauss-Markov process (simplified form of the Dryden model).
    public sealed class Turbulence
    {
        private readonly Random rnd;
        private float u, v, w, gp, gr, vrs;
        public V3 Gust;
        public float PitchGrad, RollGrad;
        public float VrsNoise { get { return vrs; } }

        public Turbulence(int seed) { rnd = new Random(seed); }

        private float Gauss()
        {
            double a = 1.0 - rnd.NextDouble(), b = rnd.NextDouble();
            return (float)(Math.Sqrt(-2.0 * Math.Log(a)) * Math.Cos(2.0 * Math.PI * b));
        }

        private float Gm(float x, float sigma, float tau, float dt)
        {
            float a = (float)Math.Exp(-dt / tau);
            return a * x + sigma * (float)Math.Sqrt(1f - a * a) * Gauss();
        }

        // Intensity: 10 % of the mean wind + 0.4 m/s (thermals), stronger near the ground (urban roughness).
        public void Step(float wind, float agl, float airspeed, float dt)
        {
            float sigma = (0.10f * wind + 0.4f) * (agl < 60f ? 1f + 0.8f * (1f - Math.Max(0f, agl) / 60f) : 1f);
            float tau = Atmo.Clamp(Atmo.Clamp(agl, 8f, 300f) / Math.Max(airspeed, 4f), 0.4f, 8f);
            u = Gm(u, sigma, tau, dt);
            v = Gm(v, sigma, tau, dt);
            w = Gm(w, sigma * 0.7f, tau * 0.6f, dt);
            gp = Gm(gp, sigma * 0.08f, 0.6f, dt);
            gr = Gm(gr, sigma * 0.08f, 0.6f, dt);
            vrs = Gm(vrs, 1f, 0.25f, dt);
            Gust = new V3(u, v, w);
            PitchGrad = gp;
            RollGrad = gr;
        }
    }

    public struct Pilot
    {
        public float Fwd, Turn, Vert;
        public bool Present;
    }

    public struct State
    {
        public Basis B;
        public V3 Pos, Vel, Omega, Wind;    // world; Omega in rad/s; game mean wind (at 10 m)
        public float Agl, Rho, AirC;        // Agl = underside of the body / ground
        public float[] PodAgl;              // height of each rotor above the ground or water
        public bool OnGround;
    }

    // Fly-by-wire controls: ASSISTED law (ground speed, vertical speed, position and altitude hold,
    // envelope protections) or MANUAL (direct attitude and collective); geometric attitude loop on SO(3).
    public sealed class FlightComputer
    {
        public bool Manual;
        public V3 HeadRef;
        public string Law = "";
        private bool init, holdPos, holdAlt;
        private V3 anchor;
        private float altHold, vzI;

        public void Reset() { init = false; holdPos = false; holdAlt = false; vzI = 0f; }

        private static V3 LimitTilt(V3 u, float tilt)
        {
            if (V3.Dot(u, V3.Up) >= (float)Math.Cos(tilt)) return u;
            V3 h = u.Flat().Normalized();
            return h * (float)Math.Sin(tilt) + V3.Up * (float)Math.Cos(tilt);
        }

        private static V3 Yaw(V3 v, float a)
        {
            float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
            return new V3(v.X * c - v.Y * s, v.X * s + v.Y * c, 0f);
        }

        public void Command(KitSpec s, KitConfig c, ref State st, Pilot p, V3 aeroW, float maxThrust, float dt, out float thrust, out V3 tau)
        {
            const float g = Atmo.G;
            float m = s.MassKg;
            Basis b = st.B;
            V3 fwd = b.Y.Flat();
            if (fwd.Length() < 0.2f) fwd = V3.Cross(V3.Up, b.X).Flat();
            fwd = fwd.Normalized();
            if (!init) { HeadRef = fwd; init = true; }
            V3 vH = st.Vel.Flat();
            float speed = vH.Length();
            bool manual = Manual && p.Present;
            float tilt = (manual ? c.TiltManual : c.TiltAssisted) * Atmo.Deg;
            float yawMax = c.YawRate * Atmo.Deg;
            if (!manual && speed > 8f) yawMax = Math.Min(yawMax, 0.9f * g * (float)Math.Tan(tilt) / speed);
            float psiDot = p.Present ? -p.Turn * yawMax : 0f;
            V3 upDes;
            float t;
            if (!manual)
            {
                V3 aH = V3.Zero;
                bool idle = !p.Present || (Math.Abs(p.Fwd) < 0.05f && Math.Abs(p.Turn) < 0.05f);
                if (st.OnGround) { holdPos = false; psiDot = 0f; }
                else
                {
                    float sp = p.Present ? (p.Fwd >= 0f ? p.Fwd * c.MaxSpeed : p.Fwd * c.MaxBack) : 0f;
                    V3 vCmd = HeadRef * sp;
                    if (idle && speed < 3f) { if (!holdPos) { anchor = st.Pos; holdPos = true; } }
                    else if (!idle) holdPos = false;
                    aH = (vCmd - vH) * 1.6f;
                    if (holdPos)
                    {
                        V3 e = (anchor - st.Pos).Flat();
                        float el = e.Length();
                        if (el > 10f) e = e * (10f / el);
                        aH = aH + e * 0.4f;
                    }
                    float aMax = g * (float)Math.Tan(tilt), al = aH.Length();
                    if (al > aMax) aH = aH * (aMax / al);
                }
                float vert = p.Present ? p.Vert : 0f, vz;
                if (Math.Abs(vert) > 0.05f) { vz = vert > 0f ? vert * c.MaxClimb : vert * c.MaxDescent; holdAlt = false; }
                else
                {
                    if (!holdAlt) { altHold = st.Pos.Z; holdAlt = true; }
                    vz = Atmo.Clamp((altHold - st.Pos.Z) * 0.8f, -2f, 2f);
                }
                if (!p.Present) { vz = -1.5f; holdAlt = false; }     // pilot absent: slow descent and landing
                if (st.OnGround) holdAlt = false;
                // flare: never faster than what braking at 0.4 g stops before the ground (fast descent without crash)
                if (vz < 0f) vz = Math.Max(vz, -(0.4f + (float)Math.Sqrt(0.8f * g * Math.Max(0f, st.Agl - 1f))));
                if (st.OnGround && vz <= 0.05f) { thrust = 0f; tau = V3.Zero; Law = "GROUND"; HeadRef = fwd; vzI = 0f; return; }
                // integral term: compensates what the computer ignores (thrust loss in climb, ground effect, density)
                float ez = vz - st.Vel.Z;
                if (!st.OnGround) vzI = Atmo.Clamp(vzI + ez * 0.6f * dt, -3f, 3f);
                float az = Atmo.Clamp(ez * 2.5f + vzI, -0.9f * g, 1.5f * g);
                V3 fDes = new V3(aH.X * m, aH.Y * m, (az + g) * m) - aeroW;
                upDes = LimitTilt(fDes.Normalized(), tilt);
                t = V3.Dot(fDes, b.Z);
                Law = holdPos ? "HOLD" : "ASSISTED";
            }
            else
            {
                float pitch = p.Fwd * tilt, roll = p.Turn * tilt;
                V3 r = V3.Cross(HeadRef, V3.Up);
                upDes = (HeadRef * (float)Math.Sin(pitch) + r * (float)Math.Sin(roll)
                    + V3.Up * ((float)Math.Cos(pitch) * (float)Math.Cos(roll))).Normalized();
                psiDot = -g * (float)Math.Tan(roll) / Math.Max(speed, 10f);   // coordinated turn
                // direct collective: full up = maximum available thrust (minus 5 % for control), down = 40 % of weight
                float full = Math.Max(0.6f, 0.95f * maxThrust / (m * g) - 1f);
                t = m * g * (1f + (p.Vert > 0f ? full : 0.6f) * p.Vert) / Math.Max(0.5f, V3.Dot(b.Z, V3.Up));
                holdPos = false;
                holdAlt = false;
                if (st.OnGround && p.Vert <= 0.05f) { thrust = 0f; tau = V3.Zero; Law = "GROUND"; HeadRef = fwd; return; }
                Law = "MANUAL";
            }
            HeadRef = Yaw(HeadRef, psiDot * dt).Normalized();
            if (V3.Dot(HeadRef, fwd) < 0.9f) HeadRef = (HeadRef + (fwd - HeadRef) * Math.Min(1f, 2f * dt)).Normalized();
            thrust = Atmo.Clamp(t, 0f, maxThrust);
            // Attitude: error e = 1/2 vee(Rd'R - R'Rd) (Lee, Leok, McClamroch), torques = J alpha + w x Jw.
            V3 zd = upDes, xd = V3.Cross(HeadRef, zd).Normalized();
            if (xd.Length() < 0.5f) xd = b.X;
            V3 yd = V3.Cross(zd, xd);
            V3 e3 = new V3(0.5f * (V3.Dot(zd, b.Y) - V3.Dot(yd, b.Z)), 0.5f * (V3.Dot(xd, b.Z) - V3.Dot(zd, b.X)),
                0.5f * (V3.Dot(yd, b.X) - V3.Dot(xd, b.Y)));
            V3 w = b.ToBody(st.Omega), ew = w - b.ToBody(new V3(0f, 0f, psiDot));
            V3 alpha = new V3(-9f * e3.X - 5.7f * ew.X, -9f * e3.Y - 5.7f * ew.Y, -4f * e3.Z - 3.4f * ew.Z);
            V3 jw = new V3(s.Jx * w.X, s.Jy * w.Y, s.Jz * w.Z);
            tau = new V3(s.Jx * alpha.X, s.Jy * alpha.Y, s.Jz * alpha.Z) + V3.Cross(w, jw);
            if (st.OnGround) tau.Z = 0f;   // on the ground, the tires hold the heading
        }
    }

    public sealed class Airframe
    {
        public readonly KitSpec S;
        public readonly KitConfig C;
        public readonly Rotor[] R = new Rotor[4];
        public readonly Battery Batt;
        public readonly FlightComputer Fc = new FlightComputer();
        public readonly Turbulence Turb;
        public bool Armed, ChuteOut, NoWear;   // NoWear: unbreakable kit (motors heat up and derate, without burning out)
        public bool InfiniteEnergy;            // unlimited battery: always full and cold (voltage and current are still computed)
        public float ChuteT, TotalThrust, ElecW, MaxThrust, Airspeed, VrsMax, GeMax, CmdThrust;
        public V3 AeroWorld;
        public string Event = "";              // motor failure detected during the last step (log / alert)
        private readonly float[] nCmd = new float[4], podMax = new float[4], tMix = new float[4];
        private readonly bool[] fixedPod = new bool[4];

        public Airframe(KitSpec s, KitConfig c, float tempC, int seed)
        {
            S = s;
            C = c;
            for (int i = 0; i < 4; i++) R[i] = new Rotor { MotorC = tempC };
            Batt = new Battery(s, tempC);
            Turb = new Turbulence(seed);
            MaxThrust = 4f * s.TmaxPod;
        }

        // Initial state in hover (tests).
        public void Prime()
        {
            Armed = true;
            for (int i = 0; i < 4; i++) { R[i].N = S.HoverN; R[i].Thrust = S.Weight / 4f; }
        }

        public void DeployChute() { if (!ChuteOut) { ChuteOut = true; ChuteT = 0f; Armed = false; } }

        public V3 AngularAccel(V3 tauB, V3 w)
        {
            V3 net = tauB - V3.Cross(w, new V3(S.Jx * w.X, S.Jy * w.Y, S.Jz * w.Z));
            return new V3(net.X / S.Jx, net.Y / S.Jy, net.Z / S.Jz);
        }

        public static float MotorDerate(float c) { return c < 140f ? 1f : Math.Max(0.4f, 1f - (c - 140f) / 50f); }

        // One simulation step: returns the total force (world, WITHOUT gravity) and the torque (body).
        public void Step(ref State st, Pilot p, float dt, out V3 forceWorld, out V3 torqueBody)
        {
            Event = "";
            float rr = st.Rho / Atmo.Rho0;
            float windSpeed = st.Wind.Length();
            Turb.Step(windSpeed, st.Agl, Airspeed, dt);
            V3 air = st.Wind * Atmo.WindFactor(st.Agl) + Turb.Gust;
            V3 vAirW = st.Vel - air;
            Airspeed = vAirW.Length();
            V3 vAir = st.B.ToBody(vAirW), w = st.B.ToBody(st.Omega);

            V3 f, t;
            BodyAero(vAir, w, st.Rho, out f, out t);
            AeroWorld = st.B.ToWorld(f);

            bool active = Armed && !ChuteOut;
            float thrust = 0f;
            V3 tau = V3.Zero;
            if (active) Fc.Command(S, C, ref st, p, AeroWorld, MaxThrust, dt, out thrust, out tau);
            CmdThrust = thrust;
            Mix(thrust, tau, rr);
            float yawSum = 0f;
            for (int i = 0; i < 4; i++) yawSum += S.YawAuth[i];
            float uYaw = thrust > 0.05f * S.Weight ? Atmo.Clamp(tau.Z / (yawSum * thrust / 4f), -1f, 1f) : 0f;

            float demand = 0f;
            VrsMax = 0f;
            GeMax = 1f;
            for (int i = 0; i < 4; i++)
            {
                Rotor r = R[i];
                float target = active ? Math.Max(nCmd[i], thrust > 0f ? 0f : 0.22f) : 0f;
                if (r.Lost) target = 0f;
                float tc = target > r.N ? C.SpoolUp : C.SpoolDown;
                r.N += (target - r.N) * (1f - (float)Math.Exp(-dt / tc));
                V3 hub = vAir + V3.Cross(w, S.Pod[i]);
                hub.Z -= Turb.RollGrad * S.Pod[i].X + Turb.PitchGrad * S.Pod[i].Y;
                float vAx = hub.Z, vEdge = (float)Math.Sqrt(hub.X * hub.X + hub.Y * hub.Y);
                float vh = (float)Math.Sqrt(Math.Max(r.Thrust, 0.05f * S.TmaxPod) / (2f * st.Rho * S.DiskArea));
                r.Vh = vh;
                float fa = Atmo.Clamp(1f - vAx / (0.35f * C.TipSpeed * Math.Max(r.N, 0.3f)), 0.3f, 1.25f);
                float mu = vEdge / vh, fe = 1f + 0.10f * mu * mu / (1f + mu * mu);
                float z = Math.Max(0.5f, (st.PodAgl != null ? st.PodAgl[i] : 99f) / S.RotorR);
                float ge = z < 5f ? 1f / (1f - 1f / (16f * z * z)) : 1f;
                ge = 1f + (ge - 1f) * (float)Math.Exp(-vEdge / vh);
                r.Ge = ge;
                float rd = -vAx / vh;
                float bell = rd <= 0.25f || rd >= 1.6f ? 0f : rd < 0.75f ? (rd - 0.25f) / 0.5f : (1.6f - rd) / 0.85f;
                r.Vrs = Fc.Manual ? bell * Math.Max(0f, 1f - mu / 0.6f) : 0f;   // ASSISTED: fast descent without vortex ring state (easy-flying design choice)
                float fv = 1f - 0.30f * r.Vrs + 0.15f * r.Vrs * Turb.VrsNoise * (i == 0 || i == 3 ? 1f : -1f);
                r.Thrust = S.TmaxPod * rr * r.N * r.N * fa * fe * ge * fv * r.Health * r.Share;
                float vhNow = (float)Math.Sqrt(Math.Max(r.Thrust, 1f) / (2f * st.Rho * S.DiskArea));
                float vi = vhNow;
                for (int k = 0; k < 6; k++)
                    vi = 0.5f * vi + 0.5f * vhNow * vhNow / Math.Max(0.3f * vhNow, (float)Math.Sqrt(vEdge * vEdge + (vAx + vi) * (vAx + vi)));
                float pInd = C.InducedFactor * r.Thrust * Math.Max(vAx + vi, 0.25f * vhNow);
                float muTip = Math.Min(0.5f, vEdge / (C.TipSpeed * Math.Max(r.N, 0.2f)));
                float nr = r.N / S.HoverN;
                float p0 = S.ProfilePod * nr * nr * nr * rr * (1f + 4.6f * muTip * muTip) * (r.Motors > 0 ? 1f : 0f) / Math.Max(0.4f, r.Health);
                r.ShaftW = pInd + p0;
                r.ElecW = r.ShaftW * (1f + S.MotorLossShare);
                demand += r.ElecW;
                if (r.Vrs > VrsMax) VrsMax = r.Vrs;
                if (ge > GeMax) GeMax = ge;
            }

            // Power limits: battery (voltage, peak current, BMS) then motors (rated power, temperature).
            float battMax = Batt.MaxPowerW();
            float k0 = demand > battMax ? battMax / demand : 1f;
            V3 sideSum = V3.Zero;
            TotalThrust = 0f;
            ElecW = 1500f;  // avionics, cooling, pumps
            for (int i = 0; i < 4; i++)
            {
                Rotor r = R[i];
                float cap = Math.Min(k0 * r.ElecW, S.RatedPod * (1f + S.MotorLossShare) * MotorDerate(r.MotorC) * r.Share);
                if (r.ElecW > cap && r.ElecW > 1f)
                {
                    float ratio = cap / r.ElecW, nScale = (float)Math.Pow(ratio, 1.0 / 3.0);
                    r.N *= nScale;
                    r.Thrust *= nScale * nScale;
                    r.ShaftW *= ratio;
                    r.ElecW = cap;
                }
                r.Rpm = r.N * S.MaxRpm;
                float loss = r.ElecW - r.ShaftW;
                float ua = S.MotorCoolWK * (0.3f + 0.7f * r.N + 0.02f * Math.Min(Airspeed, 40f));
                r.MotorC += (loss - ua * (r.MotorC - st.AirC)) * dt / S.MotorHeatCap;
                if (!NoWear && r.MotorC > 185f && r.Motors > 0) { r.Motors--; r.MotorC = 160f; Event = "MOTOR " + (i + 1) + " BURNED OUT"; }

                V3 hub = vAir + V3.Cross(w, S.Pod[i]);
                V3 edge = new V3(hub.X, hub.Y, 0f);
                V3 hF = edge * (-0.06f * r.Thrust / Math.Max(r.Vh, 8f));
                float hl = hF.Length();
                if (hl > 0.15f * r.Thrust) hF = hF * (0.15f * r.Thrust / hl);
                V3 fi = new V3(hF.X, hF.Y, r.Thrust);
                f = f + fi;
                t = t + V3.Cross(S.Pod[i], fi);
                t.Z += uYaw * S.YawAuth[i] * r.Thrust;
                if (r.Motors == 1) t.Z += (i == 0 || i == 3 ? 1f : -1f) * S.YawArm * r.Thrust;
                TotalThrust += r.Thrust;
                ElecW += r.ElecW;
            }
            Batt.Draw(ElecW, dt, st.AirC);
            if (InfiniteEnergy) { Batt.Soc = 1f; Batt.TempC = Math.Min(Batt.TempC, st.AirC); }

            float hoverHere = S.HoverElecW / (float)Math.Sqrt(Math.Max(0.3f, rr));
            float maxPods = 0f;
            for (int i = 0; i < 4; i++) maxPods += S.TmaxPod * rr * R[i].Share * R[i].Health;
            MaxThrust = Math.Min(maxPods, S.Weight * (float)Math.Pow(Math.Max(0f, Batt.MaxPowerW()) / hoverHere, 2.0 / 3.0));

            if (ChuteOut)
            {
                ChuteT += dt;
                float open = ChuteT < 0.8f ? 0f : Math.Min(1f, (ChuteT - 0.8f) * (ChuteT - 0.8f) / 4.84f); // rocket 0.8 s, inflation 2.2 s
                V3 at = new V3(0f, 0f, S.ChuteZ);
                V3 vc = vAir + V3.Cross(w, at);
                V3 fc = vc * (-0.5f * st.Rho * S.ChuteCdA * open * vc.Length());
                f = f + fc;
                t = t + V3.Cross(at, fc);
            }
            forceWorld = st.B.ToWorld(f);
            torqueBody = t;
        }

        // Body: quadratic drag per axis, underbody lift (angle of attack), pitch-up moment, damping.
        private void BodyAero(V3 v, V3 w, float rho, out V3 f, out V3 t)
        {
            float q = 0.5f * rho;
            f = new V3(-q * S.CdAx * v.X * Math.Abs(v.X), -q * S.CdAy * v.Y * Math.Abs(v.Y), -q * S.CdAz * v.Z * Math.Abs(v.Z));
            t = V3.Zero;
            float vyz = (float)Math.Sqrt(v.Y * v.Y + v.Z * v.Z);
            if (vyz > 3f && v.Y > 0f)
            {
                float alpha = (float)Math.Atan2(-v.Z, v.Y);
                float lift = q * vyz * vyz * S.LiftArea * Atmo.Clamp(0.05f + 1.1f * alpha, -0.5f, 0.5f);
                f = f + V3.Cross(new V3(1f, 0f, 0f), new V3(0f, v.Y, v.Z)).Normalized() * lift;
                t.X += lift * 0.12f * S.L;
            }
            float k = 0.03f * rho * S.L * S.L * S.L * S.L * S.W;
            t = t - new V3(k * w.X * Math.Abs(w.X), k * w.Y * Math.Abs(w.Y), k * w.Z * Math.Abs(w.Z));
        }

        // Fault-tolerant mixing: thrusts t_i such that sum = T and requested roll / pitch torques,
        // minimal deviation from equal distribution (least squares), constraints 0..max per active set.
        private void Mix(float thrust, V3 tau, float rr)
        {
            float sumMax = 0f;
            for (int i = 0; i < 4; i++)
            {
                podMax[i] = S.TmaxPod * rr * R[i].Share;
                fixedPod[i] = podMax[i] < 1f;
                tMix[i] = 0f;
                sumMax += podMax[i];
            }
            thrust = Math.Min(thrust, 0.92f * sumMax);   // 8 % margin reserved for control
            for (int pass = 0; pass < 5; pass++)
            {
                float cT = thrust, cX = tau.X, cY = tau.Y;
                int k = 0;
                float sy = 0f, sx = 0f, syy = 0f, sxx = 0f, sxy = 0f;
                for (int i = 0; i < 4; i++)
                {
                    V3 q = S.Pod[i];
                    if (fixedPod[i]) { cT -= tMix[i]; cX -= q.Y * tMix[i]; cY += q.X * tMix[i]; continue; }
                    k++;
                    sy += q.Y; sx -= q.X; syy += q.Y * q.Y; sxx += q.X * q.X; sxy -= q.X * q.Y;
                }
                if (k == 0) break;
                float pref = cT / k;
                float l0 = 0f, l1 = 0f, l2 = 0f;
                if (k >= 3)
                {
                    // (B B') lambda = c - B p ; B = rows [1, y, -x]
                    float d0 = cT - pref * k, d1 = cX - pref * sy, d2 = cY - pref * sx;
                    Solve3(k, sy, sx, syy, sxy, sxx, d0, d1, d2, out l0, out l1, out l2);
                }
                int worst = -1;
                float worstErr = 0f, worstVal = 0f;
                for (int i = 0; i < 4; i++)
                {
                    if (fixedPod[i]) continue;
                    V3 q = S.Pod[i];
                    float ti = pref + l0 + l1 * q.Y - l2 * q.X;
                    tMix[i] = ti;
                    float err = ti < 0f ? -ti : ti > podMax[i] ? ti - podMax[i] : 0f;
                    if (err > worstErr) { worstErr = err; worst = i; worstVal = ti < 0f ? 0f : podMax[i]; }
                }
                if (worst < 0) break;
                tMix[worst] = worstVal;
                fixedPod[worst] = true;
            }
            for (int i = 0; i < 4; i++)
            {
                float denom = S.TmaxPod * rr * R[i].Share;
                nCmd[i] = denom > 1f ? (float)Math.Sqrt(Atmo.Clamp(tMix[i], 0f, podMax[i]) / denom) : 0f;
            }
        }

        // Symmetric 3x3 system [[a,b,c],[b,d,e],[c,e,f]] x = r (Cramer).
        private static void Solve3(float a, float b, float c, float d, float e, float f, float r0, float r1, float r2,
            out float x0, out float x1, out float x2)
        {
            double det = a * (d * f - e * e) - b * (b * f - e * c) + c * (b * e - d * c);
            if (Math.Abs(det) < 1e-9) { x0 = r0 / Math.Max(1f, a); x1 = 0f; x2 = 0f; return; }
            x0 = (float)((r0 * (d * f - e * e) - b * (r1 * f - e * r2) + c * (r1 * e - d * r2)) / det);
            x1 = (float)((a * (r1 * f - e * r2) - r0 * (b * f - e * c) + c * (b * r2 - r1 * c)) / det);
            x2 = (float)((a * (d * r2 - r1 * e) - b * (b * r2 - r1 * c) + r0 * (b * e - d * c)) / det);
        }
    }
}
