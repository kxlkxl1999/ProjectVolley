using System;
using UnityEngine;

namespace ProjectVolley
{
    // A local damped mode, not a grid of persistent rigid bodies. The ball
    // and the contact patch follow the same displacement until separation.
    // Store only the current disturbance and a previous wave, so a playback
    // seek can evaluate the surface at arbitrary times without re-simulating.
    [Serializable]
    internal struct NetState
    {
        [Serializable]
        internal struct Pulse
        {
            public float start, speed, duration, damping;
            public Vector3 normal;
            public Vector2 point;

            internal float End => start + duration;

            internal static Pulse Create(float at, Vector3 contact, Vector3 normal,
                float speed, float slide, bool tape)
            {
                // The top cable and the lacing at the posts yield less than
                // the centre of the mesh. A hard shot tensions the cords sooner.
                float top = Mathf.SmoothStep(0,1,Mathf.InverseLerp(2.08f,2.37f,contact.y));
                float bottom = Mathf.SmoothStep(0,.64f,Mathf.InverseLerp(1.73f,1.48f,contact.y));
                float edge = Mathf.InverseLerp(3.05f,4.8f,Mathf.Abs(contact.x));
                float tension = Mathf.Max(Mathf.Max(top,bottom),edge*edge);
                if (tape) tension = Mathf.Max(tension,contact.y>2 ? 1 : .64f);
                float period = Mathf.Lerp(.17f,.065f,tension)/(1 + speed/16);
                // As the contact approaches a fixed side seam, shorten both
                // the stroke and the sliding distance to the remaining span.
                float room = 4.8f-Mathf.Abs(contact.x);
                period *= Mathf.Clamp01(room/.15f);
                // A grazing shot can slide out of the contact patch early.
                float span = Mathf.Min(room-.02f,Mathf.Lerp(.32f,.11f,edge*edge));
                return new Pulse {
                    start = at, speed = speed, normal = normal,
                    point = new Vector2(contact.x,contact.y),
                    duration = Mathf.Min(period,span/Mathf.Max(.1f,slide)),
                    damping = -Mathf.Log(Mathf.Lerp(.038f,.29f,tension))
                };
            }

            // First half-cycle of a damped spring. d'(0) = incident speed,
            // d'(duration) = -speed * exp(-damping). Units are metres and s.
            // More energy is lost on unloading than during the initial pocket.
            // Use the same envelope for displacement and its exact derivative.
            private float Envelope(float u) => speed * Mathf.Exp(-damping*u*(.4f+.6f*u));

            internal float Depth(float age)
            {
                float u = age/duration;
                if (u <= 0 || u >= 1) return 0;
                return duration/Mathf.PI * Envelope(u) * Mathf.Sin(Mathf.PI*u);
            }

            internal float Rate(float age)
            {
                float u = Mathf.Clamp01(age/duration);
                return Envelope(u) *
                    (Mathf.Cos(Mathf.PI*u) - damping*(.4f+1.2f*u)/Mathf.PI * Mathf.Sin(Mathf.PI*u));
            }

            internal Vector3 Offset(float x, float y, float time)
            {
                float age = time-start;
                if (speed <= 0 || age <= 0 || age >= Lifetime) return Vector3.zero;
                float dx = x-point.x, dy = y-point.y;
                // A finite wave speed, with a rounded contact patch the size
                // of a volleyball. Outward ripples lag the point of impact.
                float r = Mathf.Sqrt(dx*dx+2.3f*dy*dy+.01f)-.1f;
                float local = age-r/24;
                if (local <= 0) return Vector3.zero;
                float depth;
                if (local <= duration) depth = Depth(local);
                else
                {
                    // After separating, the lighter mesh vibrates freely.
                    float t = local-duration;
                    // Keep the initial recoil below the separation speed so
                    // vibration cannot strike a departing ball a second time.
                    float amplitude = Mathf.Min(.094f,Envelope(1f)*.045f);
                    depth = -amplitude*Mathf.Sin(21*t)*Mathf.Exp(-5.8f*t);
                }
                float anchor = Mathf.Clamp01((4.8f-Mathf.Abs(x))/
                    Mathf.Clamp(4.8f-Mathf.Abs(point.x),.02f,.72f));
                float spread = 1/(1 + 1.1f*dx*dx + 7.2f*dy*dy);
                return -normal * (depth*anchor*spread);
            }
        }

        // A sand-court antenna can flex above the tape. The dominant
        // bending mode is evaluated from the hit, including on replay
        // seeks. The anchored metre is part of the net itself.
        [Serializable]
        internal struct Rod
        {
            public float start;
            public int wing;
            public Vector2 rate;
            internal bool Active(float at) => wing!=0 && at>=start && at-start<1.35f;
            internal float Angle(float at)
            {
                if(!Active(at))return 0;
                float age=at-start;
                float speed=rate.magnitude;
                float omega=Mathf.Max(34f,speed/1.37f);
                return speed/omega*Mathf.Sin(omega*age)*Mathf.Exp(-6.6f*age);
            }
        }
        public Rod rod;

        private const float Lifetime = 1.55f;
        public Pulse recent, previous;
        public float time;

        public bool Active => recent.speed > 0 && time-recent.start < Lifetime;

        public Vector3 Offset(float x, float y) => Offset(x,y,time);
        internal Vector3 Offset(float x, float y, float at) =>
            recent.Offset(x,y,at)+previous.Offset(x,y,at);

        public static NetState Lerp(NetState a, NetState b, float u)
        {
            float clock = Mathf.Lerp(a.time,b.time,u);
            // Interpolate the footprint only within the same impact. Do not
            // sweep a ripple across the net when a second hit comes in.
            if (b.recent.start != a.recent.start || a.recent.speed != b.recent.speed)
            {
                if (clock < b.recent.start) b = a;
            }
            else b.recent.point = Vector2.Lerp(a.recent.point,b.recent.point,u);
            if(clock<b.rod.start) b.rod=a.rod;
            b.time = clock;
            return b;
        }
    }
}
