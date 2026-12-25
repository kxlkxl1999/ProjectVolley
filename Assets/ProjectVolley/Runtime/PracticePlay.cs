using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class TrainingTrial
    {
        private string passType = "双臂垫球";
        private readonly float brakeRate;
        private bool shortBraking;
        private float passBend, followThroughUntil, handHeight, handSide;
        private const int CushionTime = 6; // Six physics ticks = 50 ms.
        private int cushionTicks;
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
                string before = Drill == Drill.Short ? "W 向前上步约 1 米" :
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

        private void BrakeShort(ref MotionInput input)
        {
            // A final plant uses the same deceleration as releasing W. Latch only
            // for the current step, so a new press can chase a loose ball.
            if (input.Move.y <= 0) { shortBraking = false; return; }
            float speed = Mathf.Max(0, Player.Velocity.z);
            float stoppingDistance = speed * speed / (2 * brakeRate);
            if (Player.Grounded && !Ball.Landed && !Report.contacted &&
                Player.Feet.z <= stance.z && stance.z - Player.Feet.z <= stoppingDistance + speed * Dt)
                shortBraking = true;
            if (shortBraking) input.Move.y = 0;
        }

        // Project the incoming trajectory onto the current reach plane. Moving
        // forward or backing up changes which part of the arc we intercept.
        private Vector3 Intercept(float reach)
        {
            var d = Ball.Position - Player.Feet;
            var v = Ball.Velocity;
            float closing = -Vector3.Dot(v, Player.Forward);
            if (closing < 1) return d;
            float t = Mathf.Clamp((Vector3.Dot(d, Player.Forward) - reach) / closing, -.12f, .55f);
            float drag = Drill == Drill.Short ? 0 : .11f;
            return d + v * (t * (1 - drag * t)) - Vector3.up * (4.905f * t * t);
        }

        private float ContactPulse()
        {
            if (!Report.contacted) return 0;
            float age = Clock - Report.contactTime;
            return Mathf.SmoothStep(0,1,age/.032f) * Mathf.SmoothStep(1,0,(age-.032f)/.097f);
        }

        private void PassPose()
        {
            var p = Player;
            bool passive = Drill == Drill.Head || Drill == Drill.Chest;
            float age = Report.contacted ? Clock - Report.contactTime : -Remaining;
            float w = p.Receive;
            if (!Report.contacted)
            {
                passType = "双臂垫球";
                var intercept = Intercept(.48f);
                handSide = Vector3.Dot(intercept, p.Right);
                bool high = intercept.y > 1.52f && Mathf.Abs(handSide) < .39f;
                bool single = Mathf.Abs(handSide) > .44f && Ball.Velocity.magnitude > 12;
                if (high) passType = "双手上手";
                else if (single) passType = handSide < 0 ? "左手" : "右手";
                else
                {
                    intercept = Intercept(.71f);
                    handSide = Vector3.Dot(intercept, p.Right);
                }
                handHeight = intercept.y;
            }
            bool overhead = passType == "双手上手";
            bool platform = passType == "双臂垫球";
            float load = Mathf.SmoothStep(0, 1, (age + .47f) / .39f) *
                         Mathf.SmoothStep(1, 0, (age + .04f) / .27f);
            float extend = Mathf.SmoothStep(0, 1, age / .16f);
            float step = Mathf.Clamp(Vector3.Dot(stance - Report.trialStart, p.Right), -1, 1);
            passBend = passive || !p.Grounded || p.Charging ? 0 :
                Mathf.Min(1 - p.Crouch, load * (overhead ? .13f : .34f + .11f * Mathf.Abs(step)));
            if (Report.contacted) w *= Mathf.SmoothStep(1, 0, (age - .19f) / .23f);
            float height = Mathf.Clamp(handHeight - .16f, .66f, 1.19f) + .17f * extend;
            Body.Pose(p.Feet, p.Yaw, p.Velocity, p.Grounded, p.Crouch + passBend,
                platform ? w : 0, p.Stride, CameraIndex == 0, step * load,
                height, Mathf.Clamp(handSide, -.25f, .25f), impact: platform ? ContactPulse() : 0);
            if (w < .01f || Clock < 0 || platform) return;
            float shoulder = 1.365f - .32f * (p.Crouch + passBend);
            if (overhead)
            {
                float recoil = Mathf.SmoothStep(0,1,age/.026f) * Mathf.SmoothStep(1,0,(age-.026f)/.061f);
                float push = Mathf.SmoothStep(0,1,(age-.032f)/.125f);
                float high = Mathf.Clamp(handHeight - shoulder - .13f, .22f, .58f);
                Body.RaiseArms(w, w, .39f - recoil*.044f + push*.046f, handSide*.72f,
                    high - recoil*.055f + push*.12f, HandShape.Set, recoil);
            }
            else
            {
                bool left = passType == "左手";
                Body.RaiseArms(left ? w : 0, left ? 0 : w, .39f,
                    Mathf.Clamp(handSide - Mathf.Sign(handSide)*.2f, -.58f, .58f),
                    Mathf.Clamp(handHeight - shoulder - .095f, -.47f, .44f) + .1f * extend, HandShape.Reach);
            }
        }

        private void ReleaseOverhead()
        {
            float u = 1 - (--cushionTicks / (float)CushionTime);
            var velocity = Vector3.Lerp(Report.incoming * .22f, Report.outgoing, u * u);
            Ball.Strike(Ball.Position, velocity, Ball.Spin);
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
                Report.feedDrag = true;
                Report.initialYaw = Player.Yaw;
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
            if (WaitingServe || (Clock < .32f && ServeWeight <= 0))
            {
                float toss = WaitingServe ? 0 : Mathf.SmoothStep(0,1,Clock/.19f);
                float w = WaitingServe ? 1 : Mathf.SmoothStep(1,0,(Clock-.145f)/.175f);
                Body.RaiseArms(0,w,.36f+toss*.1f,-.05f,-.35f+toss*.49f,HandShape.Toss);
            }
            else if (ServeWeight > 0)
                Body.RaiseArms(0,ServeWeight, Underhand ? .48f : .28f,0,Underhand ? -.34f : .715f,
                    Underhand ? HandShape.Reach : HandShape.Spike, Mathf.SmoothStep(0,1,(serveAge-.10f)/.1f));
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
            VerifyPassVariants(t);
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
                    ((item.Task == Drill.StepLeft || item.Task == Drill.StepRight ||
                        item.Task == Drill.Left || item.Task == Drill.Right) && r.action != "双臂垫球") ||
                    (item.Task == Drill.ReachLeft && r.action != "左手") ||
                    (item.Task == Drill.ReachRight && r.action != "右手"))
                    throw new InvalidOperationException($"Practice {item.Id} {r.action} {r.result} gap {r.closestArmGap} " +
                        $"click {r.clickTime} contact {r.contactTime} landing {r.landingCenter} net {t.Ball.NetHits}");
            }
        }

        private static void VerifyPassVariants(TrainingTrial t)
        {
            // Replay real input through the motor, including the last braking
            // step. No test changes the player's transform to force a contact.
            TrialReport Run(Drill task, bool easy, int steps = 0, float force = 0)
            {
                t.Begin(task, easy, .6f);
                bool followed = false;
                for (int i = 0; i < 730 && !t.Ball.Landed; i++)
                {
                    float lead = easy ? .31f : .145f;
                    bool press = t.Remaining <= lead && t.Remaining > lead - Dt;
                    t.Tick(new MotionInput {
                        Move = task == Drill.Short ? (t.Clock >= .12f ? Vector2.up : Vector2.zero) :
                            i < Mathf.Abs(steps) ? Vector2.up * Mathf.Sign(steps) : Vector2.zero,
                        Pass = press,
                        Mouse = t.Remaining <= .095f && t.Remaining > .095f-Dt
                            ? Vector2.up * force * 185 : Vector2.zero
                    });
                    if (t.Report.passed && t.Clock > t.Report.contactTime + .25f && t.LockView)
                        followed = true;
                }
                var r = t.Report;
                if (!r.landed || r.passed && (!followed || t.LockView))
                    throw new InvalidOperationException($"Receive follow {task} {r.result}: {followed}/{t.LockView}");
                return r;
            }
            foreach (var drill in new[] { Drill.StepLeft, Drill.StepRight })
                if (Run(drill, true).contacted)
                    throw new InvalidOperationException($"Stationary player reached {drill}");
            var shortBall = Run(Drill.Short, false);
            if (!shortBall.passed || Mathf.Abs(t.Player.Feet.z + 2.575f) > .06f ||
                shortBall.moveAtTouch.sqrMagnitude > .01f || shortBall.crouchAtTouch < .18f)
                throw new InvalidOperationException($"Short step {shortBall.action} feet={t.Player.Feet} " +
                    $"speed={shortBall.moveAtTouch} bend={shortBall.crouchAtTouch}");
            var back = Run(Drill.High, true, -45);
            var forward = Run(Drill.Front, true, 45);
            if (back.action != "双臂垫球" || forward.action != "双手上手")
                throw new InvalidOperationException($"Height selection: back={back.action} {back.contactPoint}, " +
                    $"forward={forward.action} {forward.contactPoint}");
            var normal = Run(Drill.Front, false);
            var light = Run(Drill.Push, false);
            var lifted = Run(Drill.Push, false, force: 1);
            if (normal.passApex < 4.2f || normal.passApex > 5.25f ||
                lifted.passApex < light.passApex + .4f || lifted.setterCrossing.z >= -.4f)
                throw new InvalidOperationException($"Pass arc: {normal.passApex} light={light.passApex} " +
                    $"lifted={lifted.passApex} goal={lifted.setterCrossing}");
            var rigid = Run(Drill.Brake, false);
            var soft = Run(Drill.Brake, false, force: -.82f);
            var automatic = Run(Drill.Brake, true);
            if (rigid.incoming.magnitude < 16 || rigid.landingCenter.z <= 0 ||
                !soft.measuredAtSetter || soft.setterCrossing.z > -.4f ||
                !automatic.measuredAtSetter || automatic.setterCrossing.z > -.4f)
                throw new InvalidOperationException($"Heavy ball: {rigid.incoming}, rigid={rigid.landingCenter}, " +
                    $"yield={soft.setterCrossing}, easy={automatic.setterCrossing}");
        }
    }
}
