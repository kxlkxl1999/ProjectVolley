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
        internal bool Beach { get; set; }
        private bool air, rolling, touchingNet, ridingNet;
        // World X,Z, arrival on the ball's clock and splash strength. A
        // zero strength also describes a legacy replay or a dry ball.
        internal Vector4 Splash { get; private set; }
        internal bool InSea => Splash.w>0;
        private NetState net;
        internal NetState Net => net;
        private double elapsed;
        private bool floating;
        private double releaseTime;
        private Vector3 driftAxis;
        private float wakeScale;
        private const float WakeInterval = .2f;
        private Vector2[] wakeKnots;
        public Vector3 Position { get; private set; }
        public Vector3 Velocity { get; private set; }
        public Vector3 Spin { get; private set; }
        internal Quaternion Rotation { get; private set; } = Quaternion.Euler(13,44,-33);
        internal bool Air => air;
        public bool Landed { get; private set; }
        // Landed survives rebounds. The sound needs a new sand impact
        // in this step, not just any reversal of vertical velocity.
        internal float FloorSpeed { get; private set; }
        public Vector3 FirstLanding { get; private set; }
        public int NetHits { get; private set; }
        internal bool HitPost { get; private set; }
        internal bool HitRod => net.rod.wing!=0;
        public float FlightTime => (float)elapsed;
        public float LandTime { get; private set; }
        // A low dig and first floor contact can share a 120 Hz step.
        // Keep the incoming segment so a later floor bounce never wins
        // over an earlier fingertip, or supplies its upward velocity.
        internal Vector3 SweepEnd => pendingFloor ? beforeBounceEnd : Position;
        private bool pendingFloor,looseArc;
        private Vector3 beforeBounceEnd, beforeBounceVelocity, beforeBounceSpin;
        private float firstFloorAt;
        private float freeSeconds;
        private Vector3 freeSpeed, freeSlope, freeSpin;

        // The unconstrained sweep can meet a player on the way INTO the
        // equipment, or just after it. Keep the two intervals separate.
        private struct ObstacleStep
        {
            internal bool active,pocket;
            internal float at;
            internal Vector3 far,exit,velocity,spin;
            internal NetState netBefore;
            internal int hits;
        }
        private ObstacleStep obstacle;
        internal bool SplitFlight => obstacle.active;
        internal float SplitTime => obstacle.at;
        internal Vector3 IncomingEnd => obstacle.far;
        internal Vector3 ExitPoint => obstacle.exit;
        internal void InterceptBeforeObstacle()
        {
            net=obstacle.netBefore;
            net.time=(float)elapsed;
            NetHits=obstacle.hits;
            FloorSpeed=0;
            HitPost=ridingNet=touchingNet=pendingFloor=obstacle.active=false;
        }
        internal Vector3 SpinAt(float fraction)
        {
            if(obstacle.active && fraction>=obstacle.at)
                return obstacle.spin*(float)Math.Exp(-.13*(fraction-obstacle.at)*lastStep);
            if (freeSeconds<=0) return Spin;
            return air ? freeSpin*(float)Math.Exp(-.13*Mathf.Clamp01(fraction)*freeSeconds) : freeSpin;
        }
        // Same acceleration and exact drag integral as the step below.
        // The incoming free segment ends at the obstacle, then the
        // tangent is carried by the mesh until the pocket unloads.
        internal Vector3 IncomingAt(float fraction)
        {
            if(obstacle.active && fraction>=obstacle.at)
            {
                float age=(fraction-obstacle.at)*lastStep;
                float u=Mathf.InverseLerp(obstacle.at,1,fraction);
                var v=Vector3.Lerp(obstacle.velocity,Velocity,u);
                if(!obstacle.pocket || net.recent.duration<=0)return v;
                var pulse=net.recent;
                float span=(1-obstacle.at)*lastStep;
                float rate=Mathf.Lerp(pulse.speed,pulse.Rate(Mathf.Min(span,pulse.duration)),u);
                return v+pulse.normal*(rate-pulse.Rate(Mathf.Min(age,pulse.duration)));
            }
            if (freeSeconds<=0) return Velocity;
            Weights(Mathf.Clamp01(fraction)*freeSeconds,air,out var b,out _);
            return freeSpeed+freeSlope*b;
        }
        internal bool BeforeFloor(float fraction)
        {
            if (!pendingFloor) return true;
            if (fraction>=firstFloorAt) return false;
            pendingFloor=false;
            Splash=default;
            Landed=false;
            FloorSpeed=0;
            LandTime=0;
            FirstLanding=Vector3.zero;
            Position=beforeBounceEnd;
            Velocity=beforeBounceVelocity;
            // A passive shoe brush carries incoming spin. The discarded
            // floor impact must not add frictional spin to that rebound.
            Spin=beforeBounceSpin;
            return true;
        }

        public void Launch(Vector3 position, Vector3 velocity, Vector3 spin, bool air)
        {
            elapsed = 0;
            Rotation=Quaternion.Euler(13,44,-33);
            arcCount=0;
            obstacle.active=pendingFloor=looseArc=false;
            LandTime = 0;
            FirstLanding = Vector3.zero;
            net = default;
            NetHits = 0;
            HitPost = false;
            Landed = false;
            FloorSpeed=0;
            this.air = air;
            Strike(position, velocity, spin);
        }

        internal bool OnMesh => ridingNet && Position.y<2.43f && Mathf.Abs(net.recent.normal.z)>.5f;

        // A ball compressing the net can still be travelling into it.
        // Let the prediction finish the *same* wave before reading its exit.
        // The player's guide must follow the actual spin, serve wake and
        // moving net, including the air setting of a recorded training feed.
        // Wake samples are read-only during prediction. Launch owns new arcs.
        internal void PreviewFrom(VolleyBall ball)
        {
            Beach=ball.Beach;
            Launch(ball.Position,ball.Velocity,ball.Spin,ball.air);
            NetHits=ball.NetHits;
            elapsed=ball.elapsed;
            net=ball.net;
            ridingNet=ball.ridingNet;
            touchingNet=ball.touchingNet;
            floating=ball.floating;
            releaseTime=ball.releaseTime;
            driftAxis=ball.driftAxis;
            wakeScale=ball.wakeScale;
            wakeKnots=ball.wakeKnots;
        }

        internal void PredictFrom(VolleyBall ball)
        {
            Launch(ball.Position,ball.Velocity,ball.Spin,true);
            if(!ball.ridingNet && !ball.touchingNet)return;
            elapsed=ball.elapsed;
            net=ball.net;
            ridingNet=ball.ridingNet;
            touchingNet=ball.touchingNet;
        }

        public void Strike(Vector3 position, Vector3 velocity, Vector3 spin)
        {
            floating = false;
            Splash=default;
            Position = position;
            Velocity = velocity;
            Spin = spin;
            rolling = ridingNet = false;
            touchingNet = false;
        }

        // Refeeding an old trial preserves the recorded incoming trajectory.
        // A new touch ends that compatibility interval without resetting
        // the clock, net waves or partial-tick sweep data.
        internal void PlayStrike(Vector3 position, Vector3 velocity, Vector3 spin)
        {
            air = true;
            Strike(position, velocity, spin);
        }

        // Low-spin wake movement is a smooth force, never a displacement
        // applied to a rendered ball. Same seed and inputs give the same flight.
        internal void FloatServe(Vector3 point, Vector3 velocity, int seed, float scale = 1f,float spinRate=.35f)
        {
            driftAxis = Vector3.Cross(Vector3.up,velocity).normalized;
            wakeScale = scale;
            Strike(point,velocity,driftAxis*spinRate);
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

        // A hand sweep localises the hit inside the last integrated tick.
        // Replace its tail, including drag and spin, without counting time twice.
        internal void ContinueStrike(float seconds)
        {
            if (seconds<=0) return;
            // Discard only the replaced tail. Its spin may include a floor
            // impulse that a fingertip actually intercepted on the way down.
            float cut=lastStep-seconds;
            for (int i=arcCount-1;i>=0;i--)
            {
                var arc=arcs[i];
                if (cut<arc.start && i>0) continue;
                Rotation=Turn(arc.pose,arc.omega,Mathf.Clamp(cut-arc.start,0,arc.span),arc.decay);
                break;
            }
            elapsed-=seconds;
            if (floating) releaseTime=elapsed;
            // BeforeFloor has already removed any superseded bounce.
            // A shoe on the outgoing arc must preserve a real impact.
            float retained=FloorSpeed;
            Step(seconds);
            FloorSpeed=Mathf.Max(retained,FloorSpeed);
        }

        // Angular velocity is in world radians/s. Integrate each interval
        // of constant axis, including the same exponential decay as Spin.
        internal static Quaternion Turn(Quaternion pose,Vector3 omega,float seconds,bool decay)
        {
            if (seconds<=0 || omega.sqrMagnitude<1e-12f) return pose;
            float integral=decay ? (float)((1-Math.Exp(-.13*seconds))/.13) : seconds;
            return (Quaternion.AngleAxis(omega.magnitude*integral*Mathf.Rad2Deg,omega)*pose).normalized;
        }

        private struct Arc
        {
            internal Quaternion pose;
            internal Vector3 omega,origin,velocity;
            internal float start,span;
            internal bool decay;
        }

        // One slot per iteration of Advance, reused on every tick. A second
        // brush in the same step only replays the most recent residual arc.
        private readonly Arc[] arcs=new Arc[6];
        private int arcCount;
        private float lastStep;
        private void RotateSegment(float remaining,float span,bool decay)
        {
            if (span<=0) return;
            var omega=Spin;
            arcs[arcCount++]=new Arc { pose=Rotation,omega=omega,start=lastStep-remaining,
                origin=Position,velocity=Velocity,span=span,decay=decay };
            Rotation=Turn(Rotation,omega,span,decay);
        }

        // Once the score is final, the loose ball can still bounce against
        // the athlete. Sweep only the free arc AFTER the latest floor or
        // wall impact. Its velocity and spin cannot be borrowed from the
        // previous, downward arc, even on the first bounce frame.
        internal bool LooseArc(out Vector3 from,out float progress)
        {
            from=default;
            progress=1;
            if (!looseArc || arcCount==0 || InSea) return false;
            // IncomingAt below is now relative to this free segment only.
            obstacle.active=false;
            var arc=arcs[arcCount-1];
            pendingFloor=false;
            from=arc.origin;
            progress=Mathf.Clamp01(1-arc.span/Tick);
            freeSeconds=rolling ? 0 : arc.span;
            freeSpeed=arc.velocity;
            freeSpin=arc.omega;
            freeSlope=Gravity;
            if (arc.decay) freeSlope+=.004f*Vector3.Cross(arc.omega,arc.velocity)-(float)Drag*arc.velocity;
            return progress<.99999f;
        }

        private Vector3 Wake()
        {
            float t = (float)(elapsed-releaseTime);
            float strength = Mathf.SmoothStep(0,1,t/.12f)*Mathf.InverseLerp(4,12,Velocity.magnitude);
            float phase = t/WakeInterval;
            int i = Mathf.FloorToInt(phase);
            var force = Vector2.Lerp(wakeKnots[i%wakeKnots.Length],wakeKnots[(i+1)%wakeKnots.Length],
                Mathf.SmoothStep(0,1,phase-i));
            return (driftAxis*(force.x*2.85f) + Vector3.up*(force.y*3.35f))*(strength*wakeScale);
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

        // Unspun training feeds only. No contacts, wake or rolling.
        internal static Vector3 FeedTravel(Vector3 velocity, float seconds, bool air)
        {
            Weights(seconds, air, out float b, out float c);
            return velocity * b + Gravity * c;
        }

        public void Step(float dt)
        {
            if (dt < 0 || float.IsNaN(dt) || float.IsInfinity(dt))
                throw new ArgumentOutOfRangeException(nameof(dt));
            FloorSpeed=0;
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
            freeSeconds=0;
            lastStep=h;
            arcCount=0;
            obstacle.active=pendingFloor=looseArc=false;
            // Count a sustained brush against the tape once, including small solver bounces.
            if (!ridingNet && touchingNet &&
                (Mathf.Abs(Position.z - net.Offset(Position.x,Position.y).z) > Radius + 0.029f ||
                Position.y > 2.43f + Radius + 0.01f ||
                Position.y < 1.43f - Radius - 0.01f || Mathf.Abs(Position.x) > 4.8f + Radius + 0.01f))
                touchingNet = false;
            float groundedTime=0;
            float remaining = h;
            // After a collision only integrate the unused fraction of the tick.
            for (int i = 0; i < arcs.Length && remaining > 0f; i++)
            {
                float now = (float)(elapsed + h - remaining);
                if (Beach && Landed)
                {
                    // A roll can cross the shoreline without another bounce.
                    if(!InSea && rolling && Offshore(Position))EnterSea(now);
                    if(InSea)
                    {
                        Drift(remaining);
                        return;
                    }
                }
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
                bool split=Beach && i==0 && !Landed && !rolling &&
                    hit.Kind!=Surface.None && hit.Kind!=Surface.Floor;
                if(split)
                    obstacle=new ObstacleStep{ active=true,at=hit.Fraction,far=Position+delta,
                        netBefore=net,hits=NetHits };
                if (i==0 && !rolling && (split || hit.Kind==Surface.None || hit.Kind==Surface.Floor))
                {
                    freeSpeed=Velocity;
                    freeSpin=Spin;
                    freeSlope=a-Velocity*(aero ? (float)Drag : 0);
                    freeSeconds=h;
                }
                if (!Landed && hit.Kind==Surface.Floor)
                {
                    // A save drill has an unobstructed final incoming step.
                    firstFloorAt=i==0 ? hit.Fraction : 0;
                    beforeBounceEnd=Position+delta;
                    pendingFloor=true;
                }
                looseArc=hit.Kind==Surface.None;
                float used = remaining * hit.Fraction;
                if(rolling) groundedTime+=used;
                RotateSegment(remaining,used,aero);
                Position += delta * hit.Fraction;
                Weights(used, aero, out b, out _);
                Velocity += (a - Velocity * (aero ? (float)Drag : 0f)) * b;
                if (aero) Spin *= (float)Math.Exp(-0.13 * used);
                remaining -= used;
                if (hit.Kind == Surface.None) break;
                floating = false;
                Resolve(hit, (float)(elapsed + h - remaining));
                if(split)
                {
                    obstacle.exit=Position;
                    obstacle.velocity=Velocity;
                    obstacle.spin=Spin;
                    obstacle.pocket=ridingNet;
                }
            }

            if (rolling && groundedTime>0) Settle(groundedTime);
        }

        // Keep the static wet line identical to coast() in BeachScenery.
        // The shader animates the foam only, never the collision boundary.
        internal static bool Offshore(Vector3 p)
        {
            if(Mathf.Abs(p.x)<10 && Mathf.Abs(p.z)<12)return false;
            float x=p.x/13.5f,z=p.z/18.5f;
            float edge=(Mathf.Sqrt(Mathf.Sqrt(x*x*x*x+z*z*z*z))-1)*15;
            return edge+.48f*Mathf.Sin(.62f*p.x+.27f*p.z)+.29f*Mathf.Sin(.31f*p.x-.94f*p.z)>=0;
        }

        private void EnterSea(float at)
        {
            rolling=false;
            Splash=new Vector4(Position.x,Position.z,at,Mathf.Lerp(.12f,1,Mathf.Clamp01(Velocity.magnitude/11)));
        }

        private void Drift(float time)
        {
            // The wet spherical cap displaces water. At rest a 270 g ball
            // displaces 270 cm^3, leaving most of the shell above water.
            // Use short substeps for the rapid rise in drag on entry.
            int n=Mathf.Max(1,Mathf.CeilToInt(time*600));
            float dt=time/n;
            var p=Position;
            var v=Velocity;
            var w=Spin;
            for(int i=0;i<n;i++)
            {
                float cap=Mathf.Clamp(Radius-p.y,0,2*Radius);
                float displacement=1000*Mathf.PI*cap*cap*(Radius-cap/3);
                float wet=Mathf.Clamp01(cap/Radius);
                float buoyancy=9.81f*(displacement-.27f)/(.27f+.5f*displacement);
                Vector3 previous=v;
                v.y+=buoyancy*dt;
                v/=1+dt*wet*(2.4f+23*v.magnitude);
                v.y/=1+dt*wet*23;
                p+=(previous+v)*(.5f*dt);
                Rotation=Turn(Rotation,w,dt,false);
                w/=1+dt*wet*19;
            }
            Position=p;
            Velocity=v;
            Spin=w;
        }

        // A low bounce only ends vertical flight. The ball may still skid
        // for a few frames. Apply the same finite friction impulse to both
        // translation and rotation before damping the remaining motion.
        private void Settle(float time)
        {
            var spin=Spin;
            Velocity-=Friction(Velocity,Vector3.up,(Beach ? .61f : .34f)*9.81f*time,ref spin);
            float speed=Mathf.Max(Velocity.magnitude,Radius*spin.magnitude);
            float resistance=Beach ? 3.75f+.68f*speed : 1.3f;
            float retain=speed<=resistance*time ? 0 : 1-resistance*time/speed;
            Spin=spin*retain;
            Velocity*=retain;
        }

        // The mesh can move in the normal direction, but there is no
        // more fabric beyond the top, bottom or side seam. Work in the
        // moving surface frame, retaining the tape's finite thickness.
        private bool WithinNet(Vector3 point)
        {
            float x=Mathf.Max(0,Mathf.Abs(point.x)-(Beach ? 4.8f*8/9 : 4.8f));
            float z=Mathf.Abs(point.z);
            const float reach=Radius+.0007f;
            bool Near(float y,float thickness)
            {
                float dz=Mathf.Max(0,z-thickness);
                return x*x+y*y+dz*dz<=reach*reach;
            }
            float height=point.y;
            return Near(height-Mathf.Clamp(height,2.36f,2.43f),.011f) ||
                Near(height-Mathf.Clamp(height,1.48f,2.36f),.004f) ||
                Near(height-Mathf.Clamp(height,1.43f,1.48f),.009f);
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
            var origin=Position-before+n*wave.Depth(age);
            bool Beyond(float dt,Vector3 alongTape)
            {
                var free=origin+alongTape;
                return !WithinNet(free) && !WithinNet(free-n*net.recent.Depth(age+dt));
            }
            bool detached=Beyond(step,slide);
            if(detached)
            {
                // Keep the incident spin and velocity at the actual
                // instant of separation. Advance() flies the remaining
                // part of the step freely while this wave dies away.
                float lower=0,upper=step;
                for(int i=0;i<12;i++)
                {
                    float trial=.5f*(lower+upper);
                    Weights(trial,air,out float u,out float v);
                    if(!Beyond(trial,along*u+gravity*v))lower=trial;
                    else upper=trial;
                }
                step=upper;
                Weights(step,air,out b,out c);
                slide=along*b+gravity*c;
            }
            RotateSegment(remaining,step,air);
            wave.point += new Vector2(slide.x,slide.y);
            wave.point.y=Mathf.Clamp(wave.point.y,1.43f,2.43f);
            var after = net.previous.Offset(wave.point.x,wave.point.y,time+step);
            float carry = Vector3.Dot(after-before,n);
            Position += slide + n*(carry - wave.Depth(age+step)+wave.Depth(age));
            float rate = step < 1e-6f ? 0 : carry/step;
            Velocity = along + (gravity - along*(air ? (float)Drag : 0))*b + n*(rate-wave.Rate(age+step));
            if (air) Spin *= (float)Math.Exp(-.13*step);
            ridingNet = !detached && wave.End-time > step + 1e-6f;
            return step;
        }

        private enum Surface { None, Floor, Wall, Mesh, Tape, Post, Rod }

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

            // Sweep the ball against a box or a circular post. Each supporting plane gives
            // a lower bound on impact time, even if a whole obstacle fits in one tick.
            public void Obstacle(Vector3 p, Vector3 delta, Vector3 extents, Surface kind, bool round=false,
                float radius=Radius)
            {
                float t = 0f;
                for (int i = 0; i < 12 && t <= Fraction; i++)
                {
                    Vector3 q = p + delta * t;
                    var offset=q;
                    if(round)
                    {
                        var crossSection=new Vector2(q.x,q.z);
                        var closest=Vector2.ClampMagnitude(crossSection,extents.x);
                        offset.x-=closest.x;
                        offset.z-=closest.y;
                    }
                    else
                    {
                        offset.x-=Mathf.Clamp(q.x,-extents.x,extents.x);
                        offset.z-=Mathf.Clamp(q.z,-extents.z,extents.z);
                    }
                    offset.y-=Mathf.Clamp(q.y,-extents.y,extents.y);
                    float distance = offset.magnitude;
                    if (distance < 1e-7f) return;
                    Vector3 normal = offset / distance;
                    float approach = -Vector3.Dot(normal, delta);
                    if (approach <= 0) return;
                    float gap = distance - radius;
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

        // Reuse the same rounded edges and tape thickness for a
        // moving hand as for the ball. The body can cross *above*
        // the tape or below the net without touching the mesh.
        internal static bool NetEntry(Vector3 a,Vector3 b,float radius,out float at,out bool rod)
        {
            var test=new Hit {Fraction=1};
            var d=b-a;
            if(Mathf.Abs(a.z)<=radius+Mathf.Abs(d.z)+.012f &&
                Mathf.Abs(a.x)<=4+radius+Mathf.Abs(d.x)+.005f &&
                Mathf.Max(a.y,b.y)>=1.43f-radius)
            {
                test.Obstacle(a-new Vector3(0,1.92f,0),d,new Vector3(4,.44f,.004f),Surface.Mesh,false,radius);
                test.Obstacle(a-new Vector3(0,2.395f,0),d,new Vector3(4,.035f,.011f),Surface.Tape,false,radius);
                test.Obstacle(a-new Vector3(0,1.455f,0),d,new Vector3(4,.025f,.009f),Surface.Tape,false,radius);
                const float r=BeachMatch.AntennaRadius;
                if(Mathf.Abs(a.x)+Mathf.Abs(d.x)+radius>=4-r)
                    test.Obstacle(a-new Vector3(Mathf.Sign(a.x)*4,2.33f,0),d,
                        new Vector3(r,.9f,r),Surface.Rod,true,radius);
            }
            at=test.Fraction;
            rod=test.Kind==Surface.Rod;
            return test.Kind!=Surface.None;
        }

        internal bool FloorBefore(float at) => Landed && (!pendingFloor || firstFloorAt<=at);

        internal void BrushNet(Vector3 centre,Vector3 velocity,float at)
        {
            // Never replace a ball's existing pocket with a dead-ball
            // animation. An independent player touch can tug a free net.
            if(ridingNet || net.Active || Mathf.Abs(velocity.z)<.2f)return;
            var normal=velocity.z>0 ? Vector3.back : Vector3.forward;
            centre.z=0;
            net.recent=NetState.Pulse.Create(net.time-(1-at)*Tick,centre,normal,
                Mathf.Min(5.6f,Mathf.Abs(velocity.z)),0,centre.y>2.36f || centre.y<1.48f);
        }

        private Hit Sweep(Vector3 p, Vector3 d, float time, float step)
        {
            Hit hit = new Hit { Fraction = 1f };
            // The court lines are painted marks. Only the hall walls stop an outside save.
            hit.Plane(p.y - Radius, d.y, Vector3.up, Surface.Floor);
            if (!Beach)
            {
                hit.Plane(10f - Radius - p.y, -d.y, Vector3.down, Surface.Wall);
                hit.Plane(11.26f - Radius - p.x, -d.x, Vector3.left, Surface.Wall);
                hit.Plane(11.26f - Radius + p.x, d.x, Vector3.right, Surface.Wall);
                hit.Plane(15.8f - Radius - p.z, -d.z, Vector3.back, Surface.Wall);
                hit.Plane(15.8f - Radius + p.z, d.z, Vector3.forward, Surface.Wall);
            }
            if (Mathf.Abs(p.z) > Mathf.Abs(d.z) + (net.Active ? .68f : .25f)) return hit;

            // On a second contact sweep relative to the moving net patch.
            Vector3 relative = p, travel = d;
            if (net.Active)
            {
                var offset = net.Offset(p.x,p.y,time);
                relative -= offset;
                travel += offset-net.Offset(p.x+d.x,p.y+d.y,time+step);
            }
            float halfWidth = Beach ? 4.8f*8/9 : 4.8f;
            hit.Obstacle(relative - new Vector3(0, 1.92f, 0), travel, new Vector3(halfWidth, 0.44f, 0.004f), Surface.Mesh);
            hit.Obstacle(relative - new Vector3(0, 2.395f, 0), travel, new Vector3(halfWidth, 0.035f, 0.011f), Surface.Tape);
            hit.Obstacle(relative - new Vector3(0, 1.455f, 0), travel, new Vector3(halfWidth, 0.025f, 0.009f), Surface.Tape);
            for (int side = -1; side <= 1; side += 2)
            {
                if(Beach && !HitRod && p.y+Mathf.Max(d.y,0)>2.43f-Radius)
                {
                    const float r=BeachMatch.AntennaRadius;
                    hit.Obstacle(p-new Vector3(side*4,2.83f,0),d,new Vector3(r,.40f,r),Surface.Rod,true);
                }
                float x = (Beach ? 4.8f : 5.2f) * side;
                float pad=Beach ? .145f : .135f, stem=Beach ? .049f : .045f;
                float top=Beach ? 2.09f : 2.10f;
                hit.Obstacle(p-new Vector3(x,top/2,0),d,new Vector3(pad,top/2,pad),Surface.Post,Beach);
                hit.Obstacle(p-new Vector3(x,(top+2.56f)/2,0),d,
                    new Vector3(stem,(2.56f-top)/2,stem),Surface.Post,Beach);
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
            if(hit.Kind==Surface.Post && !Landed)HitPost=true;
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
                    beforeBounceVelocity=Velocity;
                    beforeBounceSpin=Spin;
                    FirstLanding = Position;
                    LandTime = time;
                    Landed = true;
                }
                if(Beach && Offshore(Position))
                {
                    EnterSea(time);
                    return;
                }
                FloorSpeed=Mathf.Max(FloorSpeed,-Velocity.y);
            }

            float incoming = hit.NetRate-Vector3.Dot(Velocity, n);
            if(incoming <= 0)
            {
                // A small upward component at ground level can reverse
                // within this very step. A zero-length contact must allow
                // the remaining horizontal travel, not consume every arc.
                if(floor && hit.Fraction<=0 && Velocity.y<.05f)
                {
                    rolling=true;
                    Velocity=new Vector3(Velocity.x,0,Velocity.z);
                }
                return;
            }
            if(hit.Kind==Surface.Rod)
            {
                // Upper hits move the flexible free end. A strike near
                // the fixed base meets a much higher effective mass.
                // phi is the normalized cantilever deflection. The
                // 0.22 mass ratio and restitution are tuning parameters.
                const float mass=.22f;
                float u=Mathf.Clamp01((Position.y-n.y*Radius-2.43f)/.8f);
                float phi=.5f*u*u*(3-u);
                var axis=new Vector2(n.x,n.z);
                float impulse=1.24f*incoming/(1+phi*phi*axis.sqrMagnitude/mass);
                var rotation=Spin;
                Velocity+=impulse*n-Friction(Velocity+incoming*n,n,.105f*impulse,ref rotation);
                Spin=rotation;
                net.rod=new NetState.Rod {
                    start=time, wing=Position.x<0 ? -1 : 1,
                    rate=-axis*(1.5f/.8f*phi*impulse/mass)
                };
                return;
            }
            float restitution = floor ? (Beach ? .27f : .65f) : hit.Kind == Surface.Mesh ? 0.12f :
                hit.Kind == Surface.Tape ? 0.38f : 0.48f;
            Vector3 tangent = Velocity + n * (incoming-hit.NetRate);
            // Approximate rough-contact impulse for a thin spherical shell.
            var spin=Spin;
            Vector3 correction = Friction(tangent,n,incoming*(onNet ? .45f : .22f),ref spin);
            if(floor && Beach)
            {
                // A yielding patch displaces sand in front of the ball.
                // Dissipate horizontal and rotational energy together so
                // friction does not turn the entire loss into forward spin.
                // The effect tends to zero as the bounce becomes grazing.
                float sink=1f-Mathf.Exp(-.087f*incoming);
                float retain=1f-sink*Mathf.Lerp(.58f,.82f,Mathf.InverseLerp(2,13,tangent.magnitude));
                tangent=(tangent-correction)*retain;
                correction=Vector3.zero;
                spin*=retain;
            }
            Spin=spin;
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

        // Angular impulse on a broad guided contact. Share the thin-shell
        // moment limit between the training hall and the beach court.
        internal static Vector3 PatchTurn(Vector3 initial,Vector3 relative,Vector3 normal,
            Vector3 wrist,Vector3 impulse,bool overhead,bool forearm,float shear,float roll)
        {
            float drive=impulse.magnitude;
            if(drive<.0001f)return initial;
            var axis=impulse/drive;
            var rub=relative*shear-Radius*Vector3.Cross(initial,axis);
            var torque=.4f*Vector3.Cross(axis,rub)+(.042f*drive)*Vector3.Cross(axis,normal);
            var change=torque*(1.5f/Radius);
            var twist=Vector3.Project(initial,axis);
            if(overhead)change-=.25f*(initial-twist)+.78f*twist;
            else if(forearm)change-=.16f*twist;
            change+=roll*Vector3.ProjectOnPlane(wrist,axis);
            float maxArm=overhead ? .021f : .026f;
            return initial+Vector3.ClampMagnitude(change,1.5f*maxArm*drive/(Radius*Radius));
        }

        // At the contact patch the surface of a spinning hollow ball
        // moves at v + omega x (-R n). For I = 2 m R^2/3 a unit impulse
        // changes this slip by 2.5 units. Stop at rolling contact or the
        // friction bound, whichever comes first.
        private static Vector3 Friction(Vector3 tangent,Vector3 n,float limit,ref Vector3 spin)
        {
            var slip=tangent-Radius*Vector3.Cross(spin,n);
            var correction=Vector3.ClampMagnitude(.4f*slip,limit);
            spin+=1.5f/Radius*Vector3.Cross(n,correction);
            return correction;
        }

        internal static Vector3 Rebound(Vector3 v,Vector3 surface,Vector3 n,
            float restitution,float friction,ref Vector3 spin)
        {
            var relative=v-surface;
            float closing=-Vector3.Dot(relative,n);
            if (closing<=0) return v;
            float impulse=(1+restitution)*closing;
            var correction=Friction(relative+n*closing,n,friction*impulse,ref spin);
            return v+impulse*n-correction;
        }

        public static void Verify()
        {
            var ball = new VolleyBall();
            void Check(bool ok, string test)
            {
                if (!ok) throw new InvalidOperationException("VolleyBall verification failed: " + test);
            }

            // Follow the same free flight and the same first ground contact.
            // Exercise a slow float, spin, a tape brush and drag-free refeeding.
            var prediction=new VolleyBall();
            for(int kind=0;kind<4;kind++)
            {
                var live=new VolleyBall{Beach=kind<2};
                var guideOrigin=new Vector3(-1.24f,3.03f,6.03f);
                var speed=new Vector3(.7f,kind==2 ? .87f : 2.3f,-14);
                live.Launch(guideOrigin,speed,new Vector3(6,2,-3),kind!=3);
                if(kind==0)live.FloatServe(guideOrigin,speed,917);
                for(int i=0;i<(kind==2 ? 57 : 18);i++) live.Step(Tick);
                var here=live.Position;
                prediction.PreviewFrom(live);
                for(int i=0;i<480 && !prediction.Landed;i++)prediction.Step(Tick);
                Check(live.Position==here && !live.Landed,"preview moved a live ball");
                for(int i=0;i<480 && !live.Landed;i++)live.Step(Tick);
                Check(prediction.Landed && live.Landed && prediction.FirstLanding==live.FirstLanding &&
                    prediction.LandTime==live.LandTime && live.NetHits==prediction.NetHits && (kind!=2 || live.NetHits>0),
                    "preview diverged "+kind+" "+live.NetHits+" / "+prediction.NetHits);
            }
            var sand=new VolleyBall {Beach=true};
            // A finger may meet this ball just before the mesh or just
            // after it. Only the latter should leave a wave in the replay.
            var inbound=new Vector3(-.011f,2.112f,-.1103f);
            sand.Launch(inbound,new Vector3(.183f,-7.059f,.769f),Vector3.zero,true);
            sand.Step(Tick);
            Check(sand.SplitFlight && sand.SplitTime>.16f && sand.SplitTime<.26f &&
                sand.NetHits==1 && sand.Net.Active && sand.IncomingAt(.1f).y<-7 &&
                sand.IncomingAt(.3f).y>-7,"two net intervals");
            var point=Vector3.Lerp(inbound,sand.IncomingEnd,.1f);
            sand.InterceptBeforeObstacle();
            sand.Strike(point,new Vector3(0,5,-3),Vector3.zero);
            sand.ContinueStrike(.9f*Tick);
            Check(!sand.SplitFlight && !sand.Net.Active && sand.NetHits==0 &&
                sand.Position.z<point.z && Mathf.Abs(sand.FlightTime-Tick)<.000001f,
                "a preceding touch cancels the predicted wave");

            float Energy() => sand.Velocity.sqrMagnitude+.6666667f*Radius*Radius*sand.Spin.sqrMagnitude+
                19.62f*(sand.Position.y-Radius);
            foreach(float spin in new[]{-40f,0f,28.54f,120f})
            {
                sand.Launch(new Vector3(0,Radius+.001f,-5),new Vector3(6,-.75f,0),
                    new Vector3(0,7,spin),false);
                float prior=Energy();
                for(int k=0;k<460;k++)
                {
                    sand.Step(Tick);
                    float current=Energy();
                    Check(current<=prior+.0002f,"energy added on settling");
                    prior=current;
                }
                Check(sand.Spin.sqrMagnitude==0 && sand.Velocity.sqrMagnitude==0,"sand stops");
            }
            foreach(float sign in new[]{-1f,1f})
            {
                void Cross(float offset,float y,bool contact)
                {
                    sand.Launch(new Vector3(sign*(4.8f+offset),y,-.31f),Vector3.forward*78,Vector3.zero,false);
                    sand.Step(Tick);
                    Check(sand.HitPost==contact,"swept post");
                }
                Cross(.20f,2.34f,false);
                Cross(.14f,2.34f,true);
                Cross(.23f,1.36f,true);
                Cross(.252f,1.36f,false);
                Cross(.02f,2.68f,false);
                void Rod(float x,float y,float speed,bool contact)
                {
                    sand.Launch(new Vector3(sign*(4+x),y,-.123f),Vector3.forward*speed,Vector3.zero,false);
                    var before=sand.Net;
                    float energy=Energy();
                    sand.Step(Tick);
                    Check(sand.HitRod==contact && !sand.HitPost,"swept beach antenna");
                    if(!contact)return;
                    var state=sand.Net;
                    Check(state.rod.wing==sign && Energy()<energy && sand.NetHits==0,"rod impulse");
                    Check(sand.Velocity.z<speed && NetState.Lerp(before,state,0).rod.wing==0 &&
                        NetState.Lerp(before,state,1).rod.wing==sign,"rod replay");
                    Check(state.rod.Angle(state.rod.start+.002f)>0 &&
                        state.rod.Angle(state.rod.start+1.5f)==0,"rod damping");
                }
                Rod(-.109f,2.87f,34,true);
                Rod(.111f,2.87f,34,false);
                Rod(.001f,3.337f,34,false);
                Rod(0,2.59f,18,true);
                Check(sand.Velocity.z<0,"rod close to tape");
                Rod(0,3.15f,18,true);
                Check(sand.Velocity.z>0,"rod free end");
                Cross(.02f,2.65f,true);
            }
            Vector3 from = new Vector3(0, 3, 1);
            // Incoming, active strike and a glancing brush can be three
            // different axes in a single tick. Compose them in world order.
            ball.Launch(from,Vector3.zero,Vector3.up*19,false);
            Quaternion initial=ball.Rotation;
            ball.Step(Tick);
            ball.Strike(from,Vector3.zero,Vector3.right*70);
            ball.ContinueStrike(.3f*Tick);
            ball.Strike(from,Vector3.zero,Vector3.back*42);
            ball.ContinueStrike(.1f*Tick);
            var expected=Quaternion.AngleAxis(42*.1f*Tick*Mathf.Rad2Deg,Vector3.back)*
                Quaternion.AngleAxis(70*.2f*Tick*Mathf.Rad2Deg,Vector3.right)*
                Quaternion.AngleAxis(19*.7f*Tick*Mathf.Rad2Deg,Vector3.up)*initial;
            Check(Quaternion.Angle(ball.Rotation,expected)<.08f,"successive spin intervals");
            ball.Launch(new Vector3(0,Radius+.021f,-2),new Vector3(5,-4,1),Vector3.zero,true);
            ball.Step(Tick);
            Check(ball.Landed && ball.Spin.magnitude>1 && ball.BeforeFloor(.25f),"floor spin before a save");
            ball.Strike(from,Vector3.zero,Vector3.zero);
            ball.ContinueStrike(.75f*Tick);
            Check(Quaternion.Angle(ball.Rotation,initial)<.08f,"discarded floor rotation");
            ball.Launch(from,Vector3.zero,Vector3.zero,true);
            ball.Step(Tick);
            ball.Strike(from,Vector3.zero,Vector3.right*70);
            ball.ContinueStrike(.027f*Tick);
            Check(Mathf.Abs(Quaternion.Angle(ball.Rotation,initial)-.9024f)<.03f,"late spin onset");
            Vector3 serve = new Vector3(0,3,-9), fast = new Vector3(0,4,18);
            Vector3 Fly(float spin, int? seed = null, float wake = 1f)
            {
                ball.Launch(serve,fast,Vector3.right*spin,true);
                if (seed.HasValue) ball.FloatServe(serve,fast,seed.Value,wake);
                for (int i=0; i<54; i++) ball.Step(Tick);
                return ball.Position;
            }
            var flat = Fly(0);
            Check(Fly(69).y < flat.y-.35f && Fly(40).y > Fly(69).y, "topspin drop");
            var floater = Fly(0,24);
            var jumping = Fly(0,24,1.5f);
            var noWake = Fly(0,24,0);
            Check(Mathf.Abs((jumping.x-noWake.x)/(floater.x-noWake.x)-1.5f)<.01f &&
                Mathf.Abs(jumping.y-noWake.y-1.5f*(floater.y-noWake.y))<.0001f,
                "jump float wake amplitude before the net");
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
            // A downward shot just scraping the upper edge clears
            // the band while the mesh is still vibrating. The free
            // flight must agree with the same unimpeded air step.
            foreach(float side in new[]{-1f,1f})
            {
                var brush=new VolleyBall {Beach=true};
                brush.Launch(new Vector3(1.86f,2.5497f,-side*.02336f),
                    new Vector3(-1.39f,-2.83f,side*8.07f),new Vector3(side*15,-14,5),true);
                brush.Step(3*Tick);
                Check(brush.NetHits==1 && brush.Net.Active && brush.Position.z*side>.15f,
                    "ball leaves the loaded edge");
                var free=new VolleyBall {Beach=true};
                free.Launch(brush.Position,brush.Velocity,brush.Spin,true);
                brush.Step(Tick);
                free.Step(Tick);
                Check((brush.Velocity-free.Velocity).magnitude<.0005f &&
                    (brush.Position-free.Position).magnitude<.00005f,"no force after leaving the band");
            }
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
