using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class TrainingTrial
    {
        private Vector3 passTarget;
        private string passType = "双臂垫球";
        public bool WaitingServe { get; private set; }
        private float serveAge;
        private bool ServeJump => Drill == Drill.JumpFloat || Drill == Drill.JumpPower;
        private bool Underhand => Drill == Drill.UnderServe;

        public string Guidance()
        {
            if (WaitingServe) return "左键抛球  ·  滚轮更换发球方式";
            if (IsNet && Drill == Drill.MoveBlock && Clock < 0) return NetHint();
            if (Clock < 0)
            {
                string before = Drill == Drill.Short ? "向前移动约 2.4 米" :
                    (Drill == Drill.StepLeft || Drill == Drill.Left) ? "A 向左补位" :
                    (Drill == Drill.StepRight || Drill == Drill.Right) ? "D 向右补位" :
                    IsSet ? "数字键或滚轮选目标" : "准备";
                return before + "    " + Mathf.CeilToInt(-Clock);
            }
            if (IsNet) return NetHint();
            if (IsDive) return DiveHint();
            if (IsServe)
            {
                if (ServeJump && Player.Grounded && Report.jumps == 0)
                    return Remaining > .47f ? "按住空格蓄力" : "松开空格起跳";
                return Remaining < .29f ? "点左键击球" : "看抛球  ·  准备出手";
            }
            if (Drill == Drill.Head || Drill == Drill.Chest) return "先不按键  ·  观察被动反弹";
            if (!Easy) return "左键接球  ·  来球末段滑动微调";
            return Remaining < .42f ? "现在点左键" : "等球飞近时点左键";
        }

        private void PassPose()
        {
            passType = "双臂垫球";
            if (Player.Receive < .01f || Clock < 0) return;
            Vector3 d = passTarget - Player.Feet;
            float side = Vector3.Dot(d,Player.Right);
            float ahead = Vector3.Dot(d,Player.Forward);
            float w = Player.Receive;
            if (d.y > 1.49f && Mathf.Abs(side) < .39f)
            {
                passType = "双手上手";
                Body.RaiseArms(w,w,Mathf.Clamp(ahead-.06f,.16f,.57f),side*.48f,
                    Mathf.Clamp(d.y-1.37f,.22f,.65f));
            }
            else if (Mathf.Abs(side) > .35f)
            {
                bool left = side < 0;
                passType = left ? "左手" : "右手";
                Body.RaiseArms(left ? w : 0,left ? 0 : w,Mathf.Clamp(ahead-.06f,.16f,.57f),
                    Mathf.Clamp(side-Mathf.Sign(side)*.2f,-.6f,.6f),Mathf.Clamp(d.y-1.37f,-.47f,.44f));
            }
        }

        private void BeginServe(bool reset)
        {
            if (reset) Player.Feet = new Vector3(0,0,-10.1f);
            WaitingServe = true;
            Clock = -Dt;
            Report.trialStart = Player.Feet;
            Report.result = "等待抛球";
            Report.predictedTime = ServeJump ? 1.10f : Underhand ? .56f : .77f;
            Report.adjustmentStart = Report.predictedTime*(2f/3f);
            HoldServiceBall();
        }

        private void HoldServiceBall()
        {
            var origin = Player.Feet + Vector3.up * 1.14f + Player.Forward*.46f + Player.Right*.16f;
            Ball.Launch(origin,Vector3.zero,Vector3.zero,true);
        }

        private void ServeInput(ref MotionInput input)
        {
            bool press = input.Pass;
            input.Pass = false;
            if (WaitingServe)
            {
                if (!press) return;
                float height = Underhand ? 1.03f : ServeJump ? 2.61f : 2.09f;
                float depth = Underhand ? .54f : .337f;
                Report.feedOrigin = Ball.Position;
                var strike = Player.Feet + Player.Forward*depth + Player.Right*.20f + Vector3.up*height;
                Report.feedVelocity = VolleyBall.Aim(Ball.Position, strike,Report.predictedTime,true);
                Ball.Launch(Ball.Position,Report.feedVelocity,Vector3.zero,true);
                WaitingServe = false;
                Clock = 0;
                Report.result = "抛球";
                Report.trialStart = Player.Feet;
                return;
            }
            serveAge += Dt;
            if (!Tracking) return;
            input.Mouse.y = 0;
            if (!press) return;
            Report.presses++;
            Report.clickTime = Clock;
            serveAge = Easy && Remaining > .15f && Remaining < .49f ? .15f-Remaining : 0;
        }

        private float ServeWeight => Mathf.SmoothStep(0,1,serveAge/.105f) *
            Mathf.SmoothStep(1,0,(serveAge-(Easy ? .33f : .22f))/.14f);

        private void ServePose()
        {
            if (WaitingServe) Body.RaiseArms(0,1,.4f,-.05f,-.28f);
            else if (ServeWeight > 0)
                Body.RaiseArms(0,ServeWeight, Underhand ? .48f : .28f,0,Underhand ? -.34f : .715f);
        }

        private void ServeContact(Vector3 start, ArmPose now)
        {
            if (ServeWeight < .52f || (ServeJump && Player.Grounded)) return;
            var r = Report;
            var delta = Closest(Vector3.zero,start-last.r1,Ball.Position-now.r1);
            float gap = delta.magnitude - VolleyBall.Radius - .068f;
            r.closestArmGap = Mathf.Min(r.closestArmGap,Mathf.Max(0,gap));
            if (gap > 0) return;
            var p = Ball.Position;
            bool power = Drill == Drill.JumpPower;
            bool floating = Drill == Drill.FloatServe || Drill == Drill.JumpFloat;
            float duration = Underhand ? 1.83f : power ? 1.05f : ServeJump ? 1.24f : 1.42f;
            Vector3 aim = Quaternion.Euler(0,r.mouseAdjustment.x*17f,0) * Player.Forward;
            Vector3 destination = new Vector3(p.x,VolleyBall.Radius,p.z) + aim*(Underhand ? 14.55f : 16.5f);
            Vector3 velocity = VolleyBall.Aim(p,destination,duration,true) + Player.Velocity * .055f;
            Vector3 spin = Player.Right * (floating ? .35f : Underhand ? -4 : power ? 43 : 17);
            // Counter some of the topspin drop in the initial strike angle.
            if (power) velocity.y += 1.91f;
            r.action = Item.Title;
            Record(p,Ball.Velocity,"右手");
            Ball.Strike(p,velocity,spin);
            r.outgoing = velocity;
            r.passed = DidPass = true;
            r.result = "已发出";
        }

        internal static void VerifyPractice(TrainingTrial t)
        {
            VerifyNet(t);
            VerifyDive(t);
            foreach (var item in SkillCatalog.All)
            {
                if (!item.Playable) continue;
                t.Begin(item.Task,true,.6f);
                if (t.IsNet || t.IsDive || t.Drill == Drill.Short) continue;
                int side = item.Task == Drill.Left || item.Task == Drill.StepLeft ? -1 :
                    item.Task == Drill.Right || item.Task == Drill.StepRight ? 1 : 0;
                bool passive = t.Drill == Drill.Head || t.Drill == Drill.Chest;
                bool jump = t.IsServe && t.ServeJump;
                for(int i=0; i<800 && !t.Ball.Landed; i++)
                {
                    float dt = t.Remaining;
                    t.Tick(new MotionInput {
                        Move = i < (t.Drill == Drill.Left || t.Drill == Drill.Right ? 59 : 41)
                            ? Vector2.right*side : Vector2.zero,
                        Pass = t.WaitingServe || (!passive && dt <= .175f && dt > .175f-Dt),
                        JumpDown = jump && dt <= .74f && dt > .74f-Dt,
                        JumpUp = jump && dt <= .32f && dt > .32f-Dt,
                    });
                }
                var r = t.Report;
                if (!r.contacted || !r.landed || r.passed == passive ||
                    (t.IsServe && (r.landingCenter.z < 0 || r.landingCenter.z > 9 || t.Ball.NetHits != 0)) ||
                    (item.Task == Drill.High && r.action != "双手上手") ||
                    (item.Task == Drill.ReachLeft && r.action != "左手") ||
                    (item.Task == Drill.ReachRight && r.action != "右手"))
                    throw new InvalidOperationException($"Practice {item.Id} {r.action} {r.result} gap {r.closestArmGap} " +
                        $"click {r.clickTime} contact {r.contactTime} landing {r.landingCenter} net {t.Ball.NetHits}");
            }
        }
    }
}
