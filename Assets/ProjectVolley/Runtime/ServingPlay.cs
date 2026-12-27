using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class TrainingTrial
    {
        private const float TossLift = 21 * Dt;
        private bool releasing;
        private bool Float => Drill == Drill.FloatServe || Drill == Drill.JumpFloat;
        private float LiftFraction => WaitingServe ? 0 : Mathf.SmoothStep(0,1,1+Clock/TossLift);
        private Vector3 serveStart, serveFacing;
        private float ServeDuration => Underhand ? .70f : ServeJump ? 1.10f : .99f;

        private string ServeHint()
        {
            if (WaitingServe) return ServeJump ? "左键前抛，同时 Shift + W 助跑" : "左键向前抛球  ·  滚轮换发球方式";
            if (Report.contacted || Ball.Landed) return "";
            if (ServeJump && Player.Grounded && Report.jumps == 0)
                return Remaining > .53f ? "Shift + W 助跑，准备点空格" : "点空格全力起跳";
            return Remaining < .29f ? "点左键击球" : "看抛球  ·  准备挥臂";
        }

        private void BeginServe(bool reset)
        {
            if (reset) Player.Feet = new Vector3(0,0,ServeJump ? -12.55f : -10.10f);
            releasing = false;
            WaitingServe = true;
            Clock = -TossLift;
            Report.trialStart = Player.Feet;
            Report.result = "等待抛球";
            Report.predictedTime = ServeDuration;
            Report.adjustmentStart = Report.predictedTime*(2f/3f);
            HoldServiceBall();
        }

        private Vector3 TossPoint(float phase) => Player.Feet + Player.Forward*(.43f+.06f*phase)
            + Vector3.up*(1.14f+phase*(Underhand ? .18f : .34f));

        private void HoldServiceBall() => Ball.Launch(TossPoint(LiftFraction),Vector3.zero,Vector3.zero,true);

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
                Report.initialYaw = Player.Yaw;
                Report.result = "抬手抛球";
                Clock = -TossLift;
            }
            if (ServeJump && Player.Grounded && Report.jumps == 0)
            {
                // A running plant, never a teleport. A standing jump still misses.
                if (input.Move.y > 0)
                    Player.BrakeForPlant(ref input,3.25f-Vector3.Dot(Player.Feet-serveStart,serveFacing));
                if (input.JumpDown) input.JumpUp = true;
            }
            if (releasing)
            {
                if (Clock < -Dt*.5f) return;
                releasing = false;
                Clock = 0;
                float height = Underhand ? 1.02f : ServeJump ? 2.82f : 2.10f;
                float depth = Underhand ? .63f : ServeJump ? 3.77f : .43f;
                var strike = serveStart + serveFacing*depth + Vector3.up*height;
                Report.feedOrigin = TossPoint(1);
                Report.feedVelocity = VolleyBall.Aim(Report.feedOrigin,strike,Report.predictedTime,true);
                Ball.Launch(Report.feedOrigin,Report.feedVelocity,Vector3.zero,true);
                Report.result = "抛球";
                Report.feedDrag = true;
                return;
            }
            serveAge += Dt;
            if (!Tracking || !press) return;
            Report.presses++;
            Report.clickTime = Clock;
            serveAge = Easy && Remaining > .16f && Remaining < .49f ? .16f-Remaining : 0;
        }

        private void ServePose()
        {
            float windup = WaitingServe ? 0 : Mathf.SmoothStep(0,1,(Clock+TossLift)/.43f);
            float age = Report.presses == 0 ? 0 : Mathf.Max(0,serveAge);
            float impact = Report.contacted ? Clock-Report.contactTime : -1;
            Body.ServeMotion(LiftFraction,windup,age,impact,Underhand,Float,WaitingServe || releasing);
        }

        private void ServeContact(Vector3 start, ArmPose now)
        {
            if (Report.presses == 0 || serveAge < .091f || serveAge > .241f ||
                ServeJump && Player.Grounded) return;
            var r = Report;
            var delta = Closest(Vector3.zero,start-last.r1,Ball.Position-now.r1);
            float gap = delta.magnitude - VolleyBall.Radius - .055f;
            r.closestArmGap = Mathf.Min(r.closestArmGap,Mathf.Max(0,gap));
            if (gap > 0) return;
            var p = Ball.Position;
            bool power = Drill == Drill.JumpPower;
            float duration = Underhand ? 1.83f : power ? 1.025f : ServeJump ? 1.23f : 1.42f;
            // The release follows the server's heading in world space. The
            // camera may be looking up or sideways at this point.
            Vector3 aim = Quaternion.Euler(0,r.mouseAdjustment.x*17f,0) * serveFacing;
            Vector3 destination = new Vector3(p.x,VolleyBall.Radius,p.z) + aim*(Underhand ? 14.55f : 16.5f);
            Vector3 velocity = VolleyBall.Aim(p,destination,duration,true) + Player.Velocity*.055f;
            Vector3 spin = Vector3.Cross(Vector3.up,aim) * (Underhand ? -4 : power ? 70 : 18);
            if (power) velocity.y += 2.52f;
            r.action = Item.Title;
            Record(p,Ball.Velocity,"右手");
            if (Float) Ball.FloatServe(p,velocity,r.randomSeed+Mathf.RoundToInt(Clock/Dt));
            else Ball.Strike(p,velocity,spin);
            r.outgoing = velocity;
            r.passed = DidPass = true;
            r.result = "已发出";
        }

        internal static MotionInput ServeExample(TrainingTrial t, bool run = true)
        {
            bool jump = t.ServeJump;
            bool tap = jump && t.Remaining <= .39f && t.Report.jumps == 0;
            return new MotionInput {
                Move = jump && run && t.Report.jumps == 0 ? Vector2.up : Vector2.zero,
                Sprint = jump && run, JumpDown = tap,
                Pass = t.WaitingServe || (t.Report.presses==0 && t.Remaining <= .16f)
            };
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
                    t.Tick(ServeExample(t));
                    if (!t.Report.contacted) apex = Mathf.Max(apex,t.Ball.Position.y);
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
            }
            t.Begin(Drill.JumpPower,false,0);
            for(int i=0; i<360 && !t.Ball.Landed; ++i) t.Tick(ServeExample(t,false));
            if (t.Report.contacted) throw new InvalidOperationException("Standing jump reached a running toss");
        }
    }
}
