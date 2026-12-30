using System;
using UnityEngine;

namespace ProjectVolley
{
    [Serializable]
    internal struct ReboundEvent
    {
        public string surface,otherSurface;
        public float time;
        public Vector3 point,normal,surfaceVelocity,incoming,outgoing,spinBefore,spinAfter;
    }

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
        public string group, action = "", prompt, contactCue;
        public string buildId, sourceCommit, codeSha256, profileSha256;
        public bool modified;
        public int physicsHz;
        public int round;
        public int setTarget;
        public string lastButton = "";
        public int number, randomSeed, jumps, presses, netHits, passiveTouches;
        public bool landed, slowMotion, contacted, passed, measuredAtSetter;
        public bool emergencyLift;
        public bool recordedLaunch, feedDrag;
        public float initialYaw;
        public bool athleteGrounded, charging, jumpLanded;
        public float jumpTime, jumpLandingTime, heldNow, timeSinceFeed, facingNow, approachSpeed;
        public Vector3 takeoffFeet, takeoffVelocity, jumpLandingFeet, currentMovement;
        public float actionPressTime = -1, scheduledActionTime = -1;
        // Seconds from swept contact to the end of the saved physics tick.
        // Older archives and contacts resolved at the tick boundary use 0.
        public float contactTailSeconds;
        // Keep the action classification and the actual first surface
        // separate. Only the latter identifies a fingertip or a wrist.
        public string contactSurface;
        // A two-hand block starts at a single probe. Its load may be
        // shared between several fingers on different moving hands.
        public int blockContacts;
        public Vector3 blockNormal,blockVelocity;
        public ReboundEvent[] rebounds;
        // These events affect the visible ball only. They must never turn
        // a miss into a touch or change the original passive-touch count.
        public ReboundEvent[] afterLandingRebounds;

        // Reports are shallow snapshots. Never append in place to an old
        // feedback note while its ball is still bouncing on the live court.
        internal void AddRebound(ReboundEvent item,bool afterLanding=false)
        {
            var events=afterLanding ? afterLandingRebounds : rebounds;
            int i=events?.Length ?? 0;
            if (i>=(afterLanding ? 64 : 16)) return;
            Array.Resize(ref events,i+1);
            events[i]=item;
            if (afterLanding) afterLandingRebounds=events;
            else rebounds=events;
        }
        // Actual hand support during a compliant overhead touch. A release
        // may be earlier than the scheduled end if the ball gets away.
        public int supportPulses;
        public float maxSupportGap,releaseTime=-1;
        public Vector3 releasePoint;
        public bool earlyRelease;
        public int contactProbe=-1;
        public Vector3 surfacePoint, surfaceNormal, surfaceVelocity;
        // Requested versus feasible single-stroke impulse in the instantaneous
        // frame of the contact patch. Excludes multi-tick finger pushes.
        public Vector3 requestedLaunch, requestedSpin, spinAtTouch, launchSpin;
        public float correctedClosingSpeed, relativeSpeedScale;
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
        public Vector3 Eye(Vector3 normal)
        {
            if (IsDive) return DiveEye(normal);
            normal.y-=.32f*passBend;
            // Follow the actual leg extension, not a separate crouch curve.
            // Dampen the smaller oscillations of running and receiving.
            float jump = IsNet || IsServe || !Player.Grounded || Player.Pushing ? 1 :
                Player.Charging ? Ease(Player.PlantTime,0,.067f) :
                Report.jumpLanded ? Ease(Clock-Report.jumpLandingTime,.38f,.17f) : 0;
            var skull=Body.HeadPoint;
            normal.y=Mathf.Lerp(normal.y,skull.y,Mathf.Lerp(.37f,1,jump));
            if (LateralPass)
            {
                float age=Report.contacted ? Clock-Report.contactTime : -Remaining;
                float side=Ease(age,-.44f,-.121f)*Ease(age,.52f,.105f);
                var offset=skull-Player.Feet-Player.Forward*.13f;
                normal+=side*(Player.Right*Mathf.Clamp(.9f*Vector3.Dot(offset,Player.Right),-.23f,.23f)+
                    Player.Forward*Mathf.Clamp(.65f*Vector3.Dot(offset,Player.Forward),-.068f,.126f));
            }
            return normal;
        }

        // Direction of attention only. No part of this predictor moves
        // the player's heading or changes the lock or input windows.
        internal float FrameTouch(float pitch)
        {
            if (IsServe && !Underhand && !Report.contacted)
            {
                // Begin looking up during the hand lift. Chasing the ball
                // below the chin leaves it out of view on release.
                float age=Clock+TossLift;
                float toss=33-97*Ease(age,6*Dt,32*Dt);
                return Mathf.Lerp(Mathf.Min(pitch,toss),pitch,Ease(age,33*Dt,49*Dt));
            }
            if (IsSet && settingForm==SettingForm.Platform)
            {
                float pre=Ease(Remaining,.273f,.078f)*Ease(Remaining,-.125f,-.012f);
                return Mathf.Lerp(pitch,28,pre);
            }
            if (Drill==Drill.Chest && Report.presses==0)
                return Mathf.Lerp(pitch,38,Ease(Remaining,.236f,.055f));
            if (LateralPass)
                pitch+=8*Ease(Remaining,.197f,.076f)*Ease(Remaining,-.15f,-.013f);
            return pitch;
        }
        public SkillItem Item { get; private set; }
        public bool Tracking => Clock >= 0 && !WaitingServe && !Report.contacted && !Ball.Landed;
        public float Clock { get; private set; }
        public float Remaining => Report.predictedTime - Clock;
        // Anticipate the last planted sample from the incoming ball. The
        // command still decides whether and when a jump is actually taken.
        internal float PlantETA => ServeJump ? Mathf.Ceil((tossDuration-jumpLead)/Dt)*Dt-Clock :
            Remaining-39*Dt;
        public int CameraIndex;
        public bool HasAppeared => Clock >= 0;
        public bool RepeatDue => Ball.Landed && Ball.FlightTime - Ball.LandTime > 2.75f;
        internal MotionInput Applied { get; private set; }
        internal bool Refeeding { get; set; }
        internal bool ReviewOldGait;
        private int poseStep;
        public bool DidPass, DidBounce, DidNet, DidDeflect;
        private Vector3 stance;
        private Vector2 adjustment;
        private float platformTurn;
        private float bodyYaw, lastLookLock;
        private int count;
        private readonly AthleteProfile profile;
        private ArmPose last;
        private AthleteView.PowerStroke powerStroke;
        private struct ArmPose
        {
            public Vector3 l0, l1, r0, r1;
            public HandSurface left, right;
            public BodySurface body;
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
            ResetPressure();
            Clock = -wait;
            adjustment = Vector2.zero;
            platformTurn=0;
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
            ResetGait(reset);
            poseStep = 0;
            Body.ResetArticulation();
            Body.ResetFlight();
            Body.SetBlink(0);
            last = UpdateBody();
        }

        private float netPlatformTime;
        private Vector3 netPlatformPoint;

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
            netPlatformTime=0;
            float centreAtDig=drive ? 1.22f : 1.12f;
            for(int i=0;i<240 && !prediction.Landed;i++)
            {
                var previous=prediction.Position;
                prediction.Step(Dt);
                if (prediction.NetHits>0 && previous.y>centreAtDig && prediction.Position.y<=centreAtDig)
                {
                    float a=Mathf.InverseLerp(previous.y,prediction.Position.y,centreAtDig);
                    netPlatformTime=prediction.FlightTime-Dt*(1-a);
                    netPlatformPoint=Vector3.Lerp(previous,prediction.Position,a);
                }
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
            Vector3 initial = VolleyBall.Aim(origin, target, t, true);
            stance = target - Vector3.forward * 0.67f;
            stance.y = 0;
            if (next == Drill.High || next == Drill.Head || next == Drill.Chest) stance = PlayerMotor.Start;
            Ball.Launch(origin, initial, Vector3.zero, true);
            Report.feedOrigin = origin;
            Report.feedVelocity = initial;
            Report.predictedTime = t;
            Report.adjustmentStart = (float)CalibrationMath.AdjustmentStart(0, t);
        }

        public void UpdateView()
        {
            last=UpdateBody();
            Body.FaceReaction(Report,Ball.Position,Ball.Velocity,Clock);
        }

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
                if (Report.jumpLanded && p.Grounded && !p.Charging && !p.Pushing)
                {
                    float release=Ease(Clock-Report.jumpLandingTime,.52f,.86f);
                    var follow=Vector3.Lerp(p.PostureVelocity,p.Velocity,release);
                    strideVelocity.x=follow.x*gait;
                    strideVelocity.z=follow.z*gait;
                }
                Body.Pose(p.Feet, bodyYaw, strideVelocity, p.Grounded || Diving,
                    IsDive ? SaveCrouch : IsAttack ? AttackCrouch : IsSet ? SettingCrouch :
                    IsServe ? ServiceBend : blocker ? BlockBend() : p.Crouch, p.Receive,
                    p.Stride, CameraIndex == 0, extendedKnee: IsAttack ? 158f :
                    Drill == Drill.Block || Drill == Drill.MoveBlock ? 170f : 0, loadForward: leanIn,
                    drive: Diving ? p.Drive * (1 - Ease(saveAge, 0, .14f)) : IsServe ? p.PostureDrive :
                        (blocker || IsAttack || IsSet ? p.PostureDrive : p.Drive)*gait,
                    blockFlight: blocker && !p.Grounded ? Clock-Report.jumpTime+Dt : -1);
                if (IsNet) NetPose();
                else if (IsDive) DivePose();
                else ServePose();
            }
            else PassPose();
            if (!ReviewOldGait) PoseGait();
            if (!IsSet && !IsDive && !IsServe && !IsNet && passType=="双臂垫球" && platformTurn!=0)
            {
                float reach=Report.contacted ? touchReach*Ease(Clock-Report.contactTime,.33f,.07f) : PassReach();
                Body.SteerPlatform(5.6f*platformTurn*reach);
            }
            if (IsSet && p.Grounded) LoadPlatform();
            if (IsNet || IsServe || IsSet) Body.MakeRoomForArm(setting:IsSet);
            if (!Diving) Body.JumpMotion(this);
            if((Drill==Drill.Block || Drill==Drill.MoveBlock) && Report.jumpLanded && p.Grounded)
                Body.WithdrawGuard(Clock-Report.jumpLandingTime);
            Body.LookAtBall(Ball.Position, Diving);
            if (!LockView && !Diving)
                Body.LookAround(BodyLook,p.Pitch,Ease(Clock-lastLookLock,0,.22f));
            if (Report.contacted && p.Grounded && !Diving)
                Body.AbsorbImpact(Report,Clock-Report.contactTime+Report.contactTailSeconds);
            // The two wrists can still close together after release.
            bool press=cushionTicks>0 || pressureActive;
            Body.FinishArticulation(poseStep,press);
            if (press)
            {
                FollowPressure();
                Body.SettleGrip();
            }
            Body.RecordSupport(this);
            if (IsDive && !Diving) Body.TrackChase(poseStep);
            ArmPose a=default;
            Body.ArmPoints(out a.l0, out a.l1, out a.r0, out a.r1);
            int offset = (poseStep&1)*2;
            a.left=skin[offset];
            a.right=skin[offset+1];
            Body.ContactSkin(a.left,a.right);
            a.body=torso[poseStep&1];
            Body.ContactBody(a.body);
            return a;
        }

        private float BlockBend()
        {
            // The jump button can be held for an arbitrary time. Load early
            // and start extending as the ball reaches the blocking window.
            float Load(float held,float eta) =>
                PlayerMotor.LoadShare(held,.204f)*(.13f+.21f*Ease(eta,.34f,.56f));
            if (!Player.Grounded)
            {
                float elapsed = Clock-Report.jumpTime;
                float initial = Load(Player.PlantTime-Dt,Remaining+elapsed+Dt);
                return initial * Ease(elapsed,.112f,-Dt);
            }
            float age = Clock-Report.jumpLandingTime;
            float absorb = Report.jumpLanded ? .52f*Ease(age,0,.10f)*Ease(age,.33f,.10f) : 0;
            return Mathf.Max(absorb, Player.Charging ? Load(Player.PlantTime,Remaining) : 0);
        }

        private bool AdjustmentStep => IsSet ? browTime==Report.predictedTime && netFeedPoint.z<-.22f :
            !IsNet && !IsDive && !IsServe && !NetTest && !ReachPass && Drill!=Drill.Head && Drill!=Drill.Chest;

        private Vector3 AdjustmentMark => IsSet ? browPoint-.265f*Player.Forward :
            stance+(Vector3.forward-Player.Forward)*(Drill==Drill.High ? .37f : .67f);

        // Evaluate a sample on the unplayed flight. This is a stance cue:
        // allow an on-time button press, but never assume a new run-up.
        // Check the real posed skin separately in the contact sweep.
        internal bool CanReachTouch(Vector3 position,float secondsAhead)
        {
            if (!Tracking || IsServe || secondsAhead<0 || position.y<VolleyBall.Radius ||
                position.z>(IsNet && !IsAttack && !IsSet ? .20f : 0)) return false;
            float until = Remaining-secondsAhead;
            if (until>.27f || until<-.22f) return false;
            var player = Player;
            var feet = player.Feet;
            var velocity = player.Velocity;
            float t = secondsAhead;
            if (Diving)
            {
                if (Mathf.Abs(saveAge+t-reachAt)>.09f || position.y>.60f) return false;
                var reach = position-feet-driveVelocity*t;
                float extension = Vector3.Dot(reach,saveDir);
                return extension>.65f && extension<1.36f &&
                    Mathf.Abs(Vector3.Dot(reach,Vector3.Cross(Vector3.up,saveDir)))<.54f;
            }
            bool airborne = !player.Grounded;
            float rise = 0;
            if (airborne)
            {
                feet += velocity*t;
                feet.y = Mathf.Max(0,feet.y-4.905f*t*t);
            }
            else
            {
                // Estimate a stop from the current velocity. An already
                // committed jump keeps the horizontal carry after push-off.
                float speed = player.Speed;
                float stop = Mathf.Min(t,speed/brakeRate);
                float travel = stop*(1-.5f*brakeRate*stop/Mathf.Max(.001f,speed));
                bool committed = player.Pushing || IsAttack && plantTicks>0;
                if (IsNet)
                {
                    float plant = IsAttack ? (committed ? plantTicks : PlantTicks)*Dt :
                        player.Pushing ? (1-player.PushPhase)*player.PlantDuration : ExtensionTicks*Dt;
                    float height = IsSet ? Mathf.Min(.4f,profile.standingRise) :
                        IsAttack ? Mathf.Lerp(profile.standingRise,profile.runningRise,
                            Mathf.InverseLerp(1.5f,4.6f,Mathf.Max(speed,approachPeak))) : profile.standingRise;
                    float up = Mathf.Sqrt(19.62f*height);
                    float air = Mathf.Max(0,t-plant);
                    if (!committed) air = Mathf.Min(air,up/9.81f);
                    rise = Mathf.Max(0,air*(up-4.905f*air));
                    if (committed) travel = Mathf.Min(t,plant)+air*(player.Pushing ? .70f : .48f);
                }
                feet += velocity*travel;
                // A hitter already running down the approach lane can keep
                // the current direction until the closing stride. Braking
                // immediately would hide the cue until too late to react.
                if (CanTimeAttack && Applied.Move.y>.2f && Mathf.Abs(Applied.Move.x)<.45f &&
                    ToPlant>0 && ToPlant<3.4f)
                {
                    float forward = Vector3.Dot(velocity,player.Forward);
                    float limit = Applied.Move.y*(Applied.Sprint ? profile.sprintSpeed : profile.forwardSpeed);
                    // Only extrapolate the closing strides of this run-up.
                    float run = Mathf.Clamp(Remaining-(AttackPlantTicks-PlantTicks)*Dt,0,Mathf.Min(t,.65f));
                    float ramp = Mathf.Clamp((limit-forward)/Mathf.Max(.01f,profile.acceleration),0,run);
                    float advance = forward*run+profile.acceleration*ramp*(run-.5f*ramp);
                    if (forward>0)
                        feet += player.Forward*Mathf.Max(0,Mathf.Min(ToPlant,advance)-forward*travel);
                }
                else if (CanTimeAttack && Applied.Move.sqrMagnitude<.01f && netFeedPoint.y>=2.54f)
                {
                    float time=Mathf.Clamp(t-AttackPlantTicks*Dt-stop,0,(AttackBufferTicks-AttackPlantTicks)*Dt);
                    float ramp=Mathf.Min(time,1.72f/Mathf.Max(.01f,profile.acceleration));
                    feet+=Vector3.ClampMagnitude(AttackStep(feet),profile.acceleration*ramp*(time-.5f*ramp));
                }
                if (AdjustmentStep && !committed && !player.Charging)
                {
                    var offset = AdjustmentMark-feet;
                    offset.y=0;
                    float window=Mathf.Min(PlayerMotor.ReceiveHold(Easy),Remaining);
                    bool stride=!IsNet && PlayerMotor.CanStride(offset,player.Forward,
                        Report.presses==0 ? window : Remaining+Clock-player.LastPress,Easy);
                    if (offset.sqrMagnitude<PlayerMotor.StepRange(Easy)*PlayerMotor.StepRange(Easy) || stride)
                    {
                        float limit=stride && Report.presses==0 ? window : PlayerMotor.StepWindow(Easy);
                        float time = Mathf.Max(0,Mathf.Min(t,limit)-stop);
                        float ramp = Mathf.Min(time,(stride ? PlayerMotor.StrideSpeed : PlayerMotor.StepSpeed(Easy))/Mathf.Max(.01f,profile.acceleration));
                        feet += Vector3.ClampMagnitude(offset,profile.acceleration*ramp*(time-.5f*ramp));
                    }
                }
            }
            var delta = position-feet;
            float side = Mathf.Abs(Vector3.Dot(delta,player.Right));
            float ahead = Vector3.Dot(delta,player.Forward);
            float high = delta.y-rise;
            if (IsAttack)
            {
                // The shoulder cannot supply maximum lateral, forward and
                // vertical extension at the same time. Use the same shoulder
                // offset as the pose plan and leave the final sweep to it.
                float reach=profile.standingReach+VolleyBall.Radius-1.42f;
                var arm=new Vector3(side-.201f,Mathf.Max(0,high-1.42f),ahead-.056f);
                return (airborne || rise>.08f) && (Easy || Report.presses>0 || t>.085f) &&
                    ahead>=(Easy ? -.09f : -.045f) && ahead<=.76f && side<=.70f && delta.y>1.74f &&
                    (!Easy || arm.sqrMagnitude<=reach*reach) &&
                    high<=profile.standingReach+VolleyBall.Radius;
            }
            if (IsSet)
            {
                if (!Easy && Report.presses==0 && t<.025f) return false;
                if (delta.y>=1.86f)
                {
                    if (netFeedPoint.z>-.22f && side>.16f)
                        return (airborne || rise>.14f) && side<=.64f && ahead>=.05f &&
                            ahead<=.49f && high<=2.24f;
                    return InSetWindow(ahead,side) && high<=2.21f;
                }
                return delta.y>=.72f && delta.y<=1.35f && ahead>=.38f && ahead<=.88f && side<=.39f;
            }
            if (IsNet)
                return (airborne || rise>.08f) && (Easy || blockLift>.46f || t>.06f) &&
                    ahead>.15f && ahead<.70f && side<.43f &&
                    delta.y>1.78f && high<=profile.standingReach+VolleyBall.Radius;
            if (IsDive && delta.y<.48f && t>.19f)
            {
                float range = 1.10f+Mathf.Min(.525f,t)*3.27f+player.Speed*.075f;
                return ahead>-.43f && ahead*ahead+side*side<=range*range;
            }
            if (!Easy && !player.Active && t<.025f) return false;
            if (delta.y>1.52f)
                return delta.y<2.20f && side<.36f && ahead>.18f && ahead<.65f;
            float span = ReachPass ? .79f : LateralPass ? .47f : Easy && Drill<=Drill.Brake ? .41f : .37f;
            return delta.y>.71f && side<span && ahead>.38f && ahead<.89f;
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
            // A mistimed press can arrive just after a passive brush. Retain
            // that error for review without re-opening the contact window.
            else if (input.Pass && (tracking || !r.passed && r.contacted && !r.landed &&
                r.presses==0 && Clock-r.contactTime<.20f))
            { r.clickTime = Clock; r.presses++; }
            if (!IsNet && tracking && !Easy && Clock >= r.adjustmentStart && Clock <= r.predictedTime + 0.12f)
            {
                adjustment += input.Mouse;
                adjustment.x = Mathf.Clamp(adjustment.x, -185, 185);
                adjustment.y = Mathf.Clamp(adjustment.y, -185, 185);
                r.mouseAdjustment = adjustment / 185;
            }
            if(!IsNet && !Easy && !r.contacted)
                platformTurn=Mathf.MoveTowards(platformTurn,r.mouseAdjustment.x,Dt*14);
            int jumps = Player.Jumps;
            Vector3 feet = Player.Feet;
            float speed = Player.Speed;
            if (IsDive) DiveInput(ref input);
            if (Drill == Drill.Short) BrakeShort(ref input);
            // Square the receiving line to the actual heading. A chase,
            // a one-hand reach at the tape and a net rebound each have
            // their own footwork. Never move the feet during a jump.
            bool receive = !IsNet && !IsDive && !IsServe;
            bool step = AdjustmentStep;
            var mark = step ? AdjustmentMark : stance;
            Applied = input;
            if (!Diving) Player.Tick(Dt, input, Clock, Easy && (receive || step),
                LockView, mark, tracking ? Remaining : 0, IsSet, Drill == Drill.Block || Drill == Drill.MoveBlock,
                freeJump: receive, adjustStep: step,
                coast: !ReviewOldGait && footworkMotion.CoastOnRelease &&
                    (!LockView && !DedicatedSteps && !ReachPass || IsSet && r.contacted),
                plantSteps: IsSet || IsServe || Drill==Drill.Block || Drill==Drill.MoveBlock ? ExtensionTicks : 0,
                servingJump: ServeJump && !WaitingServe && r.jumps==0);
            // Small free-look turns start at the neck. Align shoulders when
            // the feet move or a play begins. Keep the control axes unchanged.
            bool align = LockView || Diving || Player.Speed > .25f || Player.Charging || Player.Pushing || Player.Active;
            if (LockView || Diving) lastLookLock = Clock;
            FaceDirection(align);
            if (WaitingServe || (IsServe && Clock < 0)) HoldServiceBall();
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
            poseStep++;
            TickGait();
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
                if (!r.contacted && !landed)
                {
                    if (IsNet) NetContact(start, now);
                    else if (IsDive) DiveContact(start, now);
                    else if (IsServe) ServeContact(start, now);
                    else if (!NetTest || Ball.NetHits>0) Contact(start, now);
                    if (r.passed && !Player.Grounded && !Diving)
                    {
                        // A set takes the remaining impulse in ReleaseOverhead.
                        var launch=cushionTicks>0 ? r.incoming*.22f : r.outgoing;
                        Body.FlightRecoil(r.incoming-launch,r.surfacePoint,r.contactTailSeconds);
                    }
                }
                else if (!landed && !r.passed && r.passiveTouches>0 &&
                    FirstSurface(start,now,out var brush,out var point))
                    Deflect(point,brush,now);
                if (!landed && r.passed && IsNet && netRole==NetRole.Blocker &&
                    r.netHits==0 && Ball.NetHits==hits)
                    ContinueBlock(start,now);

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
                    if (!r.contacted) r.result = IsServe ? "发球失误" : "未接到";
                    else if (IsServe && r.passed) r.result = r.landingCenter.z <= 0 ? "未过网" :
                        (Mathf.Abs(r.landingCenter.x) > 4.5f || r.landingCenter.z > 9) ? "发球出界" : "发球界内";
                    else if (r.passed && !IsNet && !IsServe && !IsDive) r.result = Ball.FirstLanding.z > 0 ? "一传过网" :
                        Ball.NetHits > hitsAtReceive ? "触网" : "垫球完成";
                }
                if (Ball.Landed) LooseBall(now);
            }
            Body.FaceReaction(r,Ball.Position,Ball.Velocity,Clock);
            if (r.landed) CaptureFootwork(original);
            last = now;
        }

        private int hitsAtReceive;

        private void Contact(Vector3 start, ArmPose now)
        {
            var r=Report;
            if (!FirstSurface(start,now,out var contact,out var p)) return;
            float tail=(1-contact.at)*Dt;
            if (!contact.body && Player.ReceivingAt(Clock-tail))
            {
                r.action=passType;
                hitsAtReceive=Ball.NetHits;
                // The intent is a single-arm dig even when the forearm,
                // rather than the hand, made the first physical contact.
                bool forearm=contact.probe>HandSurface.Wrist && (passType=="左手" || passType=="右手");
                Record(p,contact,forearm ? contact.Region() : passType=="双臂垫球" ? "前臂" : passType);
                Receive(p,now);
                Ball.ContinueStrike(tail);
            }
            else if (EasyReceive(Clock-tail) && TryLift(p,contact))
                Ball.ContinueStrike(tail);
            else Deflect(p,contact,now);
        }

        // A late hand, shoulder or lower limb can keep a ball alive without
        // forming a platform. Use the actual moving patch, with no setter
        // targeting, no overhead hold and no second chance after a brush.
        private bool TryLift(Vector3 p,SkinHit hit)
        {
            var normal=(p-hit.centre).normalized;
            var incoming=Ball.IncomingAt(hit.at);
            var spin=Ball.SpinAt(hit.at);
            float speed=(incoming-hit.velocity).magnitude;
            var launch=Vector3.up*Mathf.Min(6.25f,.72f*speed)+
                Vector3.ProjectOnPlane(normal,Vector3.up)*Mathf.Min(2.4f,.28f*speed)+
                Vector3.ProjectOnPlane(hit.velocity,Vector3.up)*.25f;
            // A downward-facing or retreating patch may not be able to
            // release the ball upward. Keep the ordinary rebound in that
            // case, including its complete event history.
            var trial=new TrialReport { surfaceNormal=normal, surfaceVelocity=hit.velocity,
                incoming=incoming, spinAtTouch=spin };
            LimitStroke(trial,ref launch,ref spin);
            if (launch.y<=0) return false;
            string region=hit.Region();
            Record(p,hit,region);
            var r=Report;
            r.action=region+"救球";
            r.emergencyLift=true;
            r.requestedLaunch=trial.requestedLaunch;
            r.requestedSpin=trial.requestedSpin;
            r.correctedClosingSpeed=trial.correctedClosingSpeed;
            r.relativeSpeedScale=trial.relativeSpeedScale;
            r.launchSpin=trial.launchSpin;
            r.outgoing=launch;
            r.passed=true;
            r.result=region+"起球";
            hitsAtReceive=Ball.NetHits;
            followThroughUntil=Clock+.36f;
            Ball.PlayStrike(p,launch,spin);
            DidPass=true;
            return true;
        }

        private static Vector3 Closest(Vector3 q, Vector3 a, Vector3 b)
        {
            var d = b - a;
            return a + d * Mathf.Clamp01(Vector3.Dot(q - a, d) / Mathf.Max(1e-7f, d.sqrMagnitude));
        }

        private void Record(Vector3 p, SkinHit hit, string part)
        {
            var r = Report;
            r.contacted = true;
            r.bodyPart = part;
            if (string.IsNullOrEmpty(r.action)) r.action = part;
            r.contactTime = Clock;
            r.contactPoint = p;
            r.contactTailSeconds=(1-hit.at)*Dt;
            r.incoming = Ball.IncomingAt(hit.at);
            r.spinAtTouch = Ball.SpinAt(hit.at);
            r.contactSurface=hit.Region();
            r.contactProbe=hit.probe;
            r.surfaceNormal=(p-hit.centre).normalized;
            r.surfacePoint=hit.centre+r.surfaceNormal*hit.radius;
            r.surfaceVelocity=hit.velocity;
            r.playerAtTouch = Player.Feet;
            r.moveAtTouch = Player.Velocity;
            r.facingAtTouch = Player.Yaw;
            r.crouchAtTouch = Player.Crouch + passBend;
        }

        private void Deflect(Vector3 p,SkinHit hit,ArmPose now,float elapsed=0)
        {
            for (int i=0;i<5;i++)
            {
                elapsed+=hit.at*(1-elapsed);
                var start=BrushSurface(p,hit,elapsed);
                var nets=Ball.NetHits;
                Ball.ContinueStrike((1-elapsed)*Dt);
                // Look for another real brush during the unused part of the
                // step. Interpolate the moving limbs only over that interval.
                if (elapsed>=.99999f || nets!=Ball.NetHits || i==4 ||
                    !FirstSurface(start,now,out hit,out p,progress:elapsed)) break;
            }
        }

        private void LooseBall(ArmPose now)
        {
            for (int i=0;i<5 && Ball.Landed && Ball.LooseArc(out var from,out var progress);i++)
            {
                if (!FirstSurface(from,now,out var hit,out var p,progress:progress)) break;
                float elapsed=progress+(1-progress)*hit.at;
                BrushSurface(p,hit,elapsed,true);
                if (elapsed>=.99999f) break;
                Ball.ContinueStrike((1-elapsed)*Dt);
            }
        }

        private Vector3 BrushSurface(Vector3 p,SkinHit hit,float elapsed,bool afterLanding=false)
        {
            var n = (p - hit.centre).normalized;
            var incoming=Ball.IncomingAt(hit.at);
            var before=Ball.SpinAt(hit.at);
            var spin=before;
            var surface=hit.velocity;
            var start=hit.centre+(hit.radius+VolleyBall.Radius+.001f)*n;
            string other="";
            if (hit.paired)
            {
                // Solve the two normal constraints together. Negative
                // loads would pull the ball back to an opening hand.
                var m=(p-hit.otherCentre).normalized;
                float c=Vector3.Dot(n,m);
                float a=Vector3.Dot(surface-incoming,n);
                float b=Vector3.Dot(hit.otherVelocity-incoming,m);
                float x=Mathf.Max(0,a-c*b), y=Mathf.Max(0,b-c*a);
                if (b>0 && y>0 && c>-.94f)
                {
                    float blend=y/(x+y);
                    n=Vector3.Lerp(n,m,blend).normalized;
                    surface=Vector3.Lerp(surface,hit.otherVelocity,blend);
                    start=p+.001f*n;
                    other=new SkinHit { left=!hit.left, probe=hit.otherProbe }.Region();
                }
            }
            var outSpeed=VolleyBall.Rebound(incoming,surface,n,IsServe && !afterLanding ? .39f : .48f,
                hit.body ? .26f : .32f,ref spin);
            var r=Report;
            // A glancing rebound can touch another surface. Preserve the first
            // event and its measured data while still simulating later brushes.
            if (!afterLanding && !r.contacted)
            {
                string part = hit.body ? hit.probe==12 ? "头部" : hit.Region() :
                    IsServe || IsNet ? hit.probe>=HandSurface.Wrist ? "前臂" : hit.left ? "左手" : "右手" : "手臂";
                Record(p, hit, part);
                r.action=IsServe ? hit.body ? "抛球碰身" : "抛球擦手" : part;
                r.outgoing=outSpeed;
                r.result=IsServe ? "发球失误" : part+"碰球";
            }
            if (!Player.Grounded && !Diving)
                Body.FlightRecoil(incoming-outSpeed,p-n*VolleyBall.Radius,(1-elapsed)*Dt);
            if (!afterLanding) r.passiveTouches++;
            r.AddRebound(new ReboundEvent { surface=hit.Region(),otherSurface=other,
                time=Clock-(1-elapsed)*Dt,point=p,normal=n,surfaceVelocity=surface,
                incoming=incoming,outgoing=outSpeed,spinBefore=before,spinAfter=spin },afterLanding);
            if (afterLanding) start.y=Mathf.Max(start.y,VolleyBall.Radius);
            Ball.PlayStrike(start,outSpeed,spin);
            if (!afterLanding || (outSpeed-incoming).sqrMagnitude>.49f) DidDeflect=true;
            return start;
        }

        private void Receive(Vector3 at, ArmPose now)
        {
            var r = Report;
            float side = Vector3.Dot(at - Player.Feet, Player.Right);
            // A deliberate side platform can be well centred on the ball
            // while the hips are still outside it. Charge full lateral
            // error only for the part the paired forearms did not cover.
            float bias = side;
            if (passType=="双臂垫球")
            {
                var wrists = Vector3.Lerp(last.Hands,now.Hands,1-r.contactTailSeconds/Dt);
                float covered = Vector3.Dot(wrists-Player.Feet,Player.Right)*Mathf.Sign(side);
                float directed = Mathf.Clamp(covered,0,Mathf.Abs(side));
                bias -= Mathf.Sign(side)*directed*(Easy ? .87f : .68f);
            }
            float mismatch = Mathf.Clamp01(Mathf.Abs(bias) / 0.29f +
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
            if(passType=="双臂垫球")trim.x=platformTurn;
            float inertia = Easy ? 0.08f : 0.21f;
            // Opening the platform to lift a soft feed mainly adds height. A
            // fast ball carries through a firm platform unless the player yields.
            float pace = Mathf.Abs(Vector3.Dot(r.incoming, Player.Forward));
            float light = Mathf.InverseLerp(6.4f, 4f, pace);
            float heavy = Mathf.InverseLerp(10f, 15f, pace);
            float rebound = Easy ? 0 : heavy * Mathf.Clamp01(1 + 1.25f * trim.y);
            float depth = trim.y * Mathf.Lerp(.85f, .14f, Mathf.Max(light, heavy));
            float steer = trim.x * (trim.x < 0 ? 3.08f : 2.25f);
            Vector3 goal = new Vector3(1.04f + bias * 2.5f + dx + steer +
                Mathf.Clamp(Player.Forward.x * (Easy ? 0.3f : 1.6f), -1.6f, 1.6f),
                PassPlane, -1.04f + dz + depth + rebound * 2.65f);
            float duration = 1.51f + trim.y * (.12f + light*.065f) * (1 - heavy)
                + .14f * rebound;
            Vector3 send = VolleyBall.Aim(at, goal, duration, true);
            send += Player.Velocity * inertia;
            // An off-centre strike retains more of the incoming horizontal impulse.
            Vector3 relative = r.incoming - Player.Velocity;
            Vector3 residual = new Vector3(relative.x, 0, relative.z) * (Easy ? 0.02f : 0.061f);
            send += residual * instability;
            send.y += Mathf.Clamp((now.Hands.y - last.Hands.y) / Dt, -1, 2) * 0.13f;
            send = Vector3.ClampMagnitude(send, 11.25f);
            bool overhead = passType == "双手上手";
            var spin = new Vector3(-1.4f, side * 6f, -trim.x * 4f);
            if (overhead) cushionTicks = CushionTime;
            else LimitStroke(r,ref send,ref spin);
            Ball.PlayStrike(at, overhead ? r.incoming * .22f : send,spin);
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
            if (!r.landed) r.netHits = Ball.NetHits;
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
