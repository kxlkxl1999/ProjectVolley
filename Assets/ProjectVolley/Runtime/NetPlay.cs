using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class TrainingTrial
    {
        private enum NetRole { Hitter, Blocker, Setter }
        private NetRole netRole;
        private Vector3 netFeedPoint;
        private float swingStart, handWeight, blockLift;
        private bool isRightAction, leftReach, twoHands, lowReach, stretch, attackLocked;
        private static readonly int[] Routes = { 4, 3, 2, 1, 6, 7 };
        internal int NetTarget { get; private set; }
        internal bool SetterLocked => Clock >= Report.predictedTime * (2f / 3f);

        // The drill only supplies the training role, feed and starting geometry.
        // The contact solver never branches on the drill ID.
        private void BeginNet(Drill next, bool reset)
        {
            var r = Report;
            netRole = IsSet ? NetRole.Setter : IsAttack ? NetRole.Hitter : NetRole.Blocker;
            swingStart = -10;
            blockLift = handWeight = 0;
            isRightAction = leftReach = twoHands = lowReach = stretch = attackLocked = false;
            NetTarget = next == Drill.Dump ? 7 : next == Drill.SetQuick ? 3 : 4;
            float yaw = 0;
            Vector3 start;
            float seconds = 1.60f;
            if (netRole == NetRole.Blocker)
            {
                seconds = 1.25f;
                float x = next == Drill.MoveBlock ? 1.65f : 0;
                start = new Vector3(0, 0, -0.47f);
                r.feedOrigin = new Vector3(x, 2.90f, 6.5f);
                netFeedPoint = new Vector3(x, 2.63f, -0.20f);
            }
            else if (netRole == NetRole.Setter)
            {
                start = new Vector3(0.85f, 0, next == Drill.Dump ? -0.65f : -1.10f);
                bool jump = next == Drill.JumpSet || next == Drill.Dump;
                Vector3 relative = next == Drill.LowSet ? new Vector3(0, 1.0f, 0.68f) :
                    next == Drill.OneSet ? new Vector3(0.80f, 1.77f, 0.25f) :
                    new Vector3(0, jump ? 2.62f : 2.01f, 0.24f);
                netFeedPoint = start + relative;
                r.feedOrigin = new Vector3(-0.40f, 1.12f, -5.5f);
            }
            else
            {
                yaw = next == Drill.Small ? 51 : next == Drill.Cross ? 32 :
                    next == Drill.Line ? 0 : next == Drill.BackAttack ? -4 : 13;
                bool forced = next == Drill.Forced;
                bool back = next == Drill.BackAttack;
                float depth = back ? -3.60f : forced ? -1.55f : next == Drill.Small ? -0.53f : -0.84f;
                start = new Vector3(back ? 0 : -3.1f, 0, depth);
                r.feedOrigin = new Vector3(0.85f, 2.18f, -0.85f);
                netFeedPoint = start + Quaternion.Euler(0, yaw, 0) *
                    new Vector3(0.20f, forced ? 2.26f : 2.68f, forced ? 0.82f : 0.32f);
            }
            if (reset)
            {
                Player.Feet = start;
                Player.Yaw = yaw;
                Player.Pitch = -12;
            }
            stance = start;
            r.trialStart = Player.Feet;
            r.predictedTime = seconds;
            r.feedVelocity = VolleyBall.Aim(r.feedOrigin, netFeedPoint, seconds, true);
            float lockAt = netRole == NetRole.Setter ? seconds * (2f / 3f) : 0;
            r.adjustmentStart = (float)CalibrationMath.AdjustmentStart(lockAt, seconds);
            Ball.Launch(r.feedOrigin, r.feedVelocity, Vector3.zero, true);
        }

        private void NetInput(ref MotionInput input)
        {
            var r = Report;
            bool click = input.Pass;
            input.Pass = false;
            bool open = !r.contacted && !Ball.Landed;
            bool setting = netRole == NetRole.Setter;
            bool blocking = netRole == NetRole.Blocker;
            if (setting && open)
            {
                if (Array.IndexOf(Routes, input.SetTarget) >= 0) NetTarget = input.SetTarget;
                if (input.Wheel != 0)
                {
                    int i = Array.IndexOf(Routes, NetTarget);
                    NetTarget = Routes[(i + Math.Sign(input.Wheel) + Routes.Length) % Routes.Length];
                }
            }
            bool locked = LockView || (Tracking && IsAttack && Player.Charging && input.JumpUp);
            if (IsAttack && locked && !attackLocked)
            {
                r.adjustmentStart = (float)CalibrationMath.AdjustmentStart(Clock, r.predictedTime);
                adjustment = r.mouseAdjustment = Vector2.zero;
            }
            attackLocked = locked && IsAttack;
            if (!locked)
            {
                blockLift = Mathf.MoveTowards(blockLift, 0, Dt * 8);
                return;
            }
            if (!Easy && Clock >= r.adjustmentStart && Remaining >= -0.12f)
            {
                adjustment.x = Mathf.Clamp(adjustment.x + input.Mouse.x, -185, 185);
                r.mouseAdjustment = adjustment / 185f;
            }
            input.Mouse = Vector2.zero;
            if (blocking)
                blockLift = Mathf.MoveTowards(blockLift, input.Held || click ? 1 : 0, Dt * 9);
            bool alternate = input.RightClick && !blocking && (!setting || NetTarget != 7);
            if (!click && !alternate) return;
            if (!blocking && Clock - swingStart < 0.27f) return;
            isRightAction = alternate && !click;
            r.presses++;
            r.clickTime = Clock;
            swingStart = Easy && Remaining < 0.55f && Remaining > 0.16f
                ? r.predictedTime - 0.16f : Clock;
        }

        private void NetPose()
        {
            float age = Clock - swingStart;
            if (netRole == NetRole.Blocker)
            {
                handWeight = blockLift;
                twoHands = true;
                float offset = Report.mouseAdjustment.x * 0.18f;
                if (blockLift > 0) Body.RaiseArms(blockLift, blockLift, 0.215f, offset, 0.74f);
                return;
            }

            float recovery = Easy ? 0.34f : 0.225f;
            handWeight = Mathf.SmoothStep(0, 1, age / (Easy ? 0.075f : 0.116f)) *
                Mathf.SmoothStep(1, 0, (age - recovery) / 0.16f);
            if (handWeight <= 0) return;
            Vector3 relative = netFeedPoint - Player.Feet;
            float side = Vector3.Dot(relative, Player.Right);
            float ahead = Vector3.Dot(relative, Player.Forward);
            bool setter = netRole == NetRole.Setter;
            lowReach = setter && relative.y < 1.42f;
            twoHands = setter && Mathf.Abs(side) < 0.43f;
            leftReach = side < 0;
            stretch = !setter && (ahead > 0.59f || Mathf.Abs(side) > 0.54f);
            float f = Mathf.Clamp(ahead - 0.056f, -0.04f, 0.71f);
            float x = twoHands ? Mathf.Clamp(side, -0.25f, 0.25f) :
                Mathf.Clamp(side + (leftReach ? 0.201f : -0.201f), -0.66f, 0.66f);
            float y = lowReach ? -0.435f : Mathf.Clamp(relative.y - 1.42f, 0.24f, 0.75f);
            // Lift the striking arm behind the contact plane and follow through.
            if (!setter && !stretch && !isRightAction)
                f += 0.28f * Mathf.Clamp((age - 0.145f) / 0.11f, -1, 1);
            Body.RaiseArms(twoHands || leftReach ? handWeight : 0,
                twoHands || !leftReach ? handWeight : 0, f, x, y);
        }

        // Intersect the moving ball and moving palm in their relative frame.
        private float PalmTime(Vector3 start, Vector3 before, Vector3 after)
        {
            Vector3 a = start - before, d = Ball.Position - after - a;
            float along = Vector3.Dot(a, d);
            float sq = Mathf.Max(1e-10f, d.sqrMagnitude);
            float radius = VolleyBall.Radius + 0.066f;
            float gap = (a + d * Mathf.Clamp01(-along / sq)).magnitude - radius;
            Report.closestArmGap = Mathf.Min(Report.closestArmGap, Mathf.Max(0, gap));
            if (gap > 0) return float.PositiveInfinity;
            float c = a.sqrMagnitude - radius * radius;
            return c <= 0 ? 0 : Mathf.Clamp01((-along - Mathf.Sqrt(Mathf.Max(0, along * along - sq * c))) / sq);
        }

        private void NetContact(Vector3 start, ArmPose now)
        {
            if (handWeight < 0.5f) return;
            float left = twoHands || leftReach ? PalmTime(start, last.l1, now.l1) : float.PositiveInfinity;
            float right = twoHands || !leftReach ? PalmTime(start, last.r1, now.r1) : float.PositiveInfinity;
            float t = Mathf.Min(left, right);
            if (float.IsInfinity(t)) return;
            Vector3 p = Vector3.Lerp(start, Ball.Position, t);
            var r = Report;
            Record(p, Ball.Velocity, twoHands ? "双手" : left < right ? "左手" : "右手");
            Vector3 outgoing, spin = Vector3.zero;
            float trim = r.mouseAdjustment.x;
            if (netRole == NetRole.Blocker)
            {
                Vector3 normal = (Player.Forward + Player.Right * (trim * 0.33f) + Vector3.up * 0.30f).normalized;
                outgoing = Vector3.Reflect(Ball.Velocity - Player.Velocity, normal) * 0.66f + Player.Velocity;
                r.action = "拦网";
            }
            else if (netRole == NetRole.Setter && (NetTarget != 7 || lowReach))
            {
                bool quick = isRightAction && !lowReach;
                r.action = lowReach ? "下手调整" : (!twoHands ? "单手挑" : Player.Grounded ? "" : "跳传") +
                    (quick ? "快球" : "高球");
                float x = NetTarget == 4 ? -3.3f : NetTarget == 3 ? 0 :
                    NetTarget == 6 ? 0 : 3.3f;
                float z = NetTarget == 6 || NetTarget == 1 ? -3.25f : -0.84f;
                r.aimD90 = lowReach ? 0.82f : twoHands ? 0.26f : 0.57f;
                var rng = new System.Random(r.randomSeed);
                double radial = CalibrationMath.SigmaFromD90(r.aimD90) * Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble()));
                double angle = 2 * Math.PI * rng.NextDouble();
                var goal = new Vector3(x + trim * 0.68f + (float)(radial * Math.Cos(angle)),
                    2.62f, z + (float)(radial * Math.Sin(angle)));
                outgoing = VolleyBall.Aim(p, goal, quick ? 0.56f : 1.24f, true);
            }
            else
            {
                bool dump = netRole == NetRole.Setter;
                bool soft = dump || stretch || isRightAction || p.y < 2.54f;
                r.action = dump ? "二次进攻" : stretch || p.y < 2.54f ? "处理球" : soft ? "吊球" : "扣球";
                Vector3 direction = Quaternion.Euler(0, 32 * trim, 0) * Player.Forward;
                float depth = Mathf.Clamp(Vector3.Dot(p - Player.Feet, Player.Forward) - 0.32f, -0.35f, 0.35f);
                float angle = Mathf.Abs(direction.x);
                float drive = 7.2f + 1.5f * Mathf.Clamp01(angle / 0.52f) -
                    2.7f * Mathf.InverseLerp(0.55f, 0.82f, angle);
                float range = soft ? 2.9f : drive - depth * 4.8f;
                Vector3 goal = p + direction * range;
                goal.y = VolleyBall.Radius;
                float seconds = soft ? (p.y < 2.54f ? 1.1f : 0.88f) : 0.49f;
                if (dump && p.y > 2.62f && p.z > -0.65f) seconds = 0.68f;
                // Off-net hits need a flatter launch and more flight time to clear the tape.
                if (p.z < -1.65f)
                {
                    float extra = -p.z - 1.65f;
                    goal += direction * (extra * 2f);
                    seconds += extra * 0.31f;
                }
                outgoing = VolleyBall.Aim(p, goal, seconds, true) + Player.Velocity * 0.10f;
                if (!soft) spin = Vector3.Cross(Vector3.up, direction) * 40f;
            }
            r.passed = true;
            r.result = r.action;
            r.outgoing = outgoing;
            DidPass = true;
            Ball.Strike(p, outgoing, spin);
        }

        internal string NetHint()
        {
            if (Report.contacted)
            {
                if (Ball.NetHits > 0) return Report.action + " · 触网";
                if (Ball.Landed)
                {
                    var p = Ball.FirstLanding;
                    return Report.action + (Mathf.Abs(p.x) > 4.5f || Mathf.Abs(p.z) > 9 ? " · 界外" :
                        p.z > 0 ? " · 对面落地" : " · 己方落地");
                }
                return $"{Report.action} · 触球高 {Report.contactPoint.y:F2} m";
            }
            if (Ball.Landed) return "未碰到球 · R 重试";
            bool block = netRole == NetRole.Blocker;
            bool set = netRole == NetRole.Setter;
            bool jump = block || netRole == NetRole.Hitter || netFeedPoint.y > 2.4f;
            string route = NetTarget == 7 ? "二次进攻" : NetTarget + "号位";
            if (Drill == Drill.MoveBlock && Player.Feet.x < 1.3f && Remaining > 0.82f)
                return "先按 D 向右并步约半秒，松开制动";
            if (jump && Player.Grounded && Report.jumps == 0)
            {
                if (Remaining < 0.08f) return "起跳偏晚 · R 重试";
                if (Remaining <= 0.45f) return "现在松开空格起跳！";
                if (Player.Charging) return "保持空格 · 准备松开";
                if (Remaining < 0.97f) return "按住空格蓄力";
                return block ? "准备起跳封网" : set ? route + " · 准备跳传" : "准备起跳 · 先看球";
            }
            if (block) return "按住左键伸手 · 松开收手";
            if (set && !SetterLocked) return route + " · 数字键或滚轮选目标";
            if (Remaining > 0.32f) return set ? route + " · 等球接近" : "准备挥臂";
            if (set) return NetTarget == 7 ? "点左键 · 二次进攻" : route + " · 左高右快";
            if (Drill == Drill.Tip) return "点右键轻吊";
            return "现在出手 · 左扣右吊";
        }

        public static void VerifyNet(TrainingTrial t)
        {
            foreach (bool easy in new[] { false, true })
            foreach (var drill in new[] { Drill.Spike, Drill.Tip, Drill.Small, Drill.Cross, Drill.Line,
                Drill.Forced, Drill.BackAttack, Drill.Block, Drill.MoveBlock, Drill.SetHigh,
                Drill.SetQuick, Drill.JumpSet, Drill.LowSet, Drill.Dump, Drill.OneSet })
            {
                t.Begin(drill, easy, 0.2f);
                bool block = drill == Drill.Block || drill == Drill.MoveBlock;
                bool jump = block || t.netRole == NetRole.Hitter || drill == Drill.JumpSet || drill == Drill.Dump;
                bool alternate = drill == Drill.Tip || drill == Drill.SetQuick || drill == Drill.LowSet;
                int due = Mathf.RoundToInt((t.Report.predictedTime + 0.2f) / Dt);
                int lead = easy ? 30 : 20;
                for (int i = 0; i < 780 && !t.Ball.Landed; i++)
                {
                    int n = due - i;
                    t.Tick(new MotionInput {
                        Move = drill == Drill.MoveBlock && i < 59 ? Vector2.right : Vector2.zero,
                        JumpDown = jump && n == 84, JumpUp = jump && n == 39,
                        Pass = n == lead && !alternate, RightClick = n == lead && alternate,
                        Held = block && n <= lead,
                        SetTarget = drill == Drill.Dump && n == 120 ? 7 : 0
                    });
                }
                var r = t.Report;
                bool across = t.netRole != NetRole.Setter || drill == Drill.Dump;
                if (!r.passed || !r.landed || r.outgoing.sqrMagnitude < 0.1f ||
                    (across && (r.landingCenter.z <= 0 || r.landingCenter.z > 9 ||
                     Mathf.Abs(r.landingCenter.x) > 4.5f)) ||
                    (drill == Drill.Spike && r.action != "扣球") ||
                    (drill == Drill.Tip && r.action != "吊球") ||
                    (drill == Drill.SetQuick && r.action != "快球") ||
                    (drill == Drill.Forced && r.action != "处理球") ||
                    (drill == Drill.OneSet && r.bodyPart == "双手") ||
                    (drill == Drill.LowSet && r.action != "下手调整"))
                    throw new InvalidOperationException($"Net {drill}/{r.mode}: action={r.action} t={r.contactTime:F3} " +
                        $"feet={r.playerAtTouch} gap={r.closestArmGap:F4} incoming={r.incoming} " +
                        $"outgoing={r.outgoing} point={r.contactPoint} landing={r.landingCenter}");
            }
        }
    }
}
