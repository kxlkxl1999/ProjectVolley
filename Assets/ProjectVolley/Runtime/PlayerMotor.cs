using UnityEngine;

namespace ProjectVolley
{
    [System.Serializable]
    internal struct MotionInput
    {
        public Vector2 Move;
        public bool Sprint, JumpDown, JumpUp, Pass;
        public bool RightClick, Held;
        public int SetTarget, Wheel;
        // Last displayed path when this input arrived. 0 hidden, 1 white, 2 green.
        public int Guide;
        public Vector2 Mouse;
    }

    // All distances are in metres, angles in degrees. This motor owns the feet.
    internal sealed partial class PlayerMotor
    {
        public static readonly Vector3 Start = new Vector3(0, 0, -5);
        public Vector3 Feet, Velocity;
        public float Yaw, Pitch, Crouch, Stride, Receive;
        public bool Grounded, Charging;
        public float Hold, LastRise, LastCharge, LandedSpeed;
        public int Jumps;
        public float LastPress = -100;
        public Vector3 Forward => Quaternion.Euler(0, Yaw, 0) * Vector3.forward;
        public Vector3 Right => Quaternion.Euler(0, Yaw, 0) * Vector3.right;
        public float Speed => new Vector2(Velocity.x, Velocity.z).magnitude;
        private readonly AthleteProfile profile;
        private float landing, pressAge, holdPose, nextJump, peakRun, entrySpeed, plantAge;
        private int pushStep, pushCount;
        private float pushLoad;
        private Vector3 entryVelocity, releaseVelocity;
        internal bool Pushing => pushStep>0;
        internal float PushPhase => Pushing ? (float)pushStep/pushCount : 0;
        internal float PlantTime => plantAge;
        internal float PlantDuration => pushCount*TrainingTrial.Dt;
        // Sum the same symmetric smoothstep used by the velocity blend,
        // including the final sample, to predict travel up to toe-off.
        internal Vector3 PlantTravel => Vector3.ProjectOnPlane(.5f*((entryVelocity+releaseVelocity)*
            PlantDuration+(releaseVelocity-entryVelocity)*TrainingTrial.Dt),Vector3.up);
        internal Vector3 Drive { get; private set; }
        internal Vector3 PostureDrive { get; private set; }
        internal Vector3 PostureVelocity { get; private set; }
        public bool Active => Receive > 0.23f && pressAge < holdPose + 0.04f;
        internal bool ReceivingAt(float contact) => Receive>.23f &&
            contact-LastPress<holdPose+.04f;

        // Read a nearby ball early enough to take one braking step. A
        // longer run still needs a direction from the player.
        // At 8 m/s² and 11 m/s² braking a .64 s shuffle can cover
        // about .95 m from rest. Leave room to settle the supporting foot.
        internal static float StepRange(bool easy) => easy ? .90f : .62f;
        internal static float StepWindow(bool easy) => easy ? .64f : .55f;
        internal static float StepSpeed(bool easy) => easy ? 2.45f : 2.1f;
        internal static float ReceiveHold(bool easy) => easy ? .72f : .425f;

        // One early committed lateral step can span a wider gap. Keep
        // forward chases and very late reaches outside this allowance.
        internal const float StrideSpeed=3.05f;
        internal static bool CanStride(Vector3 offset,Vector3 forward,float lead,bool easy) =>
            lead>=.395f && lead<=ReceiveHold(easy)+.02f && Mathf.Abs(Vector3.Dot(offset,forward))<.25f &&
            offset.sqrMagnitude<1.095f*1.095f;

        public PlayerMotor(AthleteProfile athlete)
        {
            profile = athlete;
            Reset();
        }

        public void Reset()
        {
            Feet = Start;
            Velocity = Vector3.zero;
            PostureVelocity = PostureDrive = Drive = Vector3.zero;
            Yaw = Crouch = Stride = Receive = Hold = LastRise = LastCharge = 0;
            Pitch = 7;
            Jumps = 0;
            Grounded = true;
            Charging = false;
            pushStep=0;
            plantAge=0;
            LastPress = -100;
            pressAge = 100;
            holdPose = landing = nextJump = peakRun = entrySpeed = LandedSpeed = 0;
        }

        internal void FinishSave() => Drive = Vector3.zero;

        // Unweight first, then brake the descent. A cubic eased over
        // 0.1 s can pull the mass downward three times faster than gravity
        // at the start. These two parabolas meet with equal velocity.
        internal static float LoadShare(float time,float duration)
        {
            const float turn=.63f;
            float u=Mathf.Clamp01(time/duration);
            return u<turn ? u*u/turn : 1-(1-u)*(1-u)/(1-turn);
        }

        public void CancelCharge()
        {
            Charging = false;
            Hold = 0;
        }

        public void Tick(float dt, MotionInput input, float time, bool easy, bool tracking,
            Vector3 desiredFeet, float remaining, bool setting = false, bool blocking = false,
            bool freeJump = false, int plantSteps = 0, bool coast = false, bool servingJump = false,
            bool adjustStep = false)
        {
            LandedSpeed = 0;
            if (!tracking)
            {
                Yaw = Mathf.DeltaAngle(0, Yaw + input.Mouse.x * 0.105f);
                Pitch = Mathf.Clamp(Pitch - input.Mouse.y * 0.098f, -82f, 79f);
            }

            if (input.Pass)
            {
                // Only a new press starts an attempt. Pressing again while extended
                // keeps the platform up without snapping the hands back to the hips.
                LastPress = time;
                pressAge = 0;
                holdPose = freeJump ? ReceiveHold(easy) : easy ? .72f : .25f;
            }
            pressAge += dt;
            Receive = Mathf.MoveTowards(Receive, pressAge <= holdPose ? 1 : 0,
                dt * (pressAge <= holdPose ? (easy ? 14 : freeJump ? 12 : 9) : 6));
            nextJump -= dt;
            if (Grounded && !Pushing)
            {
                if (input.JumpDown && nextJump <= 0)
                {
                    Charging = true;
                    Hold = 0;
                    plantAge = 0;
                    entrySpeed = Mathf.Max(0,Vector3.Dot(Velocity,Forward));
                }
                if (Charging)
                {
                    plantAge += dt;
                    Hold = Mathf.Min(profile.fullSeconds, Hold + dt);
                    // A player who brakes to a stop cannot store the run-up
                    // indefinitely and cash it in with one last forward tap.
                    if (plantAge>.36f)
                        entrySpeed=Mathf.MoveTowards(entrySpeed,0,dt*profile.braking);
                }
                float c = Charging ? (setting ? .23f : .43f) : 0;
                if (freeJump && Charging)
                {
                    // A smooth eccentric load before pushing through the
                    // supporting foot. Pressing space cannot move the pelvis
                    // down by an entire squat increment on the first frame.
                    Crouch = Mathf.Max(landing,.36f*LoadShare(plantAge,.204f));
                }
                else if (setting && Charging)
                    Crouch = Mathf.Max(landing,c*LoadShare(plantAge,.164f));
                else Crouch = Mathf.MoveTowards(Crouch, Mathf.Max(c, landing), dt * 9f);
                // Finish extension progressively. A hard stop at zero sent
                // a second pulse through the chest as the support changed.
                landing = Mathf.MoveTowards(landing, 0, dt * 4.2f *
                    Mathf.Sqrt(Mathf.Clamp01(landing/.168f)));

                var axis = Vector2.ClampMagnitude(input.Move, 1f);
                float forwardLimit = axis.y < 0 ? profile.backwardSpeed :
                    (input.Sprint ? profile.sprintSpeed : profile.forwardSpeed);
                var goal = Forward * (axis.y * forwardLimit) + Right * (axis.x * profile.lateralSpeed);
                // During an unscripted jump the last step begins with the
                // load. A quick tap has less time to brake before release.
                float gather = freeJump && Charging ? Mathf.SmoothStep(0,1,Hold/.145f) : 0;
                goal *= 1-.45f*gather;
                var offset = desiredFeet - Feet;
                offset.y = 0;
                bool stride=freeJump && adjustStep && CanStride(offset,Forward,remaining+pressAge,easy);
                if (adjustStep && tracking && !Charging && remaining > 0 && remaining < StepWindow(easy) &&
                    (offset.sqrMagnitude < StepRange(easy)*StepRange(easy) || stride))
                {
                    // Anticipate the stop, so the last centimetres are taken
                    // by the arms and not a reversal on the supporting foot.
                    // An explicit cut away from the play remains possible.
                    float distance = offset.magnitude;
                    float stop = Mathf.Sqrt(2*profile.braking*Mathf.Max(0,distance-.022f));
                    float speed = Mathf.Min(stride ? StrideSpeed : StepSpeed(easy),Mathf.Max(0,stop-profile.braking*dt));
                    bool closing = Vector3.Dot(goal,offset)>0;
                    if (axis.sqrMagnitude < .01f || (closing && (Active || setting)))
                        goal = offset.normalized*speed;
                }
                else if (!adjustStep && easy && tracking && remaining < 0.36f && remaining > 0 && offset.magnitude < 0.52f)
                {
                    // A real braking step. No position correction or teleport on contact.
                    if (Active || axis.sqrMagnitude < 0.01f)
                        goal = Vector3.ClampMagnitude(offset / Mathf.Max(remaining, 0.08f), 2.4f);
                }
                // Brake only the approach to the net. Shuffle along the net
                // and retreat at normal speed, even when very close to it.
                float room = Mathf.Max(0,-.40f-Feet.z);
                float braking = Mathf.Max(.1f,profile.braking);
                float safe = Mathf.Max(0, Mathf.Sqrt(2*braking*room)-braking*dt);
                goal.z = Mathf.Min(safe,goal.z);
                float rate = Vector3.Dot(Velocity, goal - Velocity) < 0
                    ? profile.braking : profile.acceleration;
                if (gather>0 && Vector3.Dot(Velocity,goal-Velocity)<0)
                    rate += 12*Mathf.SmoothStep(0,1,Hold/.05f);
                float maxForward = Mathf.Max(safe,Velocity.z-braking*dt);
                var previous = Velocity;
                if (coast && !Charging && !Active && Vector3.Dot(Velocity,goal-Velocity)<0 &&
                    Velocity.z<=safe && Feet.x>-9.4f && Feet.x<9.4f && Feet.z>-13.6f)
                    rate=0;
                Velocity = Vector3.MoveTowards(Velocity, goal, rate * dt);
                Velocity.z = Mathf.Min(Velocity.z,maxForward);
                // Signed acceleration drives a short weight transfer that
                // settles after braking, independent of how often we render.
                var push = Vector3.ClampMagnitude((Velocity-previous)/Mathf.Max(.001f,dt*10),1);
                Drive = Vector3.Lerp(Drive,push,1-Mathf.Exp(-dt*10));
                peakRun = Mathf.Max(Vector3.Dot(Velocity, Forward), peakRun - dt * 6);
                float cadence = Mathf.Min(2.15f*Speed, 1.56f+.38f*Speed);
                Stride = Mathf.Repeat(Stride + Mathf.PI * dt * cadence, Mathf.PI * 2);

                if (input.JumpUp && Charging)
                {
                    if (freeJump)
                        peakRun=Mathf.Max(peakRun,entrySpeed*Mathf.Clamp01(axis.y*2));
                    float approach = Mathf.InverseLerp(1.5f, Mathf.Min(profile.sprintSpeed, 4.6f), peakRun);
                    LastCharge = Hold;
                    LastRise = setting ? Mathf.Min(.40f,profile.standingRise) :
                        profile.JumpRise(profile.fullSeconds, blocking ? 0 : approach);
                    // A moving block carries the lateral step even on a full
                    // jump. Releasing the direction still lets the player plant.
                    float carry = freeJump ? Mathf.Lerp(.81f,.9f,gather) : .48f;
                    // A jump server has an open landing zone across the
                    // baseline. Keep the approach through extension, with a
                    // firmer plant on fast runs. There is no in-air correction.
                    if (servingJump)
                        carry = Mathf.Lerp(.79f,.63f,Mathf.InverseLerp(2.15f,3.65f,Speed));
                    bool pursuing = blocking && Velocity.x * (Right.x*axis.x) > 0;
                    entryVelocity=Velocity;
                    releaseVelocity = new Vector3(
                        Velocity.x*(pursuing ? Mathf.Max(.68f,carry) : carry),
                        Mathf.Sqrt(19.62f * LastRise),Velocity.z*carry);
                    // Limit forward carry at takeoff, not by steering in midair.
                    releaseVelocity.z = Mathf.Min(releaseVelocity.z,room*9.81f/(2*releaseVelocity.y));
                    peakRun = 0;
                    if (freeJump || plantSteps>0)
                    {
                        // Release commits the command immediately. Keep
                        // pressure on the court through the extension. Other
                        // skills already have their own scheduled plant.
                        pushStep=1;
                        // A shallow tap still needs time to reverse the
                        // arm draw and load the ankles. In a running jump
                        // the final stride has already started that work.
                        float preparation=Mathf.SmoothStep(0,1,plantAge/.155f);
                        float approachLoad=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.8f,3.25f,entrySpeed));
                        pushCount=freeJump ? Mathf.RoundToInt(Mathf.Lerp(17,19,preparation)-
                            (4-preparation)*approachLoad) : plantSteps;
                        pushLoad=Crouch;
                    }
                    else LeaveFloor();
                    CancelCharge();
                }
            }
            else if (Pushing)
            {
                if (++pushStep>pushCount)
                {
                    releaseVelocity.z=Mathf.Min(releaseVelocity.z,
                        Mathf.Max(0,-.40f-Feet.z)*9.81f/(2*releaseVelocity.y));
                    LeaveFloor();
                }
            }
            if (Pushing)
            {
                float u=PushPhase;
                Crouch=pushLoad*(1-u*u);
                Velocity=Vector3.Lerp(entryVelocity,releaseVelocity,Mathf.SmoothStep(0,1,u));
                Velocity.y=0;
                Velocity.z=Mathf.Min(Velocity.z,Mathf.Max(0,-.40f-Feet.z)/dt);
                Drive*=1-u;
            }

            // A change of braking force reaches the trunk over several
            // frames. This does not delay the actual change in foot speed.
            PostureDrive = Vector3.Lerp(PostureDrive,Drive,1-Mathf.Exp(-22*dt));
            PostureVelocity = Vector3.Lerp(PostureVelocity,Velocity,1-Mathf.Exp(-27*dt));
            Feet += Velocity * dt;
            if (!Grounded)
            {
                Feet.y -= 4.905f * dt * dt;
                Velocity.y -= 9.81f * dt;
                Crouch = Mathf.MoveTowards(Crouch, 0, 10 * dt);
                if (Feet.y <= 0)
                {
                    Feet.y = 0;
                    LandedSpeed = -Velocity.y;
                    Velocity.y = 0;
                    Grounded = true;
                    nextJump = 0.075f;
                    landing = Mathf.Clamp(LandedSpeed * 0.16f, 0.28f, 0.72f);
                }
            }
            // Run beyond the painted lines, but stay inside the gym and on our side of the net.
            Bound(ref Feet.z, ref Velocity.z, -15.1f, -0.35f);
            Bound(ref Feet.x, ref Velocity.x, -10.9f, 10.9f);
        }

        private void LeaveFloor()
        {
            Velocity=releaseVelocity;
            pushStep=0;
            Grounded=false;
            Jumps++;
            Drive=Vector3.zero;
        }

        private static void Bound(ref float position, ref float speed, float min, float max)
        {
            if (position < min || position > max)
            {
                position = Mathf.Clamp(position, min, max);
                speed = 0;
            }
        }
    }
}
