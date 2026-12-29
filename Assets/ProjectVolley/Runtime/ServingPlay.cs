using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class PlayerMotor
    {
        // The predictor only reads the shared profile, all motor state is per copy.
        internal PlayerMotor PredictiveCopy() => (PlayerMotor)MemberwiseClone();
    }

    internal sealed partial class TrainingTrial
    {
        private const float TossLift = 21 * Dt;
        private const float ApproachJumpLead = .39f;
        private const float GatherPace = 2.14f;
        private const float DrawEnd = .091f;
        internal const float ServeLead = .16f;
        private float jumpLead, closingPace, serveReach, approachBrake;
        internal float ServeShortening { get; private set; }
        private bool releasing, standingFloat, leavingTossHand;
        private float standingArrival, tossDuration;
        private bool Float => Drill == Drill.FloatServe || Drill == Drill.JumpFloat;
        private float liftPower, liftSpeed;
        private float LiftSpan => Underhand ? .18f : .44f;
        // On the release tick Ball.Step already shows one airborne step.
        // Match the last held sample to the release point one tick earlier.
        private float LiftFraction => WaitingServe ? 0 :
            Mathf.Pow(Mathf.Clamp01(1+(Clock+Dt)/TossLift),liftPower);
        private Vector3 serveStart, serveFacing;
        private Vector2 approachAxis;
        private bool approachSprint;
        private float ServeDuration => Underhand ? .70f : ServeJump ? 1.10f : .99f;

        private string ServeHint()
        {
            if (WaitingServe) return ServeJump ? "原地或助跑时左键抛球  ·  抛球后保持当前步速" : "左键向前抛球  ·  滚轮换发球方式";
            if (Report.contacted || Ball.Landed) return "";
            if (Drill==Drill.JumpFloat && !WaitingServe && Report.jumps==0 &&
                Clock>Report.predictedTime-jumpLead+.1f)
                return standingArrival-Clock<.31f ? "左键发原地飘球" : "等球落到额前";
            if (ServeJump && Player.Grounded && Report.jumps == 0 && !Player.Pushing)
                return Remaining > ServeCommandLead+.14f ? "看抛球，准备点空格" : "点空格全力起跳";
            return Remaining < .29f ? "点左键击球" : "看抛球  ·  准备挥臂";
        }

        private void BeginServe(bool reset)
        {
            leavingTossHand=true;
            serveReach=0;
            approachBrake=ServeShortening=0;
            Body.ResetServiceSteps();
            if (reset) Player.Feet = new Vector3(0,0,ServeJump ? -12.55f : -10.10f);
            releasing = false;
            standingFloat = false;
            standingArrival = 0;
            tossDuration = ServeDuration;
            Body.ResetNetArms();
            WaitingServe = true;
            Clock = -TossLift;
            Report.trialStart = Player.Feet;
            Report.result = "等待抛球";
            Report.predictedTime = ServeDuration;
            jumpLead = ApproachJumpLead;
            Report.adjustmentStart = Report.predictedTime*(2f/3f);
            bodyYaw=Player.Yaw;
            HoldServiceBall();
        }

        private Vector3 TossPoint(float phase)
        {
            // Looking around can turn the eyes well before the shoulders.
            // Carry the ball with the palm through the lift. The serve target
            // still follows the selected heading when the toss is released.
            return Player.Feet+Quaternion.Euler(0,bodyYaw,0)*new Vector3(Underhand ? .24f : 0,
                (Underhand ? 1.32f : 1.48f)-(1-phase)*LiftSpan,.43f+.06f*phase);
        }

        private void HoldServiceBall() => Ball.Launch(TossPoint(LiftFraction),Vector3.zero,Vector3.zero,true);

        private void PreparePlant(PlayerMotor motor, ref MotionInput input)
        {
            if (input.Move.y > 0)
            {
                float room = 3.25f-Vector3.Dot(motor.Feet-serveStart,serveFacing);
                if (serveFacing.z > .01f)
                    room = Mathf.Min(room,(-9.30f-motor.Feet.z)/serveFacing.z);
                motor.BrakeForPlant(ref input,room);
            }
            if (input.JumpDown) input.JumpUp = true;
        }

        // Carry the measured approach into the toss. A simultaneous first
        // stride and toss can still begin a run. A stationary toss stays put.
        private void CaptureApproach(MotionInput input)
        {
            float forward = Vector3.Dot(Player.Velocity,serveFacing);
            // A runner already above the gathering pace must brake even on
            // the longest toss. This is independent of the flight estimate.
            approachBrake=Ease(forward-GatherPace,.08f,.68f);
            approachAxis = input.Move;
            approachSprint = input.Sprint;
            closingPace = 0;
            if (Player.Speed > .10f)
            {
                approachSprint = forward > profile.forwardSpeed;
                float limit = forward < 0 ? profile.backwardSpeed :
                    approachSprint ? profile.sprintSpeed : profile.forwardSpeed;
                approachAxis = new Vector2(Vector3.Dot(Player.Velocity,Player.Right)/profile.lateralSpeed,
                    forward/limit);
            }

            // A deep start gives the server room to finish the last stride.
            // The short, already-running toss still has to clear the hitting
            // shoulder before it drops. Do not steer the ball after launch.
            float run = Mathf.InverseLerp(.25f,2.25f,forward);
            float depth = Mathf.InverseLerp(3.55f,4.65f,-9f-serveStart.z);
            Report.predictedTime = Mathf.Lerp(ServeDuration,Mathf.Lerp(88*Dt,108*Dt,depth),run);
            Report.adjustmentStart = Report.predictedTime*(2f/3f);
            jumpLead = Mathf.Lerp(ApproachJumpLead,Mathf.Lerp(58*Dt,55*Dt,depth),run);
        }

        private void HoldApproach(ref MotionInput input, float remaining)
        {
            input.Move = approachAxis;
            if (closingPace>approachAxis.y && approachAxis.y>0)
            {
                float close = Mathf.InverseLerp(jumpLead+.25f,jumpLead+.025f,remaining);
                input.Move.y = Mathf.Lerp(approachAxis.y,closingPace,close);
            }
            input.Sprint = approachSprint;
        }

        // Use the same plant, take-off and airborne inertia as the live motor.
        private Vector3 ProjectJumpStrike(PlayerMotor motor = null)
        {
            motor ??= Player.PredictiveCopy();
            var approach = new MotionInput();
            int steps = Mathf.RoundToInt(Report.predictedTime/Dt);
            for (int i=0; i<steps; i++)
            {
                float time = i*Dt;
                float remaining = Report.predictedTime-time;
                var move = approach;
                HoldApproach(ref move,remaining);
                move.JumpDown = motor.Grounded && !motor.Pushing && remaining <= ServeCommandLead;
                move.JumpUp = false;
                if (motor.Grounded) PreparePlant(motor,ref move);
                motor.Tick(Dt,move,time,false,true,Vector3.zero,remaining,plantSteps:ExtensionTicks,servingJump:true);
            }
            return motor.Feet + serveFacing*.39f + Vector3.up*2.10f;
        }

        private void ServeInput(ref MotionInput input)
        {
            bool press = input.Pass;
            input.Pass = false;
            if (WaitingServe)
            {
                if (!press) return;
                WaitingServe = false;
                releasing = true;
                serveStart = Report.trialStart = Player.Feet;
                serveFacing = Player.Forward;
                if (ServeJump) CaptureApproach(input);
                liftSpeed=PreviewLaunch();
                liftPower=Mathf.Log(Mathf.Max(.01f,1-liftSpeed*Dt/LiftSpan))/Mathf.Log(1-Dt/TossLift);
                Report.initialYaw = Player.Yaw;
                Report.result = "抬手抛球";
                Clock = -TossLift;
            }
            if (ServeJump && Player.Grounded && Report.jumps == 0)
            {
                if (Clock <= Report.predictedTime) HoldApproach(ref input,Remaining);
                PreparePlant(Player,ref input);
            }
            if (releasing)
            {
                if (Clock < -Dt*.5f) return;
                releasing = false;
                Clock = 0;
                Report.feedOrigin = TossPoint(1);
                var strike = ServeJump ? PlanJumpToss() : Underhand
                    ? serveStart + Player.Right*.24f + serveFacing*.63f + Vector3.up*1.02f
                    : serveStart + serveFacing*.43f + Vector3.up*2.10f;
                Report.feedVelocity = VolleyBall.Aim(Report.feedOrigin,strike,Report.predictedTime,true);
                tossDuration=Report.predictedTime;
                Ball.Launch(Report.feedOrigin,Report.feedVelocity,Vector3.zero,true);
                Report.result = "抛球";
                Report.feedDrag = true;
                return;
            }
            // Commit once per toss. A second click during the swing must not
            // send the hand back to the wind-up or retime an already moving arm.
            if (Tracking && press && Report.presses == 0)
            {
                Report.presses++;
                Report.clickTime = Clock;
                // A player who stayed on the floor can play the descending
                // toss. This changes the chosen swing, never the ball.
                standingFloat = Drill==Drill.JumpFloat && Player.Grounded && Report.jumps==0 && !Player.Pushing && !input.JumpDown;
                if (standingFloat) Report.predictedTime=standingArrival;
                Report.Schedule(ServeWindupStart());
                if (ServeJump && !standingFloat && !Player.Grounded)
                {
                    // Commit the angle of the hitting arm before it swings.
                    // An early take-off leaves the toss farther in front. The
                    // chest inclines and the arm opens forward to meet it
                    // before braking. A ball beyond reach can still escape.
                    float eta=Mathf.Max(0,Report.scheduledActionTime+ServeLead-Clock);
                    VolleyBall.Weights(eta,true,out float travel,out _);
                    var offset=Ball.Position-Player.Feet+Ball.Velocity*travel-Player.Velocity*eta;
                    // Keep a small amount of reach in reserve past the
                    // centre of the ball. An early jump otherwise contacts
                    // it on the downswing, just after the hand brakes.
                    serveReach=Mathf.Clamp(Vector3.Dot(offset,serveFacing)-.376f,0,.124f);
                }
            }
            if (Report.presses > 0) serveAge = Clock-Report.scheduledActionTime;
        }

        // Project the unspun toss and this jump independently, once at the
        // second click. With an early takeoff the server may be descending
        // before the planned strike. Meet the ball a little lower in world
        // space, without holding a pose or altering the ball or player.
        private float ServeWindupStart()
        {
            float when=Report.predictedTime;
            // A slightly early pendulum swing otherwise catches the falling
            // toss with the wrist. Allow the draw to finish before accelerating.
            if (Underhand && !Easy) return Mathf.Clamp(when-ServeLead,Clock-.018f,Clock+.080f);
            if (!Float && !ServeJump) return ActionTiming.Start(Clock,when,ServeLead,Easy);
            if (ServeJump && !standingFloat && !Player.Grounded)
            {
                float eta=when-Clock;
                if (eta>0 && eta<.4f)
                {
                    var future=Ball.Position+VolleyBall.FeedTravel(Ball.Velocity,eta,true);
                    float rise=Player.Feet.y+Player.Velocity.y*eta-4.905f*eta*eta;
                    VolleyBall.Weights(eta,true,out float travel,out _);
                    float tossSpeed=Ball.Velocity.y-(9.81f+Ball.Velocity.y*(float)VolleyBall.Drag)*travel;
                    float descent=Player.Velocity.y-9.81f*eta-tossSpeed;
                    float error=future.y-rise-2.10f;
                    float weight=Ease(descent,.6f,1.4f)*Ease(Mathf.Abs(error),.005f,.016f);
                    when+=weight*Mathf.Clamp(error/Mathf.Max(1,descent),-.012f,.030f);
                }
            }
            // Only the drawing phase can be shortened. At the maximum
            // advance the forearm is still loading behind the shoulder.
            return Mathf.Clamp(when-ServeLead,Clock-(Easy ? .050f : .038f),Clock+(Easy ? .145f : .075f));
        }

        private float ServiceBend
        {
            get
            {
                // The flight time is solved when the ball leaves the palm.
                // Never start loading the knees for the preliminary ETA.
                if (!ServeJump || WaitingServe) return Player.Crouch;
                if (releasing) return Player.Crouch+ApproachYield(Clock);
                // The lower standing-strike ETA must not restart the plant.
                float eta = tossDuration-Clock-jumpLead;
                if (!Player.Grounded)
                {
                    // Keep the bend we actually took off with, including an
                    // early jump. Unfold over the first part of the ascent.
                    float elapsed = Clock-Report.jumpTime;
                    return ServiceLoad(eta+elapsed+Dt)*Ease(elapsed,.116f,-Dt);
                }
                if (Report.jumpLanded)
                {
                    float age = Clock - Report.jumpLandingTime;
                    return .49f * Ease(age,0,.10f) * Ease(age,.33f,.10f);
                }
                // Prepare during the last approach stride. A missed jump
                // releases the bend too, without forcing a take-off.
                return ServiceLoad(eta);
            }
        }

        private float ApproachYield(float sinceRelease) =>
            .174f*approachBrake*PlayerMotor.LoadShare(sinceRelease+TossLift,.276f);

        private float ServiceLoad(float eta)
        {
            // A running toss can require braking immediately on release.
            // Yield on that stride, whether the player jumps now or waits
            // for the next foot. Preserve the long run-up from a standstill.
            float since=tossDuration-jumpLead-eta;
            float brake=ApproachYield(since);
            float compact=Ease(tossDuration,1.468f,1.22f);
            float load=Ease(eta,.37f+.108f*compact,.205f+.033f*compact);
            return Mathf.Lerp(brake,.29f,load)*Ease(eta,.025f,.205f);
        }

        // Ease a moving time signal to rest, matching both endpoint slopes.
        // A hard clamp here stops the drawing wrist in a single sample.
        private static float ServeCoast(float time)
        {
            const float span=.052f;
            if (time>=span) return time;
            if (time<=-span) return 0;
            return (time+span)*(time+span)/(4*span);
        }

        private void ServePose()
        {
            float windup = WaitingServe ? 0 : Mathf.SmoothStep(0,1,(Clock+TossLift)/.43f);
            float age = Report.presses == 0 ? 0 : Mathf.Max(0,serveAge);
            // A short draw still starts at the loaded shoulder. Spread
            // the timing allowance over the draw and merge with the normal
            // stroke at unit speed before the contact window opens.
            float advance=ServeJump && !standingFloat && Report.presses>0 ?
                Mathf.Max(0,Report.clickTime-Report.scheduledActionTime) : 0;
            if (advance>0 && age<DrawEnd)
            {
                float left=(DrawEnd-age)/(DrawEnd-advance);
                age-=advance*left*left;
            }
            float impact = Report.passed ? Clock-Report.contactTime : -1;
            float rest=Report.presses == 0 ? -Remaining : age-ServeLead;
            float recover = Underhand ? Ease(rest,.525f,.205f) : Ease(rest,.54f,.26f);
            float flight = 0;
            if (ServeJump && !WaitingServe)
            {
                float duration = Mathf.Max(Dt,2*Report.takeoffVelocity.y/9.81f);
                if (!Player.Grounded) flight = Mathf.Clamp01((Clock-Report.jumpTime+Dt)/duration);
                Body.ServiceSteps(flight,Player.Grounded,Report.jumpLanded ? Clock-Report.jumpLandingTime : -1,
                    Float,Report.passed);
            }
            if (recover <= 0) return;
            // Missing the jumping window leaves time to play a standing
            // float. Keep watching the descending toss until that window.
            float meet=tossDuration;
            if (Drill==Drill.JumpFloat && !WaitingServe && Report.jumps==0 && standingArrival>0)
                meet=Mathf.Lerp(meet,standingArrival,Ease(tossDuration-Clock,jumpLead-.04f,jumpLead-.22f));
            // Even if the jump is far too early, the countermovement is
            // already over. Swing the arms with the actual push, never
            // pull them down behind the back while the feet are in flight.
            float prepare=meet-Clock;
            if (ServeJump && (Player.Pushing || Report.jumps>0))
            {
                float remaining=Player.Pushing ? Player.PlantDuration*(1-Player.PushPhase) :
                    Report.jumpTime-Clock-Dt;
                float phase=jumpLead+remaining;
                // A hurried jump does not have the long approach's full
                // backswing. Finish lifting the arms during the ascent.
                float hurry=Ease(prepare-phase,.05f,.175f);
                phase+=.034f*hurry*Ease(-remaining,.161f,.012f);
                if (Player.Pushing)
                {
                    // Blend a small difference in approach phase across
                    // the push. A one-tick input change cannot advance the
                    // hands by several frames at the start of extension.
                    float follow=Ease(Player.PushPhase,0,1);
                    phase=Mathf.Lerp(prepare,phase,Mathf.Lerp(follow,1,hurry));
                }
                // A very early server has to wait in the loaded position.
                // Brake on arrival and rejoin the throw on the way out.
                if (phase<prepare)
                    prepare+=ServeCoast(phase-.246f)-ServeCoast(prepare-.246f);
            }
            Body.ServeMotion(LiftFraction,windup,age,impact,Underhand,Float,WaitingServe || releasing,
                Player.Grounded ? Mathf.InverseLerp(1.6f,0,Player.Speed) : 0,
                ServeJump ? Mathf.InverseLerp(0,.42f,Player.Feet.y) : 0, powerStroke, recover,flight,
                Mathf.Clamp01(Clock/Mathf.Max(.3f,meet)),prepare,Clock+Dt,liftSpeed,
                !Underhand && !ServeJump,serveReach,advance);
            Body.StabiliseNetArms(Clock);
        }

        private void ServeContact(Vector3 start, ArmPose now)
        {
            // The release starts in contact with the supporting palm. Ignore
            // only that hand until the ball clears it once, never on descent.
            if (leavingTossHand)
            {
                leavingTossHand=false;
                for (int i=0;Ball.Velocity.y>0 && i<HandSurface.radii.Length;i++)
                {
                    float limit=VolleyBall.Radius+HandSurface.radii[i]+.003f;
                    if ((start-last.left.centres[i]).sqrMagnitude>limit*limit) continue;
                    leavingTossHand=true;
                    break;
                }
            }
            if (!FirstSurface(start,now,out var contact,out var p,leavingTossHand)) return;
            // The firm wrist after a float is recovery, never a second chance
            // to catch a late ball against an already stationary palm.
            if (contact.body || contact.left || contact.probe>=HandSurface.Wrist ||
                Report.presses == 0 || serveAge < DrawEnd || serveAge > (Float ? .168f : .192f) ||
                ServeJump && Player.Grounded != standingFloat)
            {
                Deflect(p,contact,now);
                return;
            }
            var r = Report;
            float at=contact.at;
            bool power = Drill == Drill.JumpPower;
            float duration = Underhand ? 1.83f : power ? 1.025f : ServeJump && !standingFloat ? 1.23f : 1.42f;
            // A standing jump several metres behind the line needs a longer
            // arc to carry over the tape than a running hit at the endline.
            float extra = ServeJump ? Mathf.Max(0,-p.z-9.45f) : 0;
            duration += extra*(power ? .078f : .088f);
            // The release follows the server's heading in world space. The
            // camera may be looking up or sideways at this point.
            Vector3 aim = Quaternion.Euler(0,r.mouseAdjustment.x*17f,0) * serveFacing;
            Vector3 destination = new Vector3(p.x,VolleyBall.Radius,p.z) + aim*(Underhand ? 14.55f : 16.5f+extra);
            Vector3 velocity = VolleyBall.Aim(p,destination,duration,true) + Player.Velocity*.055f;
            Vector3 spin = Vector3.Cross(Vector3.up,aim) * (Underhand ? -4 : power ? 70 : 18);
            if (power) velocity.y += 2.52f;
            r.action = standingFloat ? "原地飘球" : Item.Title;
            Record(p,contact,"右手");
            if (Float) spin=Vector3.Cross(Vector3.up,velocity).normalized*.35f;
            LimitStroke(r,ref velocity,ref spin);
            if (Float) r.launchSpin=Vector3.Cross(Vector3.up,velocity).normalized*spin.magnitude;
            if (power || Drill == Drill.OverServe) powerStroke = Body.CapturePower(false, true);
            if (Float) Ball.FloatServe(p,velocity,r.randomSeed+Mathf.RoundToInt(Clock/Dt),
                Drill==Drill.JumpFloat && !standingFloat ? 1.5f : 1,spin.magnitude);
            else Ball.Strike(p,velocity,spin);
            Ball.ContinueStrike((1-at)*Dt);
            r.outgoing = velocity;
            followThroughUntil = Clock + duration / 3f;
            r.passed = DidPass = true;
            r.result = "已发出";
        }

        internal static MotionInput ServeExample(TrainingTrial t, bool run = true)
        {
            bool jump = t.ServeJump;
            bool tap = jump && t.Remaining <= t.ServeCommandLead && t.Report.jumps == 0 && !t.Player.Pushing;
            return new MotionInput {
                Move = jump && run && t.Report.jumps == 0 ? Vector2.up : Vector2.zero,
                Sprint = jump && run, JumpDown = tap,
                Pass = t.WaitingServe || (t.Report.presses==0 && t.Remaining <= ServeLead)
            };
        }

        internal void ReturnExample(ref MotionInput input)
        {
            if (!Report.contacted) return;
            float age=Clock-Report.contactTime;
            input.Move=age>=.23f && age<2.1f ? Vector2.up : Vector2.zero;
            input.Sprint=age>=.96f && age<1.59f;
        }

        // Offline comparison only. Keep the recorded approach and first
        // toss click, replacing take-off and strike timing for a taller toss.
        internal void RetimeServeExample(ref MotionInput input,bool stand)
        {
            input.JumpDown = !stand && Tracking && Report.jumps==0 && !Player.Pushing && Remaining<=ServeCommandLead;
            input.JumpUp = false;
            input.Pass = Tracking && Report.presses==0 &&
                (stand ? standingArrival-Clock : Remaining)<=ServeLead;
        }

        private static void VerifyServeTiming(TrainingTrial t, Drill drill, bool easy, float expected)
        {
            // Include a second click mid-swing. Neither an early press nor a
            // late one inside the correction window should change the strike.
            float late=(drill==Drill.FloatServe || drill==Drill.JumpFloat || drill==Drill.JumpPower)
                ? (easy ? .132f : .142f) : (easy ? .14f : .16f);
            foreach (float lead in new[] { easy ? .28f : .20f, late, 0f })
            {
                t.Begin(drill,easy,0);
                for (int i=0; i<300 && !t.Ball.Landed && !t.Report.contacted; ++i)
                {
                    var input = ServeExample(t);
                    input.Pass = t.WaitingServe || lead > 0 && t.Tracking &&
                        (t.Report.presses == 0 ? t.Remaining <= lead : t.Remaining < .075f);
                    t.Tick(input);
                }
                var r = t.Report;
                if (lead == 0 ? r.passed || r.presses!=0 || (r.contacted && r.passiveTouches==0)
                    : !r.contacted || !r.passed || r.presses != 1 ||
                    Mathf.Abs(r.contactTime-expected) > Dt*.5f)
                    throw new InvalidOperationException($"Serve timing {drill}/{r.mode}: lead={lead}, " +
                        $"click={r.clickTime:F3} contact={r.contactTime:F3} expected={expected:F3}");
            }
            if (!t.ServeJump) return;
            // A late jump and late click may let the ball hit the server.
            // Check the first two draw steps before any such contact.
            t.Begin(drill,easy,0);
            var wrist=t.Body.Root.Find("Right hand");
            var previous=Vector3.zero;
            for (int i=0;i<300 && !t.Report.contacted && !t.Ball.Landed;i++)
            {
                var input=ServeExample(t);
                input.Pass=t.WaitingServe || t.Report.presses==0 && t.Remaining+8*Dt<=ServeLead;
                if (!t.WaitingServe) input.JumpDown=t.AuditServeJump(5);
                var before=wrist.position;
                t.Tick(input);
                var velocity=(wrist.position-before)/Dt;
                if (t.Report.presses>0 && t.Clock-t.Report.clickTime<=Dt*1.5f &&
                    Vector3.Distance(velocity,previous)>4)
                    throw new InvalidOperationException($"Late serve draw {drill}/{easy}: {previous:F2} to {velocity:F2}");
                previous=velocity;
            }
            if (t.Report.presses!=1 || t.Report.passed)
                throw new InvalidOperationException($"Late serve timing {drill}/{easy}: {t.Report.action}");
        }

        // Short moving approach with a slightly early jump. The toss is
        // released once, speed is carried through take-off, and a descending
        // server still needs enough physical reach for the hand to hit.
        private static void VerifyServeCarry(TrainingTrial t,Drill drill,bool easy)
        {
            t.Begin(drill,easy,0);
            float entry=0;
            for (int i=-27;i<500 && !t.Ball.Landed;i++)
            {
                bool launch=t.Tracking && t.Report.jumps==0 && !t.Player.Pushing &&
                    t.Remaining<=t.ServeCommandLead+.085f;
                if (launch) entry=t.Player.Speed;
                t.Tick(new MotionInput {
                    Move=Vector2.up,JumpDown=launch,Pass=i==0 ||
                        t.Report.jumps>0 && t.Report.presses==0 && t.Remaining<=ServeLead+.048f
                });
                if (!t.Player.Grounded && !t.Report.contacted)
                {
                    float takeoff=Vector3.ProjectOnPlane(t.Report.takeoffVelocity,Vector3.up).magnitude;
                    if (entry<=0 || takeoff<.65f*entry || takeoff>entry || Mathf.Abs(t.Player.Speed-takeoff)>.002f)
                        throw new InvalidOperationException($"Airborne serve {drill}: entry={entry:F3}, " +
                            $"takeoff={takeoff:F3}, speed={t.Player.Speed:F3}");
                }
            }
            var r=t.Report;
            if (!r.passed || r.contactProbe>=HandSurface.Wrist || !r.landed || r.landingCenter.z<=0 || r.takeoffFeet.z>=-9)
                throw new InvalidOperationException($"Early serve {drill}/{easy}: {r.contactSurface} " +
                    $"launch={r.outgoing:F2}, scale={r.relativeSpeedScale:F2}, landing={r.landingCenter:F2}");
        }

        private static void VerifyReturnStride(TrainingTrial t,Drill drill)
        {
            t.Begin(drill,false,0);
            var shoe=t.Body.Root.Find("Court shoe");
            var shin=t.Body.Root.Find("Calf and knee pad");
            FootworkSample frame=default;
            float arms=0, legs=0, paired=0;
            int samples=0;
            for (int i=0;i<660;i++)
            {
                var input=ServeExample(t);
                t.ReturnExample(ref input);
                t.Tick(input);
                t.Body.ReadFootwork(ref frame);
                if (!t.Report.contacted) continue;
                float age=t.Clock-t.Report.contactTime;
                if (!t.ServeJump && age<.8f &&
                    Vector3.Distance(shin.TransformPoint(Vector3.up),shoe.TransformPoint(Vector3.up*.097f))>.0001f)
                    throw new InvalidOperationException($"Return ankle detached {drill} at +{age:F3}");
                if (age<.88f || age>2.09f || t.Player.Speed<1.8f) continue;
                // Forward return: the advancing shoe and opposite hand
                // should lead together over several steps, including sprint.
                float a=frame.leftHand.z-frame.rightHand.z;
                float b=frame.leftShoe.z-frame.rightShoe.z;
                arms+=a*a;
                legs+=b*b;
                paired+=a*b;
                samples++;
            }
            float phase=paired/Mathf.Sqrt(Mathf.Max(arms*legs,.0001f));
            float restingHands=(frame.leftHand.y+frame.rightHand.y)*.5f-frame.pelvisMm.y*.001f;
            if (!t.Report.passed || samples<100 || phase>-.55f || restingHands>-.04f)
                throw new InvalidOperationException($"Return stride {drill}: n={samples}, phase={phase:F3}, hands={restingHands:F3}");
        }

        private static void VerifyServes(TrainingTrial t)
        {
            foreach (var drill in new[] { Drill.UnderServe,Drill.FloatServe,Drill.JumpPower })
            {
                t.Begin(drill,false,0);
                for (int i=0;i<65;i++)
                {
                    t.Tick(new MotionInput { Mouse=i<36 ? new Vector2(i<18 ? 18 : -34,0) : Vector2.zero,
                        Pass=i==36 });
                    if (!t.WaitingServe && !t.releasing) break;
                    var relative=t.Ball.Position-t.last.l1;
                    if (Vector3.ProjectOnPlane(relative,Vector3.up).magnitude>.005f ||
                        Mathf.Abs(relative.y-.125f)>.005f)
                        throw new InvalidOperationException($"Carried toss during look {drill} tick={i} delta={relative:F3}");
                }
            }
            // Compare measured launch speeds after contact energy limits.
            var serveSpeed = new float[2];
            foreach (var drill in new[] { Drill.UnderServe,Drill.OverServe,Drill.FloatServe,Drill.JumpFloat,Drill.JumpPower })
            foreach (bool easy in new[] { true,false })
            {
                t.Begin(drill,easy,0);
                float apex = 0;
                var jersey=t.Body.Root.Find("Raglan jersey");
                var upper=t.Body.Root.Find("Right upper arm");
                var hand=t.Body.Root.Find("Right hand");
                Vector3 previousPalm=default, previousVelocity=default;
                for (int i=0; i<720 && !t.Ball.Landed; ++i)
                {
                    var before = t.last.r1-t.Player.Feet;
                    t.Tick(ServeExample(t));
                    // The palm should support the ball through the lift.
                    // Check each pad even while the collision sweep ignores
                    // this supporting hand until separation.
                    if (i<=25)
                    {
                        float gap=FingerPressure.Gap(t.last.left,t.Ball.Position,out _);
                        if (gap<-.008f || t.releasing && gap>.005f || i==25 && gap<.012f)
                            throw new InvalidOperationException($"Toss hand {drill} tick={i} gap={gap*1000:F2} mm");
                    }
                    if (t.Report.contacted && t.Clock == t.Report.contactTime &&
                        Vector3.Distance(before,t.last.r1-t.Player.Feet)<.012f)
                        throw new InvalidOperationException("Serve palm stalled at contact: "+drill);
                    if (t.DidPass && t.Clock == t.Report.contactTime)
                    {
                        var shoulder = t.Body.Root.Find(t.Underhand ? "Right upper arm" : "Left upper arm");
                        Vector3 elbow = t.Underhand ? t.last.r0 : t.last.l0;
                        Vector3 wrist = t.Body.Root.Find(t.Underhand ? "Right hand" : "Left hand").position;
                        float angle = Vector3.Angle(shoulder.position-elbow,wrist-elbow);
                        if (t.Underhand ? angle < 145 : angle < 70 || angle > 119)
                            throw new InvalidOperationException($"Serve elbow {drill}: angle={angle:F1}");
                    }
                    if (t.Report.passed) t.CheckPowerFinish(drill == Drill.JumpPower || drill == Drill.OverServe);
                    if (t.Float && t.Report.passed)
                    {
                        // Follow the visible palm relative to the torso. The
                        // short brake is deliberate. A second whip on the way
                        // down or an abrupt halt at touchdown is a regression.
                        var palm=hand.position+hand.forward*.065f-jersey.position;
                        var velocity=(palm-previousPalm)/Dt;
                        float age=t.Clock-t.Report.contactTime;
                        if (age>.09f && age<.54f)
                        {
                            float angle=Vector3.Angle(upper.position-t.last.r0,hand.position-t.last.r0);
                            float change=(velocity-previousVelocity).magnitude;
                            if (angle<88 || velocity.magnitude>6.35f || change>1.24f)
                                throw new InvalidOperationException($"Float recovery {drill} at {age:F3} " +
                                    $"elbow={angle:F1} speed={velocity.magnitude:F2} dv={change:F2}");
                        }
                        previousPalm=palm;
                        previousVelocity=velocity;
                    }
                    if (!t.Report.contacted) apex = Mathf.Max(apex,t.Ball.Position.y);
                    else if (t.Clock-t.Report.contactTime < .3f && !t.LockView)
                        throw new InvalidOperationException("Lost serve follow-through: "+drill);
                    if (t.Underhand && i==0 && (t.last.l1.x < .17f || t.last.r1.z >= t.Player.Feet.z))
                        throw new InvalidOperationException("Underhand toss should start off the right hip");
                    if (drill==Drill.FloatServe && t.Remaining > .24f && t.Remaining < .26f &&
                        (t.last.r0.y < 1.54f || t.last.r1.z >= t.Player.Feet.z-.15f))
                        throw new InvalidOperationException($"Missing high draw: elbow={t.last.r0:F2} palm={t.last.r1:F2}");
                }
                var r = t.Report;
                string info = $"{drill}/{r.mode}: toss={apex:F2} takeoff={r.takeoffFeet:F2} hand={r.contactPoint:F2} " +
                    $"gap={r.closestArmGap:F3} landing={r.landingCenter:F2} net={t.Ball.NetHits}";
                if (!r.contacted || !r.landed || r.landingCenter.z<=0 || r.landingCenter.z>9 ||
                    t.Ball.NetHits!=0 || Mathf.Abs(r.feedVelocity.x)>.001f ||
                    apex < (t.Underhand ? 1.70f : 2.75f) ||
                    t.ServeJump && (r.trialStart.z > -12 || r.takeoffFeet.z >= -9 || r.jumpHeight < .70f))
                    throw new InvalidOperationException("Serve check failed: "+info);
                int mode = easy ? 0 : 1;
                float speed = r.outgoing.magnitude;
                if (t.ServeJump && speed < serveSpeed[mode]+.5f)
                    throw new InvalidOperationException($"Jump serve too slow: {info} speed={speed:F2} previous={serveSpeed[mode]:F2}");
                serveSpeed[mode] = speed;
                if (easy) Debug.Log("Serve check "+info);
                VerifyServeTiming(t,drill,easy,r.contactTime);
            }
            foreach (var d in new[] { Drill.JumpFloat,Drill.JumpPower })
                foreach (bool easy in new[] { false,true }) VerifyServeCarry(t,d,easy);

            foreach (var d in new[] { Drill.UnderServe,Drill.JumpFloat,Drill.JumpPower })
                VerifyReturnStride(t,d);

            // Keep the #63 run-up. The old 27/66 ticks were calibrated to
            // the lower toss. The jump and swing now follow the descent.
            foreach (bool sprint in new[] { false,true })
            foreach (var drill in new[] { Drill.JumpFloat,Drill.JumpPower })
            {
                t.Begin(drill,false,0);
                float launch=0;
                for (int i=-34; i<500 && !t.Ball.Landed; ++i)
                {
                    bool airborne = t.Report.jumps>0;
                    t.Tick(new MotionInput {
                        Move = Vector2.up, Sprint = sprint, JumpDown = !airborne && !t.Player.Pushing && t.Remaining<=t.ServeCommandLead,
                        Pass = i==0 || airborne && t.Report.presses==0 && t.Remaining<=ServeLead+.02f
                    });
                    if (i==21) launch=t.Ball.Velocity.y;
                }
                var r = t.Report;
                if (launch<6.1f || !r.contacted || r.takeoffFeet.z >= -9 || r.contactPoint.y < 2.6f ||
                    !r.landed || r.landingCenter.z <= 0 || t.Ball.NetHits != 0)
                    throw new InvalidOperationException($"Moving toss {drill}/{sprint}: gap={r.closestArmGap:F3} " +
                        $"takeoff={r.takeoffFeet:F2} contact={r.contactPoint:F2} landing={r.landingCenter:F2} "+
                        $"surface={r.contactSurface} at={r.contactTime:F4} out={r.outgoing:F2} passed={r.passed}");
                Debug.Log($"Moving toss {drill}/{sprint}: launch={r.feedVelocity:F2} hand={r.contactPoint:F2} " +
                    $"plant={r.takeoffFeet:F2} landing={r.landingCenter:F2}");
            }
            // The jump strike and the lower standing float are separate
            // contact windows. A ground-level power serve is still a miss.
            foreach (var drill in new[] { Drill.JumpFloat,Drill.JumpPower })
            foreach (bool easy in new[] { false,true })
            foreach (bool jump in new[] { true,false })
            {
                t.Begin(drill,easy,0);
                for(int i=0; i<540 && !t.Ball.Landed; ++i)
                {
                    var input = ServeExample(t,false);
                    if (!jump)
                    {
                        input.JumpDown = false;
                        input.Pass=t.WaitingServe || t.Tracking && t.Report.presses==0 &&
                            t.standingArrival-t.Clock<=ServeLead;
                    }
                    t.Tick(input);
                }
                var r = t.Report;
                bool expected=jump || drill==Drill.JumpFloat;
                bool passive = r.contacted && !r.passed && r.passiveTouches>0 &&
                    r.result=="发球失误" && r.landed && r.outgoing.sqrMagnitude>.01f;
                if (r.passed!=expected || !expected && r.contacted && !passive ||
                    expected && (!r.contacted || !r.landed || t.Ball.NetHits>0 ||
                    !jump && (r.jumps!=0 || r.action!="原地飘球" || Mathf.Abs(r.contactPoint.y-2.1f)>.14f) ||
                    r.landingCenter.z<=0 || r.landingCenter.z>9 ||
                    Mathf.Abs(r.contactPoint.z-r.trialStart.z-.39f)>.05f))
                    throw new InvalidOperationException($"Standing {drill}/{jump}: point={r.contactPoint:F3} " +
                        $"gap={r.closestArmGap:F3} landing={r.landingCenter} net={t.Ball.NetHits} " +
                        $"surface={r.contactSurface} hand={r.surfaceVelocity:F2} in={r.incoming:F2} " +
                        $"planned={r.requestedLaunch:F2} out={r.outgoing:F2} scale={r.relativeSpeedScale:F3}");
            }

            // #83: 36 steps into a deep approach. Adding Shift after the
            // toss must not overrun the ball with the longer flight either.
            foreach (bool sprint in new[] { false,true })
            {
                t.Begin(Drill.JumpFloat,false,0);
                t.Player.Feet.z = -14.07f;
                float minimum = 1, apex = 0;
                for (int i=-36; i<500 && !t.Ball.Landed; ++i)
                {
                    t.Tick(new MotionInput {
                        Move = Vector2.up, Sprint = sprint && i>0,
                        JumpDown = t.Report.jumps==0 && !t.Player.Pushing && t.Remaining<=t.ServeCommandLead,
                        Pass = i==0 || t.Report.jumps>0 && t.Report.presses==0 && t.Remaining<=ServeLead
                    });
                    if (i>=21 && !t.Report.contacted)
                    {
                        minimum = Mathf.Min(minimum,t.Ball.Position.z-t.Player.Feet.z);
                        apex = Mathf.Max(apex,t.Ball.Position.y);
                    }
                }
                if (minimum<.15f || apex < 3.8f || !t.Report.passed)
                    throw new InvalidOperationException($"Deep approach {sprint}: min={minimum:F3} apex={apex:F3} " +
                        $"gap={t.Report.closestArmGap:F3} jump={t.Report.jumpTime:F3} click={t.Report.clickTime:F3}");
            }
        }
    }
}
