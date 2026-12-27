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
        private float passReach, touchReach;
        private const int CushionTime = 6; // Six physics ticks = 50 ms.
        private int cushionTicks;
        public bool WaitingServe { get; private set; }
        private float serveAge;
        private bool ServeJump => Drill == Drill.JumpFloat || Drill == Drill.JumpPower;
        private bool Underhand => Drill == Drill.UnderServe;

        public string Guidance()
        {
            if (IsServe) return ServeHint();
            if (NetTest)
            {
                if (Clock < 0) return "看球撞网  ·  F 慢放  ·  左键救反弹";
                return Ball.NetHits>0 ? "点左键救反弹  ·  回放按 J 看触网" : "观察来球  ·  等待触网";
            }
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

        // The motor owns the input window and the maximum attainable reach.
        // Stretch the approach to the predicted meeting plane, not the finished
        // pose. Repeated taps can extend the window but never rewind the arms.
        private float PassReach()
        {
            if (Report.presses == 0 || Player.Receive <= 0) return passReach = 0;
            float advance = NetTest ? 0 : (Player.Feet.z - stance.z) / Mathf.Max(1, -Ball.Velocity.z);
            float meet = Report.predictedTime - Mathf.Clamp(advance,-.25f,.25f);
            if (Clock == Report.clickTime && passReach <= 0)
                Report.Schedule(ActionTiming.Start(Report.clickTime, meet, .12f, Easy));
            float start = Report.scheduledActionTime;
            float phase = Mathf.InverseLerp(start, Mathf.Max(start + Dt, meet + Dt), Clock + Dt);
            return passReach = Mathf.Min(Player.Receive, Mathf.Max(passReach, phase));
        }

        private void PassPose()
        {
            var p = Player;
            bool passive = Drill == Drill.Head || Drill == Drill.Chest;
            float age = Report.contacted ? Clock - Report.contactTime : -Remaining;
            float w = Report.contacted ? 0 : PassReach();
            if (!Report.contacted && (Remaining > -.065f || Clock<0))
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
            // Move to a partial preparation before the press. This is separate
            // from Player.Active, so hands can settle again without playing it.
            if (!passive && Clock>=0 && !NetTest)
            {
                float near = Ease(Mathf.Abs(handSide),1.24f,.72f);
                float wide = Mathf.Clamp01(Mathf.Abs(Vector3.Dot(stance-Report.trialStart,p.Right)));
                float prep = Ease(age,-.52f,-.085f) * Ease(age,.235f,.015f)
                    * near * (overhead ? .74f : platform ? .24f+.21f*wide : .39f);
                w = prep + (1-prep)*w;
            }
            float load = Mathf.SmoothStep(0, 1, (age + .47f) / .39f) *
                         Mathf.SmoothStep(1, 0, (age + .04f) / .27f);
            float extend = Mathf.SmoothStep(0, 1, age / .16f);
            float step = Mathf.Clamp(Vector3.Dot(stance - Report.trialStart, p.Right), -1, 1);
            passBend = passive || !p.Grounded || p.Charging ? 0 :
                Mathf.Min(1 - p.Crouch, load * (overhead ? .13f : .34f + .11f * Mathf.Abs(step)));
            if (!Report.contacted) touchReach = w;
            else
            {
                // Finish from the actual contact posture. Neither expiration of
                // the press nor an extra click may truncate the follow-through.
                w = Report.passed ? Mathf.Lerp(touchReach, 1, Ease(age, 0, .065f)) : touchReach;
                w *= 1 - Ease(age, Report.passed ? .12f : 0, Report.passed ? .42f : .23f);
            }
            float height = Mathf.Clamp(handHeight - .16f, .66f, 1.19f) + .17f * extend;
            float cushion = 0;
            if (platform && Report.passed)
            {
                float pace = Mathf.Abs(Vector3.Dot(Report.incoming,p.Forward));
                float amount = Easy ? 1 : Mathf.Clamp01(-Report.mouseAdjustment.y*1.25f);
                float absorb = Mathf.InverseLerp(10,15,pace) * amount;
                // Hold the low platform briefly on a hard dig. Sending it
                // upward at the same time would cancel the give at the wrist.
                height -= .16f * extend * absorb;
                cushion = absorb *
                    Mathf.SmoothStep(0,1,age/.07f) * Mathf.SmoothStep(1,0,(age-.07f)/.155f);
            }
            float lean = platform || overhead ? 0 : Mathf.Sign(handSide)*w;
            float plant = step * Ease(age,-.47f,-.096f) * Ease(age,.45f,.39f);
            float recover = Mathf.InverseLerp(.006f,.38f,age);
            Body.Pose(p.Feet, bodyYaw, p.Velocity, p.Grounded, p.Crouch + passBend,
                platform ? w : 0, p.Stride, CameraIndex == 0, plant,
                height, Mathf.Clamp(handSide, -.25f, .25f), impact: platform ? ContactPulse() : 0,
                cushion: cushion, sideReach: lean, drive: p.Drive, stepRecovery: recover);
            if (w < .01f || Clock < 0 || platform) return;
            float shoulder = 1.365f - .32f * (p.Crouch + passBend);
            if (overhead)
            {
                float recoil = Mathf.SmoothStep(0,1,age/.026f) * Mathf.SmoothStep(1,0,(age-.026f)/.061f);
                float push = Mathf.SmoothStep(0,1,(age-.032f)/.125f);
                float high = Mathf.Clamp(handHeight - shoulder - .13f, .22f, .58f);
                Body.RaiseArms(w, w, .39f - recoil*.044f + push*.046f, handSide*.72f,
                    high - recoil*.055f + push*.12f, HandShape.Set,
                    recoil-.56f*push*Mathf.SmoothStep(1,0,(age-.115f)/.1f));
            }
            else
            {
                bool left = passType == "左手";
                Body.RaiseArms(left ? w : 0, left ? 0 : w, .39f,
                    Mathf.Clamp(handSide - Mathf.Sign(handSide)*.2f - .18f*lean, -.58f, .58f),
                    Mathf.Clamp(handHeight - shoulder - .095f + .08f*w, -.47f, .44f) + .1f * extend, HandShape.Dig);
            }
        }

        private void ReleaseOverhead()
        {
            float u = 1 - (--cushionTicks / (float)CushionTime);
            var velocity = Vector3.Lerp(Report.incoming * .22f, Report.outgoing, u * u);
            Ball.Strike(Ball.Position, velocity, Ball.Spin);
        }

        internal static void VerifyPractice(TrainingTrial t)
        {
            // Report independent drill failures together on a batch run.
            var failures = new System.Collections.Generic.List<Exception>();
            foreach (var check in new Action<TrainingTrial>[] {
                VerifyPassVariants, VerifyServes, VerifySetting, VerifyNet, VerifyDive })
            {
                try { check(t); }
                catch (InvalidOperationException e) { Debug.LogException(e); failures.Add(e); }
            }
            if (failures.Count > 0) throw new AggregateException(failures);
            foreach (var item in SkillCatalog.All)
            {
                if (!item.Playable) continue;
                t.Begin(item.Task,true,.6f);
                if (t.IsNet || t.IsDive || t.Drill == Drill.Short || t.IsServe) continue;
                int side = item.Task == Drill.Left || item.Task == Drill.StepLeft ? -1 :
                    item.Task == Drill.Right || item.Task == Drill.StepRight ? 1 : 0;
                bool passive = t.Drill == Drill.Head || t.Drill == Drill.Chest;
                for(int i=0; i<800 && !t.Ball.Landed; i++)
                {
                    float dt = t.Remaining;
                    t.Tick(new MotionInput {
                        Move = i < (t.Drill == Drill.Left || t.Drill == Drill.Right ? 59 : 41)
                            ? Vector2.right*side : Vector2.zero,
                        Pass = !passive && dt <= .175f && dt > .175f-Dt
                    });
                }
                var r = t.Report;
                if (!r.contacted || !r.landed || r.passed == passive ||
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
            // An early accepted command must still be extending in the final
            // 60 ms. A second tap cannot restart it, or shorten the recovery.
            foreach (bool easy in new[] { true, false })
            {
                t.Begin(Drill.Front, easy, 0);
                float lead = easy ? .34f : .21f;
                float before = 0;
                bool advancing = false;
                for (int i = 0; i < 240 && !t.Report.contacted; i++)
                {
                    float left = t.Remaining;
                    t.Tick(new MotionInput { Pass = (left <= lead && left > lead - Dt) ||
                        (left <= .06f && left > .06f - Dt) });
                    if (left <= .07f && left > .07f - Dt) before = t.touchReach;
                    if (left <= .03f && left > .03f - Dt)
                        advancing = before > .3f && t.touchReach > before + .08f;
                }
                if (!advancing || !t.Report.passed || t.Report.presses != 2 ||
                    t.Report.actionPressTime >= t.Report.clickTime)
                    throw new InvalidOperationException($"Receive timing {easy} {before} -> {t.touchReach}");
            }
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
                    $"cushion={soft.setterCrossing}, easy={automatic.setterCrossing}");
        }
    }
}
