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
        internal const float ServeLead = .16f;
        private float jumpLead;
        private bool releasing;
        private bool Float => Drill == Drill.FloatServe || Drill == Drill.JumpFloat;
        private float LiftFraction => WaitingServe ? 0 : Mathf.SmoothStep(0,1,1+Clock/TossLift);
        private Vector3 serveStart, serveFacing;
        private Vector2 approachAxis;
        private bool approachSprint;
        private float ServeDuration => Underhand ? .70f : ServeJump ? 1.10f : .99f;

        private string ServeHint()
        {
            if (WaitingServe) return ServeJump ? "原地或助跑时左键抛球  ·  抛球后保持当前步速" : "左键向前抛球  ·  滚轮换发球方式";
            if (Report.contacted || Ball.Landed) return "";
            if (ServeJump && Player.Grounded && Report.jumps == 0)
                return Remaining > jumpLead+.14f ? "看抛球，准备点空格" : "点空格全力起跳";
            return Remaining < .29f ? "点左键击球" : "看抛球  ·  准备挥臂";
        }

        private void BeginServe(bool reset)
        {
            Body.ResetServiceSteps();
            if (reset) Player.Feet = new Vector3(0,0,ServeJump ? -12.55f : -10.10f);
            releasing = false;
            Body.ResetNetArms();
            WaitingServe = true;
            Clock = -TossLift;
            Report.trialStart = Player.Feet;
            Report.result = "等待抛球";
            Report.predictedTime = ServeDuration;
            jumpLead = ApproachJumpLead;
            Report.adjustmentStart = Report.predictedTime*(2f/3f);
            HoldServiceBall();
        }

        private Vector3 TossPoint(float phase) => Player.Feet + Player.Forward*(.43f+.06f*phase)
            + Player.Right*(Underhand ? .24f : 0)
            + Vector3.up*(1.14f+phase*(Underhand ? .18f : .34f));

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
            approachAxis = input.Move;
            approachSprint = input.Sprint;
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

        private void HoldApproach(ref MotionInput input)
        {
            input.Move = approachAxis;
            input.Sprint = approachSprint;
        }

        // Use the same plant, take-off and airborne inertia as the live motor.
        private Vector3 ProjectJumpStrike()
        {
            var motor = Player.PredictiveCopy();
            var approach = new MotionInput();
            HoldApproach(ref approach);
            int steps = Mathf.RoundToInt(Report.predictedTime/Dt);
            for (int i=0; i<steps; i++)
            {
                float time = i*Dt;
                float remaining = Report.predictedTime-time;
                var move = approach;
                move.JumpDown = motor.Grounded && remaining <= jumpLead;
                move.JumpUp = false;
                if (motor.Grounded) PreparePlant(motor,ref move);
                motor.Tick(Dt,move,time,false,true,Vector3.zero,remaining);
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
                Report.initialYaw = Player.Yaw;
                Report.result = "抬手抛球";
                Clock = -TossLift;
            }
            if (ServeJump && Player.Grounded && Report.jumps == 0)
            {
                if (Clock <= Report.predictedTime) HoldApproach(ref input);
                PreparePlant(Player,ref input);
            }
            if (releasing)
            {
                if (Clock < -Dt*.5f) return;
                releasing = false;
                Clock = 0;
                var strike = ServeJump ? ProjectJumpStrike() : Underhand
                    ? serveStart + Player.Right*.24f + serveFacing*.63f + Vector3.up*1.02f
                    : serveStart + serveFacing*.43f + Vector3.up*2.10f;
                Report.feedOrigin = TossPoint(1);
                Report.feedVelocity = VolleyBall.Aim(Report.feedOrigin,strike,Report.predictedTime,true);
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
                Report.Schedule(ActionTiming.Start(Clock,Report.predictedTime,ServeLead,Easy));
            }
            if (Report.presses > 0) serveAge = Clock-Report.scheduledActionTime;
        }

        private float ServiceBend
        {
            get
            {
                if (!ServeJump || WaitingServe) return Player.Crouch;
                float eta = Remaining - jumpLead;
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

        private static float ServiceLoad(float eta) =>
            .29f * Ease(eta,.37f,.205f) * Ease(eta,.025f,.205f);

        private void ServePose()
        {
            float windup = WaitingServe ? 0 : Mathf.SmoothStep(0,1,(Clock+TossLift)/.43f);
            float age = Report.presses == 0 ? 0 : Mathf.Max(0,serveAge);
            float impact = Report.contacted ? Clock-Report.contactTime : -1;
            float recover = Mathf.SmoothStep(1,0,((Report.presses == 0 ? -Remaining : age-ServeLead)-.26f)/.28f);
            float flight = 0;
            if (ServeJump && !WaitingServe)
            {
                float duration = Mathf.Max(Dt,2*Report.takeoffVelocity.y/9.81f);
                if (!Player.Grounded) flight = Mathf.Clamp01((Clock-Report.jumpTime+Dt)/duration);
                Body.ServiceSteps(flight,Player.Grounded,Report.jumpLanded ? Clock-Report.jumpLandingTime : -1);
            }
            if (recover <= 0) return;
            Body.ServeMotion(LiftFraction,windup,age,impact,Underhand,Float,WaitingServe || releasing,
                Player.Grounded ? Mathf.InverseLerp(1.6f,0,Player.Speed) : 0,
                ServeJump ? Mathf.InverseLerp(0,.42f,Player.Feet.y) : 0, powerStroke, recover,flight);
            Body.StabiliseNetArms(Clock);
        }

        private void ServeContact(Vector3 start, ArmPose now)
        {
            // The firm wrist after a float is recovery, never a second chance
            // to catch a late ball against an already stationary palm.
            if (Report.presses == 0 || serveAge < .091f || serveAge > (Float ? .168f : .192f) ||
                ServeJump && Player.Grounded) return;
            var r = Report;
            var delta = Closest(Vector3.zero,start-last.r1,Ball.Position-now.r1);
            float gap = delta.magnitude - VolleyBall.Radius - .055f;
            r.closestArmGap = Mathf.Min(r.closestArmGap,Mathf.Max(0,gap));
            if (gap > 0) return;
            var p = Ball.Position;
            bool power = Drill == Drill.JumpPower;
            float duration = Underhand ? 1.83f : power ? 1.025f : ServeJump ? 1.23f : 1.42f;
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
            r.action = Item.Title;
            Record(p,Ball.Velocity,"右手");
            if (power || Drill == Drill.OverServe) powerStroke = Body.CapturePower(false, true);
            if (Float) Ball.FloatServe(p,velocity,r.randomSeed+Mathf.RoundToInt(Clock/Dt));
            else Ball.Strike(p,velocity,spin);
            r.outgoing = velocity;
            followThroughUntil = Clock + duration / 3f;
            r.passed = DidPass = true;
            r.result = "已发出";
        }

        internal static MotionInput ServeExample(TrainingTrial t, bool run = true)
        {
            bool jump = t.ServeJump;
            bool tap = jump && t.Remaining <= t.jumpLead && t.Report.jumps == 0;
            return new MotionInput {
                Move = jump && run && t.Report.jumps == 0 ? Vector2.up : Vector2.zero,
                Sprint = jump && run, JumpDown = tap,
                Pass = t.WaitingServe || (t.Report.presses==0 && t.Remaining <= ServeLead)
            };
        }

        private static void VerifyServeTiming(TrainingTrial t, Drill drill, bool easy, float expected)
        {
            // Include a second click mid-swing. Neither an early press nor a
            // late one inside the correction window should change the strike.
            foreach (float lead in new[] { easy ? .28f : .20f, easy ? .14f : .16f, 0f })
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
                if (lead == 0 ? r.contacted : !r.contacted || r.presses != 1 ||
                    Mathf.Abs(r.contactTime-expected) > Dt*.5f)
                    throw new InvalidOperationException($"Serve timing {drill}/{r.mode}: lead={lead}, " +
                        $"click={r.clickTime:F3} contact={r.contactTime:F3} expected={expected:F3}");
            }
        }

        private static void VerifyServes(TrainingTrial t)
        {
            foreach (var drill in new[] { Drill.UnderServe,Drill.OverServe,Drill.FloatServe,Drill.JumpFloat,Drill.JumpPower })
            foreach (bool easy in new[] { true,false })
            {
                t.Begin(drill,easy,0);
                float apex = 0;
                for (int i=0; i<720 && !t.Ball.Landed; ++i)
                {
                    var before = t.last.r1-t.Player.Feet;
                    t.Tick(ServeExample(t));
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
                if (easy) Debug.Log("Serve check "+info);
                VerifyServeTiming(t,drill,easy,r.contactTime);
            }
            // SRV-004 #63 (120 Hz). Begin walking 34 ticks before the toss,
            // take off 27 ticks after release and press to hit at 66 ticks.
            foreach (bool sprint in new[] { false,true })
            foreach (var drill in new[] { Drill.JumpFloat,Drill.JumpPower })
            {
                t.Begin(drill,false,0);
                for (int i=-34; i<360 && !t.Ball.Landed; ++i)
                    t.Tick(new MotionInput {
                        Move = Vector2.up, Sprint = sprint, JumpDown = i==21+27,
                        Pass = i==0 || i==21+66
                    });
                var r = t.Report;
                if (!r.contacted || r.takeoffFeet.z >= -9 || r.contactPoint.y < 2.6f ||
                    !r.landed || r.landingCenter.z <= 0 || t.Ball.NetHits != 0)
                    throw new InvalidOperationException($"Moving toss {drill}/{sprint}: gap={r.closestArmGap:F3} " +
                        $"takeoff={r.takeoffFeet:F2} contact={r.contactPoint:F2} landing={r.landingCenter:F2}");
                Debug.Log($"Moving toss {drill}/{sprint}: launch={r.feedVelocity:F2} hand={r.contactPoint:F2} " +
                    $"plant={r.takeoffFeet:F2} landing={r.landingCenter:F2}");
            }
            // #62: no approach means the ball should come down in front of
            // the stationary server. Still require a jump AND a second press.
            foreach (var drill in new[] { Drill.JumpFloat,Drill.JumpPower })
            foreach (bool jump in new[] { true,false })
            {
                t.Begin(drill,false,0);
                for(int i=0; i<540 && !t.Ball.Landed; ++i)
                {
                    var input = ServeExample(t,false);
                    if (!jump) input.JumpDown = false;
                    t.Tick(input);
                }
                var r = t.Report;
                if (r.contacted!=jump || jump && (!r.landed || t.Ball.NetHits>0 ||
                    r.landingCenter.z<=0 || r.landingCenter.z>9 ||
                    Mathf.Abs(r.contactPoint.z-r.trialStart.z-.39f)>.05f))
                    throw new InvalidOperationException($"Standing {drill}/{jump}: point={r.contactPoint:F3} " +
                        $"gap={r.closestArmGap:F3} landing={r.landingCenter} net={t.Ball.NetHits}");
            }

            // #83: 36 steps into a deep approach, then jump 53 ticks after
            // release. Adding Shift after the toss must not overrun the ball.
            foreach (bool sprint in new[] { false,true })
            {
                t.Begin(Drill.JumpFloat,false,0);
                t.Player.Feet.z = -14.07f;
                float minimum = 1, apex = 0;
                for (int i=-36; i<360 && !t.Ball.Landed; ++i)
                {
                    t.Tick(new MotionInput {
                        Move = Vector2.up, Sprint = sprint && i>0, JumpDown = i==21+53,
                        Pass = i==0 || i==21+88
                    });
                    if (i>=21 && i<=21+88)
                    {
                        minimum = Mathf.Min(minimum,t.Ball.Position.z-t.Player.Feet.z);
                        apex = Mathf.Max(apex,t.Ball.Position.y);
                    }
                }
                if (minimum<.15f || apex < 3.08f || !t.Report.passed)
                    throw new InvalidOperationException($"Deep approach {sprint}: min={minimum:F3} apex={apex:F3} " +
                        $"gap={t.Report.closestArmGap:F3} jump={t.Report.jumpTime:F3} click={t.Report.clickTime:F3}");
            }
        }
    }
}
