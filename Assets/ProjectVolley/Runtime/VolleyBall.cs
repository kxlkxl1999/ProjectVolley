using System;
using UnityEngine;

namespace ProjectVolley
{
    /// <summary>Metres, seconds and radians. CourtView is visual only.</summary>
    public sealed class VolleyBall
    {
        public const float Radius = 0.105f;
        private const float Tick = 1f / 120f;
        private const float Skin = 0.00002f;
        internal const double Drag = 0.22;
        private static readonly Vector3 Gravity = new Vector3(0, -9.81f, 0);
        private bool air, rolling, touchingNet, ridingNet;
        private NetState net;
        internal NetState Net => net;
        private double elapsed;
        private bool floating;
        private double releaseTime;
        private Vector3 driftAxis;
        private const float WakeInterval = .2f;
        private Vector2[] wakeKnots;
        public Vector3 Position { get; private set; }
        public Vector3 Velocity { get; private set; }
        public Vector3 Spin { get; private set; }
        internal bool Air => air;
        public bool Landed { get; private set; }
        public Vector3 FirstLanding { get; private set; }
        public int NetHits { get; private set; }
        public float FlightTime => (float)elapsed;
        public float LandTime { get; private set; }

        public void Launch(Vector3 position, Vector3 velocity, Vector3 spin, bool air)
        {
            elapsed = 0;
            LandTime = 0;
            FirstLanding = Vector3.zero;
            net = default;
            NetHits = 0;
            Landed = false;
            this.air = air;
            Strike(position, velocity, spin);
        }

        public void Strike(Vector3 position, Vector3 velocity, Vector3 spin)
        {
            floating = false;
            Position = position;
            Velocity = velocity;
            Spin = spin;
            rolling = ridingNet = false;
            touchingNet = false;
        }

        // Low-spin wake movement is a smooth force, never a displacement
        // applied to a rendered ball. Same seed and inputs give the same flight.
        internal void FloatServe(Vector3 point, Vector3 velocity, int seed)
        {
            driftAxis = Vector3.Cross(Vector3.up,velocity).normalized;
            Strike(point,velocity,driftAxis*.35f);
            var rng = new System.Random(seed);
            if (wakeKnots == null) wakeKnots = new Vector2[14];
            Vector2 previous = Vector2.zero;
            for (int i=0; i<wakeKnots.Length; ++i)
            {
                // Alternating pressure changes, not a repeating sine. A first
                // difference limits cumulative side velocity during a long flight.
                var next = new Vector2((float)rng.NextDouble()*2-1,(float)rng.NextDouble()*2-1);
                wakeKnots[i] = next-previous;
                previous = next;
            }
            releaseTime = elapsed;
            floating = true;
        }

        private Vector3 Wake()
        {
            float t = (float)(elapsed-releaseTime);
            float strength = Mathf.SmoothStep(0,1,t/.12f)*Mathf.InverseLerp(4,12,Velocity.magnitude);
            float phase = t/WakeInterval;
            int i = Mathf.FloorToInt(phase);
            var force = Vector2.Lerp(wakeKnots[i%wakeKnots.Length],wakeKnots[(i+1)%wakeKnots.Length],
                Mathf.SmoothStep(0,1,phase-i));
            return (driftAxis*(force.x*2.85f) + Vector3.up*(force.y*3.35f))*strength;
        }

        // For v' = acceleration - drag * v, displacement is b * v0 + c * acceleration.
        // Evaluate the coefficients in double precision even for partial contact steps.
        internal static void Weights(float seconds, bool air, out float b, out float c)
        {
            double t = seconds;
            double travel = air ? (1.0 - Math.Exp(-Drag * t)) / Drag : t;
            b = (float)travel;
            c = (float)(air ? (t - travel) / Drag : t * t * 0.5);
        }

        public static Vector3 Aim(Vector3 from, Vector3 target, float seconds, bool air)
        {
            if (!(seconds > 0) || float.IsInfinity(seconds))
                throw new ArgumentOutOfRangeException(nameof(seconds));
            Weights(seconds, air, out float b, out float c);
            return (target - from - Gravity * c) / b;
        }

        public void Step(float dt)
        {
            if (dt < 0 || float.IsNaN(dt) || float.IsInfinity(dt))
                throw new ArgumentOutOfRangeException(nameof(dt));
            double left = dt;
            while (left > 0)
            {
                float h = (float)Math.Min(left, Tick);
                Advance(h);
                elapsed += h;
                net.time = (float)elapsed;
                left -= h;
            }
        }

        private void Advance(float h)
        {
            // Count a sustained brush against the tape once, including small solver bounces.
            if (!ridingNet && touchingNet &&
                (Mathf.Abs(Position.z - net.Offset(Position.x,Position.y).z) > Radius + 0.029f ||
                Position.y > 2.43f + Radius + 0.01f ||
                Position.y < 1.43f - Radius - 0.01f || Mathf.Abs(Position.x) > 4.8f + Radius + 0.01f))
                touchingNet = false;
            float remaining = h;
            // After a collision only integrate the unused fraction of the tick.
            for (int i = 0; i < 6 && remaining > 0f; i++)
            {
                float now = (float)(elapsed + h - remaining);
                if (ridingNet)
                {
                    remaining -= FollowNet(now,remaining);
                    continue;
                }
                bool aero = air && !rolling;
                Vector3 a = rolling ? Vector3.zero : Gravity;
                if (aero) a += 0.004f * Vector3.Cross(Spin, Velocity);
                if (aero && floating) a += Wake();
                Weights(remaining, aero, out float b, out float c);
                Vector3 delta = Velocity * b + a * c;
                Hit hit = Sweep(Position, delta, now, remaining);
                float used = remaining * hit.Fraction;
                Position += delta * hit.Fraction;
                Weights(used, aero, out b, out _);
                Velocity += (a - Velocity * (aero ? (float)Drag : 0f)) * b;
                if (aero) Spin *= (float)Math.Exp(-0.13 * used);
                remaining -= used;
                if (hit.Kind == Surface.None) break;
                floating = false;
                Resolve(hit, (float)(elapsed + h - remaining));
            }

            if (rolling)
            {
                float speed = Velocity.magnitude;
                Velocity = speed <= 1.3f * h ? Vector3.zero : Velocity * (1 - 1.3f * h / speed);
                Spin = Vector3.Cross(Vector3.up, Velocity) / Radius;
            }
        }

        // While pressed into the cords the ball can slide and fall along
        // the mesh, but its normal displacement is constrained to the net.
        private float FollowNet(float time, float remaining)
        {
            ref var wave = ref net.recent;
            float step = Mathf.Clamp(wave.End-time,0,remaining);
            float age = time-wave.start;
            var n = wave.normal;
            Vector3 along = Vector3.ProjectOnPlane(Velocity,n);
            Vector3 gravity = Vector3.ProjectOnPlane(Gravity,n);
            Weights(step,air,out float b,out float c);
            var slide = along*b + gravity*c;
            var before = net.previous.Offset(wave.point.x,wave.point.y,time);
            wave.point += new Vector2(slide.x,slide.y);
            var after = net.previous.Offset(wave.point.x,wave.point.y,time+step);
            float carry = Vector3.Dot(after-before,n);
            Position += slide + n*(carry - wave.Depth(age+step)+wave.Depth(age));
            float rate = step < 1e-6f ? 0 : carry/step;
            Velocity = along + (gravity - along*(air ? (float)Drag : 0))*b + n*(rate-wave.Rate(age+step));
            if (air) Spin *= (float)Math.Exp(-.13*step);
            ridingNet = wave.End-time > step + 1e-6f;
            return step;
        }

        private enum Surface { None, Floor, Wall, Mesh, Tape, Post }

        private struct Hit
        {
            public Surface Kind;
            public Vector3 Normal;
            public float Fraction;
            public float Push;
            public float NetRate;

            public void Plane(float gap, float travel, Vector3 normal, Surface kind)
            {
                if (travel >= 0 || gap + travel > Skin) return;
                float t = Mathf.Clamp01(gap / -travel);
                if (t > Fraction) return;
                Kind = kind;
                Normal = normal;
                Fraction = t;
                Push = Skin + Mathf.Max(0, -gap);
            }

            // Sweep the centre against a rounded box. Each supporting plane gives
            // a lower bound on impact time, even if a whole obstacle fits in one tick.
            public void Box(Vector3 p, Vector3 delta, Vector3 extents, Surface kind)
            {
                float t = 0f;
                for (int i = 0; i < 12 && t <= Fraction; i++)
                {
                    Vector3 q = p + delta * t;
                    Vector3 offset = q - new Vector3(
                        Mathf.Clamp(q.x, -extents.x, extents.x),
                        Mathf.Clamp(q.y, -extents.y, extents.y),
                        Mathf.Clamp(q.z, -extents.z, extents.z));
                    float distance = offset.magnitude;
                    if (distance < 1e-7f) return;
                    Vector3 normal = offset / distance;
                    float approach = -Vector3.Dot(normal, delta);
                    if (approach <= 0) return;
                    float gap = distance - Radius;
                    if (gap <= Skin)
                    {
                        Fraction = t;
                        Normal = normal;
                        Push = Skin + Mathf.Max(0, -gap);
                        Kind = kind;
                        return;
                    }
                    t += gap / approach;
                }
            }
        }

        private Hit Sweep(Vector3 p, Vector3 d, float time, float step)
        {
            Hit hit = new Hit { Fraction = 1f };
            // The court lines are painted marks. Only the hall walls stop an outside save.
            hit.Plane(p.y - Radius, d.y, Vector3.up, Surface.Floor);
            hit.Plane(10f - Radius - p.y, -d.y, Vector3.down, Surface.Wall);
            hit.Plane(11.26f - Radius - p.x, -d.x, Vector3.left, Surface.Wall);
            hit.Plane(11.26f - Radius + p.x, d.x, Vector3.right, Surface.Wall);
            hit.Plane(15.8f - Radius - p.z, -d.z, Vector3.back, Surface.Wall);
            hit.Plane(15.8f - Radius + p.z, d.z, Vector3.forward, Surface.Wall);
            if (Mathf.Abs(p.z) > Mathf.Abs(d.z) + (net.Active ? .68f : .25f)) return hit;

            // On a second contact sweep relative to the moving net patch.
            Vector3 relative = p, travel = d;
            if (net.Active)
            {
                var offset = net.Offset(p.x,p.y,time);
                relative -= offset;
                travel += offset-net.Offset(p.x+d.x,p.y+d.y,time+step);
            }
            hit.Box(relative - new Vector3(0, 1.92f, 0), travel, new Vector3(4.8f, 0.44f, 0.004f), Surface.Mesh);
            hit.Box(relative - new Vector3(0, 2.395f, 0), travel, new Vector3(4.8f, 0.035f, 0.011f), Surface.Tape);
            hit.Box(relative - new Vector3(0, 1.455f, 0), travel, new Vector3(4.8f, 0.025f, 0.009f), Surface.Tape);
            for (int side = -1; side <= 1; side += 2)
            {
                float x = 5.2f * side;
                hit.Box(p - new Vector3(x, 1.05f, 0), d, new Vector3(0.135f, 1.05f, 0.135f), Surface.Post);
                hit.Box(p - new Vector3(x, 2.33f, 0), d, new Vector3(0.045f, 0.23f, 0.045f), Surface.Post);
            }
            if (net.Active && (hit.Kind == Surface.Mesh || hit.Kind == Surface.Tape))
                hit.NetRate = Vector3.Dot(d-travel,hit.Normal)/step;
            return hit;
        }

        private void Resolve(Hit hit, float time)
        {
            Vector3 n = hit.Normal;
            Position += n * hit.Push;
            bool floor = hit.Kind == Surface.Floor;
            bool onNet = hit.Kind == Surface.Mesh || hit.Kind == Surface.Tape;
            if (onNet && !touchingNet)
            {
                NetHits++;
                touchingNet = true;
            }
            if (floor)
            {
                Position = new Vector3(Position.x, Radius, Position.z);
                if (!Landed)
                {
                    FirstLanding = Position;
                    LandTime = time;
                    Landed = true;
                }
            }

            float incoming = hit.NetRate-Vector3.Dot(Velocity, n);
            if (incoming <= 0) return;
            float restitution = floor ? 0.65f : hit.Kind == Surface.Mesh ? 0.12f :
                hit.Kind == Surface.Tape ? 0.38f : 0.48f;
            Vector3 tangent = Velocity + n * (incoming-hit.NetRate);
            // Approximate rough-contact impulse for a thin spherical shell.
            Vector3 slip = tangent - Radius * Vector3.Cross(Spin, n);
            Vector3 correction = Vector3.ClampMagnitude(slip * 0.4f, incoming * (onNet ? 0.45f : 0.22f));
            Spin += 1.5f / Radius * Vector3.Cross(n, correction);
            var patch = Position-n*Radius;
            if (onNet && incoming > .4f && Mathf.Abs(patch.x)<4.775f)
            {
                net.previous = net.recent;
                net.recent = NetState.Pulse.Create(time,patch,n,incoming,
                    (tangent-correction).magnitude,hit.Kind == Surface.Tape);
                Velocity -= correction;
                ridingNet = true;
                return;
            }
            Velocity = tangent - correction + n * (incoming * restitution + hit.NetRate);
            // A box has a perfectly level top. Bias near-rest contact off that tiny
            // flat spot to mimic a rounded tape, choosing +Z only for an exact tie.
            if (hit.Kind == Surface.Tape && n.y > 0.99f && incoming < 0.4f &&
                Mathf.Abs(Velocity.z) < 0.10f)
            {
                float side = Mathf.Abs(Velocity.z) > 0.001f ? Velocity.z : Position.z;
                Velocity = new Vector3(Velocity.x, Velocity.y, side < 0 ? -0.10f : 0.10f);
            }
            if (floor && Velocity.y < 0.40f) rolling = true;
            if (rolling) Velocity = new Vector3(Velocity.x, 0, Velocity.z);
        }

        public static void Verify()
        {
            var ball = new VolleyBall();
            void Check(bool ok, string test)
            {
                if (!ok) throw new InvalidOperationException("VolleyBall verification failed: " + test);
            }

            Vector3 from = new Vector3(0, 3, 1);
            Vector3 serve = new Vector3(0,3,-9), fast = new Vector3(0,4,18);
            Vector3 Fly(float spin, int? seed = null)
            {
                ball.Launch(serve,fast,Vector3.right*spin,true);
                if (seed.HasValue) ball.FloatServe(serve,fast,seed.Value);
                for (int i=0; i<54; i++) ball.Step(Tick);
                return ball.Position;
            }
            var flat = Fly(0);
            Check(Fly(69).y < flat.y-.35f && Fly(40).y > Fly(69).y, "topspin drop");
            var floater = Fly(0,24);
            Check(floater == Fly(0,24) && Mathf.Abs(floater.x) < .25f &&
                Vector3.Distance(floater,Fly(0,938))>.01f, "repeatable low spin wake");
            float sideways = 0, vertical = 0;
            for (int seed=0; seed<16; ++seed)
            {
                var offset = Fly(0,seed)-flat;
                sideways = Mathf.Max(sideways,Mathf.Abs(offset.x));
                vertical = Mathf.Max(vertical,Mathf.Abs(offset.y));
            }
            Check(sideways>.025f && vertical>.025f && sideways<.32f && vertical<.36f, "two-axis float wake");
            Vector3 target = new Vector3(0, Radius, -2.5f);
            foreach (bool drag in new[] { false, true })
            {
                Vector3 start = new Vector3(1, 2, -6);
                Vector3 end = new Vector3(2, 2, 8);
                ball.Launch(start, Aim(start, end, 1.2f, drag), Vector3.zero, drag);
                ball.Step(1.2f);
                Check((ball.Position - end).magnitude < 0.01f && !ball.Landed, "free-flight aim");
                ball.Launch(from, Aim(from, target, 0.8f, drag), Vector3.zero, drag);
                ball.Step(0.8f);
                Check(ball.Landed && ball.NetHits == 0 &&
                      (ball.FirstLanding - target).magnitude < 0.01f &&
                      Mathf.Abs(ball.LandTime - 0.8f) < 0.001f, "DEF-001 landing");
                ball.Step(12);
                Check(ball.Velocity.sqrMagnitude == 0 && ball.Spin.sqrMagnitude == 0, "rolling stop");
            }
            ball.Launch(new Vector3(0, 1.9f, -0.2f), Vector3.forward * 60f, Vector3.zero, false);
            ball.Step(Tick);
            Check(ball.NetHits == 1 && ball.Net.Active &&
                Mathf.Abs(ball.Position.z + Radius + .004f - ball.Net.Offset(0,ball.Position.y).z) < .001f,
                "high-speed ball remains on deforming mesh");
            ball.Step(4*Tick);
            Check(ball.NetHits == 1 && ball.Velocity.z < 0 && ball.Position.z < -Radius, "net release");
            ball.Strike(new Vector3(0, 2.50f, -0.2f), Vector3.forward * 50f, Vector3.zero);
            ball.Step(4*Tick);
            Check(ball.NetHits == 2 && ball.Velocity.y > 0, "top tape and retained stats");
            float Compression(float x,float y,float speed)
            {
                ball.Launch(new Vector3(x,y,-.2f),Vector3.forward*speed,Vector3.zero,false);
                float peak = 0;
                for (int i=0; i<25; i++)
                {
                    var before = ball.Net;
                    ball.Step(Tick);
                    var state = ball.Net;
                    float shift = state.Offset(x,y).z;
                    peak = Mathf.Max(peak,shift);
                    Check(state.Offset(-4.8f,y)==Vector3.zero && state.Offset(4.8f,y)==Vector3.zero,
                        "post attachments stay fixed");
                    Check(NetState.Lerp(before,state,1).Offset(x,y)==state.Offset(x,y),
                        "replay endpoint");
                }
                Check(ball.NetHits==1 && ball.Velocity.z<0 && ball.Velocity.z>-speed, "net damping");
                return peak;
            }
            float mesh = Compression(0,1.9f,20);
            Check(ball.Velocity.z > -1f && ball.Position.z > -.26f,$"hard mesh fall {ball.Position} {ball.Velocity}");
            Compression(0,2.4f,7);
            Check(ball.Velocity.z < -1.8f && ball.Velocity.z > -2.2f,$"tape return {ball.Velocity}");
            Check(mesh>.18f && mesh<.40f && mesh>Compression(0,1.9f,5) &&
                mesh>Compression(0,2.4f,20) && mesh>Compression(4.64f,1.9f,20),
                "tension and speed change compression");
            ball.Launch(new Vector3(0,1.9f,.2f),Vector3.back*20,Vector3.zero,false);
            Check(!ball.Net.Active,"reset net on re-feed");
            ball.Step(4*Tick);
            Check(ball.Net.Offset(0,1.9f).z<-.18f && ball.Net.Offset(2,1.9f)==Vector3.zero,
                "reverse direction and finite wave speed");
            ball.Step(11*Tick);
            Check(ball.Net.Offset(0,1.9f).z>.01f && ball.Net.Offset(2,1.9f).z<-.01f,
                "outward waves during recoil");
            ball.Step(2f);
            Check(!ball.Net.Active && ball.Net.Offset(0,1.9f)==Vector3.zero,"net settles");
            ball.Launch(new Vector3(0, 2.54f, 0), Vector3.zero, Vector3.zero, false);
            ball.Step(2);
            Check(ball.NetHits == 1 && ball.Landed, "roll off tape");
            ball.Launch(new Vector3(5.2f, 1, 0.3f), Vector3.back * 70f, Vector3.zero, false);
            ball.Step(Tick);
            Check(ball.NetHits == 0 && ball.Velocity.z > 0, "post sweep");
            ball.Launch(new Vector3(6, 0.2f, 5), Vector3.down * 40f, Vector3.zero, false);
            ball.Step(Tick);
            Check(ball.Landed && ball.Velocity.y > 0 && ball.FirstLanding.x > 4.5f, "outside floor");
        }
    }
}
