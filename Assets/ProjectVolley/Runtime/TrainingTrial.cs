using System;
using UnityEngine;

namespace ProjectVolley
{
    // A self-contained snapshot goes with the player's note. JSON fields use SI units.
    [Serializable]
    internal sealed class TrialReport
    {
        internal TrialReport Copy() => (TrialReport)MemberwiseClone();
        // Keep the triggering click paired with its motion even if another
        // receive tap later extends the motor's active window.
        internal void Schedule(float start)
        {
            actionPressTime = clickTime;
            scheduledActionTime = start;
        }
        public string build, drill, title, mode, view, result, bodyPart, startedUtc, feedbackPhase;
        public string group, action = "", prompt;
        public string buildId, sourceCommit, codeSha256, profileSha256;
        public bool modified;
        public int physicsHz;
        public int round;
        public int setTarget;
        public string lastButton = "";
        public int number, randomSeed, jumps, presses, netHits;
        public bool landed, slowMotion, contacted, passed, measuredAtSetter;
        public bool recordedLaunch, feedDrag;
        public float initialYaw;
        public bool athleteGrounded, charging, jumpLanded;
        public float jumpTime, jumpLandingTime, heldNow, timeSinceFeed, facingNow, approachSpeed;
        public Vector3 takeoffFeet, takeoffVelocity, jumpLandingFeet, currentMovement;
        public float actionPressTime = -1, scheduledActionTime = -1;
        public float flightTime, clickTime = -1, contactTime = -1, landingTime, passApex,
            jumpHeight, chargeSeconds, closestArmGap = 999, aimD90, adjustmentStart, predictedTime;
        public Vector3 feedOrigin, feedVelocity, contactPoint, incoming, outgoing, playerAtTouch,
            moveAtTouch, landingCenter, setterCrossing, feet, currentBall, currentVelocity, trialStart;
        public Vector2 mouseAdjustment;
        public float facingAtTouch, crouchAtTouch;
        public FootworkSample[] afterPlay;
    }

    internal enum Drill
    {
        Front, Short, Left, Right, StepLeft, StepRight, High, ReachLeft, ReachRight,
        Timing, Steer, Push, Brake, Chest, Head,
        Lunge, Dive, RollLeft, RollRight, Pancake, OutOfReach,
        Spike, Tip, Small, Cross, Line, Forced, BackAttack, Block, MoveBlock,
        SetHigh, SetQuick, JumpSet, LowSet, Dump, OneSet,
        UnderServe, OverServe, FloatServe, JumpFloat, JumpPower, Pending, NetDrive, TapeDrop
    }

    internal sealed partial class TrainingTrial
    {
        public const float Dt = 1f / 120f;
        public const float PassPlane = 2.20f;
        public const float ArmRadius = 0.059f;
        public readonly VolleyBall Ball = new VolleyBall();
        public readonly PlayerMotor Player;
        public readonly AthleteView Body;
        public TrialReport Report { get; private set; }
        public Drill Drill { get; private set; }
        public bool Easy { get; private set; } = true;
        public bool IsDive => Drill >= Drill.Lunge && Drill <= Drill.OutOfReach;
        public bool IsNet => Drill >= Drill.Spike && Drill <= Drill.OneSet;
        public bool IsSet => Drill >= Drill.SetHigh && Drill <= Drill.OneSet;
        public bool IsServe => Drill >= Drill.UnderServe && Drill <= Drill.JumpPower;
        public bool NetTest => Drill == Drill.NetDrive || Drill == Drill.TapeDrop;
        public bool IsAttack => Drill >= Drill.Spike && Drill <= Drill.BackAttack;
        public bool LockView => IsServe && !WaitingServe && Clock < 0 ||
            Tracking && (IsSet ? SetterLocked : !IsAttack || !Player.Grounded)
            || (Report.passed && !Ball.Landed && Clock < followThroughUntil);
        public Vector3 Eye(Vector3 normal) => IsDive ? DiveEye(normal) :
            normal - Vector3.up * (.32f * passBend);
        public SkillItem Item { get; private set; }
        public bool Tracking => Clock >= 0 && !WaitingServe && !Report.contacted && !Ball.Landed;
        public float Clock { get; private set; }
        public float Remaining => Report.predictedTime - Clock;
        public int CameraIndex;
        public bool HasAppeared => Clock >= 0;
        public bool RepeatDue => Ball.Landed && Ball.FlightTime - Ball.LandTime > 2.75f;
        internal MotionInput Applied { get; private set; }
        internal bool Refeeding { get; set; }
        public bool DidPass, DidBounce, DidNet, DidDeflect;
        private Vector3 stance;
        private Vector2 adjustment;
        private float bodyYaw, lastLookLock;
        private int count;
        private readonly AthleteProfile profile;
        private ArmPose last;
        private AthleteView.PowerStroke powerStroke;
        private struct ArmPose
        {
            public Vector3 l0, l1, r0, r1;
            public Vector3 Hands => (l1 + r1) * 0.5f;
        }

        public TrainingTrial(AthleteProfile athlete, AthleteView body)
        {
            profile = athlete;
            Player = new PlayerMotor(athlete);
            brakeRate = Mathf.Max(.01f, athlete.braking);
            Body = body;
            Begin(Drill.Front, true, 2.2f);
        }

        public void Begin(Drill next, bool easy, float wait, bool reset = true)
        {
            if (reset) Player.Reset();
            else Player.LastPress = -100;
            if (reset && next == Drill.Short) Player.Feet.z = -3.6f;
            Refeeding = false;
            Applied = default;
            footworkCount = footworkTick = 0;
            settleUntil = -1;
            passBend = passReach = touchReach = 0;
            shortBraking = false;
            followThroughUntil = -1;
            powerStroke = default;
            cushionTicks = 0;
            Clock = -wait;
            adjustment = Vector2.zero;
            Drill = next;
            Easy = easy;
            DidPass = DidBounce = DidNet = DidDeflect = false;
            ResetDive();
            WaitingServe = false;
            serveAge = 99;
            Item = SkillCatalog.Find(next);
            Report = new TrialReport {
                mode = easy ? "Easy" : "Pro", build = Application.version, number = ++count,
                buildId = ReleaseInfo.Current.buildId, sourceCommit = ReleaseInfo.Current.sourceCommit,
                codeSha256 = ReleaseInfo.Current.codeSha256, modified = ReleaseInfo.Current.modified,
                profileSha256 = ReleaseInfo.Digest(JsonUtility.ToJson(profile)),
                physicsHz = Mathf.RoundToInt(1f / Dt),
                startedUtc = DateTime.UtcNow.ToString("o"), trialStart = Player.Feet,
                drill = Item.Id, title = Item.Title, group = Item.Group, prompt = Item.Focus,
                randomSeed = 2863 + (int)next * 731, result = "准备", bodyPart = ""
            };
            if (NetTest) BeginNetTest(reset);
            else if (IsNet) BeginNet(next, reset);
            else if (IsDive) BeginDive(next, reset);
            else if (IsServe) BeginServe(reset);
            else BeginPass(next);
            Report.recordedLaunch = true;
            Report.feedDrag = Ball.Air;
            Report.initialYaw = Player.Yaw;
            bodyYaw = Player.Yaw;
            lastLookLock = Clock-1;
            Report.trialStart = Player.Feet;
            last = UpdateBody();
        }

        private void BeginNetTest(bool reset)
        {
            // A ball from behind the defender is sent into our own net. Only
            // the launch is prescribed. Predict a stance with the same solver.
            bool drive=Drill==Drill.NetDrive;
            var r=Report;
            r.feedOrigin=drive ? new Vector3(1.75f,2.27f,-5f) : new Vector3(.64f,2.2f,-3.7f);
            Vector3 aim=drive ? new Vector3(.20f,1.96f,-.109f) : new Vector3(.14f,2.413f,-.116f);
            float seconds=drive ? .232f : .50f;
            r.feedVelocity=VolleyBall.Aim(r.feedOrigin,aim,seconds,true);
            Ball.Launch(r.feedOrigin,r.feedVelocity,Vector3.zero,true);
            var prediction=new VolleyBall();
            prediction.Launch(r.feedOrigin,r.feedVelocity,Vector3.zero,true);
            for(int i=0;i<240 && !prediction.Landed;i++)
            {
                prediction.Step(Dt);
                if (prediction.NetHits>0 && prediction.Position.y<=1.06f) break;
            }
            stance=Vector3.ProjectOnPlane(prediction.Position,Vector3.up)-Vector3.forward*.68f;
            if(reset) Player.Feet=stance;
            r.predictedTime=prediction.FlightTime;
            r.adjustmentStart=(float)CalibrationMath.AdjustmentStart(0,r.predictedTime);
        }

        private void BeginPass(Drill next)
        {
            bool shortBall = next == Drill.Short;
            float side = next == Drill.Left ? -1.65f : next == Drill.Right ? 1.65f : 0;
            Vector3 origin = shortBall ? new Vector3(0, 3, 1) : new Vector3(-side * 0.32f, 2.7f, 5.8f);
            float t = shortBall ? .96f : next == Drill.Front ? 1.34f : 1.52f;
            if (next == Drill.StepLeft || next == Drill.StepRight) side = next == Drill.StepLeft ? -1.04f : 1.04f;
            if (next == Drill.ReachLeft || next == Drill.ReachRight)
            {
                side = next == Drill.ReachLeft ? -.68f : .68f;
                origin = new Vector3(0, 3.42f, 1.35f);
                t = .365f;
            }
            if (next == Drill.Timing || next == Drill.Steer) t = 1.34f;
            if (next == Drill.Brake) { origin = new Vector3(0,3.52f,1.95f); t = .39f; }
            if (next == Drill.Push) { origin = new Vector3(0,2.82f,1.6f); t = 1.33f; }
            // Feed at forearm height, never towards the moving player.
            Vector3 target = new Vector3(side, 1.03f, shortBall ? -1.905f : -4.33f);
            if (next == Drill.High) target = new Vector3(0,1.97f,-4.63f);
            if (next == Drill.ReachLeft || next == Drill.ReachRight) target = new Vector3(side,1.03f,-4.55f);
            if (next == Drill.Head || next == Drill.Chest)
                target = new Vector3(0,next == Drill.Head ? 1.61f : 1.21f,-4.75f);
            Vector3 initial = VolleyBall.Aim(origin, target, t, !shortBall);
            stance = target - Vector3.forward * 0.67f;
            stance.y = 0;
            if (next == Drill.High || next == Drill.Head || next == Drill.Chest) stance = PlayerMotor.Start;
            Ball.Launch(origin, initial, Vector3.zero, !shortBall);
            Report.feedOrigin = origin;
            Report.feedVelocity = initial;
            Report.predictedTime = t;
            Report.adjustmentStart = (float)CalibrationMath.AdjustmentStart(0, t);
        }

        public void UpdateView() { last = UpdateBody(); }

        private ArmPose UpdateBody()
        {
            var p = Player;
            if (IsNet || IsDive || IsServe)
            {
                // DivePose owns the airborne phase of a horizontal save.
                // Do not blend a vertical jump into its takeoff for one frame.
                bool blocker = Drill == Drill.Block || Drill == Drill.MoveBlock;
                float gait = IsAttack ? AttackGait : 1;
                Vector3 strideVelocity = new Vector3(p.Velocity.x*gait,p.Velocity.y,p.Velocity.z*gait);
                Body.Pose(p.Feet, bodyYaw, strideVelocity, p.Grounded || Diving,
                    IsDive ? SaveCrouch : IsAttack ? AttackCrouch : IsSet ? SettingCrouch :
                    IsServe ? ServiceBend : blocker ? BlockBend() : p.Crouch, p.Receive,
                    p.Stride, CameraIndex == 0, extendedKnee: IsAttack ? 158f :
                    Drill == Drill.Block || Drill == Drill.MoveBlock ? 170f : 0, loadForward: leanIn,
                    drive: Diving ? p.Drive * (1 - Ease(saveAge, 0, .14f)) : p.Drive*gait,
                    blockFlight: blocker && !p.Grounded ? Clock-Report.jumpTime+Dt : -1);
                if (IsNet) NetPose();
                else if (IsDive) DivePose();
                else ServePose();
                if ((IsAttack || ServeJump) && !p.Grounded)
                    Body.BalanceFlight(Clock-Report.jumpTime+Dt, 2*Report.takeoffVelocity.y/9.81f);
            }
            else PassPose();
            Body.LookAtBall(Ball.Position, Diving);
            if (!LockView && !Diving)
                Body.LookAround(Mathf.DeltaAngle(bodyYaw,p.Yaw),p.Pitch,Ease(Clock-lastLookLock,0,.22f));
            ArmPose a;
            Body.ArmPoints(out a.l0, out a.l1, out a.r0, out a.r1);
            return a;
        }

        private float BlockBend()
        {
            // The jump button can be held for an arbitrary time. Load early
            // and start extending as the ball reaches the blocking window.
            float Load(float held,float eta) =>
                Ease(held,0,.105f)*(.13f+.21f*Ease(eta,.34f,.56f));
            if (!Player.Grounded)
            {
                float elapsed = Clock-Report.jumpTime;
                float initial = Load(Report.chargeSeconds-Dt,Remaining+elapsed+Dt);
                return initial * Ease(elapsed,.112f,-Dt);
            }
            float age = Clock-Report.jumpLandingTime;
            float absorb = Report.jumpLanded ? .52f*Ease(age,0,.10f)*Ease(age,.33f,.10f) : 0;
            return Mathf.Max(absorb, Player.Charging ? Load(Player.Hold,Remaining) : 0);
        }

        public void Tick(MotionInput input)
        {
            MotionInput original = input;
            if (!WaitingServe) Clock += Dt;
            var r = Report;
            bool tracking = Tracking;
            if (input.Pass || input.RightClick) r.lastButton = input.Pass ? "左键" : "右键";
            if (IsNet) NetInput(ref input);
            else if (IsServe) ServeInput(ref input);
            else if (input.Pass && tracking) { r.clickTime = Clock; r.presses++; }
            if (!IsNet && tracking && !Easy && Clock >= r.adjustmentStart && Clock <= r.predictedTime + 0.12f)
            {
                adjustment += input.Mouse;
                adjustment.x = Mathf.Clamp(adjustment.x, -185, 185);
                adjustment.y = Mathf.Clamp(adjustment.y, -185, 185);
                r.mouseAdjustment = adjustment / 185;
            }
            int jumps = Player.Jumps;
            Vector3 feet = Player.Feet;
            float speed = Player.Speed;
            if (IsDive) DiveInput(ref input);
            if (Drill == Drill.Short) BrakeShort(ref input);
            Applied = input;
            if (!Diving) Player.Tick(Dt, input, Clock, Easy && !IsNet && !IsDive && !IsServe,
                LockView, stance, Remaining, IsSet, Drill == Drill.Block || Drill == Drill.MoveBlock);
            if (WaitingServe || (IsServe && Clock < 0)) HoldServiceBall();
            // Small free-look turns start at the neck. Align shoulders when
            // the feet move or a play begins. Keep the control axes unchanged.
            float turn = Mathf.DeltaAngle(bodyYaw,Player.Yaw);
            bool align = LockView || Diving || Player.Speed > .25f || Player.Charging || Player.Active;
            if (LockView || Diving) lastLookLock = Clock;
            float swivel = align ? 0 : Mathf.Clamp(turn,-24,24);
            bodyYaw = Mathf.MoveTowardsAngle(bodyYaw,Player.Yaw-swivel,Dt*(align ? 350 : 165));
            if (Player.Jumps > jumps)
            {
                r.jumps++;
                r.chargeSeconds = Player.LastCharge;
                r.jumpHeight = Player.LastRise;
                r.approachSpeed = speed;
                r.jumpTime = Clock;
                r.takeoffFeet = feet;
                r.takeoffVelocity = Player.Velocity + Vector3.up * (9.81f * Dt);
                r.jumpLanded = false;
                r.jumpLandingTime = 0;
                r.jumpLandingFeet = Vector3.zero;
            }
            if (r.jumps > 0 && Player.LandedSpeed > 0)
            {
                r.jumpLanded = true;
                r.jumpLandingTime = Clock;
                r.jumpLandingFeet = Player.Feet;
            }
            var now = UpdateBody();
            if (Clock >= 0 && !WaitingServe)
            {
                if (r.result == "准备") r.result = "来球";
                Vector3 start = Ball.Position;
                int hits = Ball.NetHits;
                bool landed = Ball.Landed;
                if (cushionTicks > 0) ReleaseOverhead();
                Ball.Step(Dt);
                if (Ball.NetHits > hits) DidNet = true;
                if (!r.contacted && !Ball.Landed)
                {
                    if (IsNet) NetContact(start, now);
                    else if (IsDive) DiveContact(start, now);
                    else if (IsServe) ServeContact(start, now);
                    else if (Ball.Position.z < -0.15f && (!NetTest || Ball.NetHits>0)) Contact(start, now);
                }

                if (r.passed && !landed)
                {
                    r.passApex = Mathf.Max(r.passApex, Ball.Position.y);
                    if (!r.measuredAtSetter && start.y >= PassPlane && Ball.Position.y < PassPlane)
                    {
                        r.measuredAtSetter = true;
                        r.setterCrossing = Vector3.Lerp(start, Ball.Position,
                            Mathf.InverseLerp(start.y, Ball.Position.y, PassPlane));
                    }
                }
                if (Ball.Landed && !landed)
                {
                    DidBounce = true;
                    r.landed = true;
                    r.landingCenter = Ball.FirstLanding;
                    r.landingTime = Ball.LandTime;
                    r.netHits = Ball.NetHits;
                    if (!r.contacted) r.result = "未接到";
                    else if (IsServe) r.result = r.landingCenter.z <= 0 ? "未过网" :
                        (Mathf.Abs(r.landingCenter.x) > 4.5f || r.landingCenter.z > 9) ? "发球出界" : "发球界内";
                    else if (r.passed && !IsNet && !IsServe && !IsDive) r.result = Ball.FirstLanding.z > 0 ? "一传过网" :
                        Ball.NetHits > hitsAtReceive ? "触网" : "垫球完成";
                }
            }
            if (r.landed) CaptureFootwork(original);
            last = now;
        }

        private int hitsAtReceive;

        // Sub-sample relative motion: an arm may travel as far as the ball during a swing.
        private void Contact(Vector3 start, ArmPose now)
        {
            Vector3 incoming = Ball.Velocity;
            var r = Report;
            for (int k = 1; k <= 3; k++)
            {
                float a = k / 3f;
                Vector3 p = Vector3.Lerp(start, Ball.Position, a);
                Vector3 lw = Vector3.Lerp(last.l1, now.l1, a), rw = Vector3.Lerp(last.r1, now.r1, a);
                Vector3 near = Closest(p, Vector3.Lerp(last.l0, now.l0, a), lw);
                Vector3 other = Closest(p, Vector3.Lerp(last.r0, now.r0, a), rw);
                if ((other - p).sqrMagnitude < (near - p).sqrMagnitude) near = other;
                if (Player.Receive >= 0.78f && passType != "左手" && passType != "右手")
                {
                    var hands = Closest(p, lw, rw);
                    if ((hands - p).sqrMagnitude < (near - p).sqrMagnitude) near = hands;
                }
                float gap = Vector3.Distance(p, near) - (VolleyBall.Radius + ArmRadius);
                r.closestArmGap = Mathf.Min(r.closestArmGap, Mathf.Max(0, gap));
                if (gap <= 0)
                {
                    if (Player.Active)
                    {
                        r.action = passType;
                        hitsAtReceive = Ball.NetHits;
                        Record(p, incoming, passType == "双臂垫球" ? "前臂" : passType);
                        Receive(p, now);
                    }
                    else Deflect(p, near, ArmRadius, "手臂");
                    return;
                }
                Vector3 hips = Player.Feet + Vector3.up * (0.87f - (Player.Crouch + passBend) * 0.30f);
                // A rounded head and a bounded, flat chest give different normals.
                Vector3 plate = hips + Player.Forward*.14f;
                var trunk = plate + Player.Right*Mathf.Clamp(Vector3.Dot(p-plate, Player.Right),-.17f,.17f)
                    + Vector3.up*Mathf.Clamp(p.y-plate.y,0,.51f);
                var head = hips + Vector3.up * 0.73f + Player.Forward * 0.06f;
                if ((p - head).magnitude <= 0.238f) { Deflect(p, head, 0.133f, "头部"); return; }
                if ((p - trunk).magnitude <= VolleyBall.Radius+.035f) { Deflect(p, trunk, .035f, "躯干"); return; }
            }
        }

        private static Vector3 Closest(Vector3 q, Vector3 a, Vector3 b)
        {
            var d = b - a;
            return a + d * Mathf.Clamp01(Vector3.Dot(q - a, d) / Mathf.Max(1e-7f, d.sqrMagnitude));
        }

        private void Record(Vector3 p, Vector3 velocity, string part)
        {
            var r = Report;
            r.contacted = true;
            r.bodyPart = part;
            if (string.IsNullOrEmpty(r.action)) r.action = part;
            r.contactTime = Clock;
            r.contactPoint = p;
            r.incoming = velocity;
            r.playerAtTouch = Player.Feet;
            r.moveAtTouch = Player.Velocity;
            r.facingAtTouch = Player.Yaw;
            r.crouchAtTouch = Player.Crouch + passBend;
        }

        private void Deflect(Vector3 p, Vector3 near, float radius, string part)
        {
            var n = (p - near).normalized;
            var rel = Ball.Velocity - Player.Velocity;
            if (Vector3.Dot(rel, n) >= 0) return;
            Record(p, Ball.Velocity, part);
            var outSpeed = Vector3.Reflect(rel, n) * 0.48f + Player.Velocity;
            Ball.Strike(near + (radius + VolleyBall.Radius + 0.001f) * n, outSpeed, Ball.Spin);
            Report.outgoing = outSpeed;
            Report.result = part + "碰球";
            DidDeflect = true;
        }

        private void Receive(Vector3 at, ArmPose now)
        {
            var r = Report;
            float side = Vector3.Dot(at - Player.Feet, Player.Right);
            float mismatch = Mathf.Clamp01(Mathf.Abs(side) / 0.29f +
                (1 - Player.Receive) * 0.65f + Player.Speed * 0.064f);
            float off = Mathf.Clamp01(Mathf.Abs(Vector3.Dot(Player.Forward, Vector3.right)));
            float instability = Mathf.Clamp01(mismatch + off * 0.5f);
            r.aimD90 = Mathf.Lerp(0.25f, 1.1f, instability);
            // Keep contact noise stable for R, separately from the initial ball state.
            System.Random rng = new System.Random(r.randomSeed);
            double gaussian = Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) *
                CalibrationMath.SigmaFromD90(r.aimD90);
            double phi = 2 * Math.PI * rng.NextDouble();
            float dx = (float)(gaussian * Math.Cos(phi));
            float dz = (float)(gaussian * Math.Sin(phi));
            Vector2 trim = r.mouseAdjustment;
            float inertia = Easy ? 0.08f : 0.21f;
            // Opening the platform to lift a soft feed mainly adds height. A
            // fast ball carries through a firm platform unless the player yields.
            float pace = Mathf.Abs(Vector3.Dot(r.incoming, Player.Forward));
            float light = Mathf.InverseLerp(6.4f, 4f, pace);
            float heavy = Mathf.InverseLerp(10f, 15f, pace);
            float rebound = Easy ? 0 : heavy * Mathf.Clamp01(1 + 1.25f * trim.y);
            float depth = trim.y * Mathf.Lerp(.85f, .14f, Mathf.Max(light, heavy));
            float steer = trim.x * (trim.x < 0 ? 3.08f : 2.25f);
            Vector3 goal = new Vector3(1.04f + side * 2.5f + dx + steer +
                Mathf.Clamp(Player.Forward.x * (Easy ? 0.3f : 1.6f), -1.6f, 1.6f),
                PassPlane, -1.04f + dz + depth + rebound * 2.65f);
            float duration = 1.51f + trim.y * (.12f + light*.065f) * (1 - heavy)
                + .14f * rebound;
            Vector3 send = VolleyBall.Aim(at, goal, duration, Drill != Drill.Short);
            send += Player.Velocity * inertia;
            // An off-centre strike retains more of the incoming horizontal impulse.
            Vector3 relative = r.incoming - Player.Velocity;
            Vector3 residual = new Vector3(relative.x, 0, relative.z) * (Easy ? 0.02f : 0.061f);
            send += residual * instability;
            send.y += Mathf.Clamp((now.Hands.y - last.Hands.y) / Dt, -1, 2) * 0.13f;
            send = Vector3.ClampMagnitude(send, 11.25f);
            bool overhead = passType == "双手上手";
            if (overhead) cushionTicks = CushionTime;
            Ball.Strike(at, overhead ? r.incoming * .22f : send,
                new Vector3(-1.4f, side * 6f, -trim.x * 4f));
            followThroughUntil = Clock + duration / 3f;
            r.outgoing = send;
            r.passed = true;
            r.result = passType == "双臂垫球" ? "已垫起" : passType + "起球";
            DidPass = true;
        }

        public string Snapshot(string camera, bool slow)
        {
            var snapshot = SnapshotData(camera, slow);
            // Keep late movement out of the fixed-size replay header.
            if (footworkCount != 0) snapshot.afterPlay = RecentFootwork();
            return JsonUtility.ToJson(snapshot);
        }

        internal TrialReport SnapshotData(string camera, bool slow)
        {
            var r = Report.Copy();
            r.flightTime = Ball.FlightTime;
            r.setTarget = IsSet ? NetTarget : 0;
            r.netHits = Ball.NetHits;
            r.currentBall = Ball.Position;
            r.currentVelocity = Ball.Velocity;
            r.feet = Player.Feet;
            r.currentMovement = Player.Velocity;
            r.facingNow = Player.Yaw;
            r.athleteGrounded = Player.Grounded;
            r.charging = Player.Charging;
            r.heldNow = Player.Hold;
            r.timeSinceFeed = Clock;
            r.slowMotion = slow;
            r.view = camera;
            r.feedbackPhase = Clock < 0 ? "准备" : Ball.Landed ? "落地" : "飞行";
            if (r.closestArmGap > 900) r.closestArmGap = -1;
            return r;
        }
    }
}
