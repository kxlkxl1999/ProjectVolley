using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class PlayerMotor
    {
        // Limit the requested running velocity. Tick still applies the athlete's
        // acceleration, braking, jump impulse and actual flight momentum.
        internal void BrakeForPlant(ref MotionInput input, float distance)
        {
            float limit = input.Sprint ? profile.sprintSpeed : profile.forwardSpeed;
            float stop = Mathf.Sqrt(2 * profile.braking * Mathf.Max(0, distance));
            if (limit > 0) input.Move.y = Mathf.Min(input.Move.y, stop / limit);
        }

        internal void UsePlantSpeed(float measuredPeak)
        {
            // A braking step converts part of the run into vertical impulse.
            // Never add this speed to the horizontal velocity.
            peakRun = Mathf.Max(peakRun, measuredPeak);
        }
    }

    internal sealed partial class TrainingTrial
    {
        private enum NetRole { Hitter, Blocker, Setter }
        private NetRole netRole;
        private Vector3 netFeedPoint;
        private float swingStart, handWeight, blockLift;
        private const float AttackLead = .18f;
        private Vector3 attackAim;
        private bool planAttack;
        private bool isRightAction, leftReach, twoHands, stretch, attackLocked;
        private const float ClosingStep = 0.70f;
        private float approachPeak, peakTime, stepBlend;
        private bool waitingForPlant, shuffle;
        private const int PlantTicks = 10;
        private int plantTicks;
        private float blockLean, blockRecovery, blockReady;
        private bool strikingLeft;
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
            planAttack = false;
            blockLift = handWeight = 0;
            approachPeak = stepBlend = 0;
            waitingForPlant = shuffle = false;
            strikingLeft = false;
            plantTicks = 0;
            blockLean = blockRecovery = 0;
            blockReady = 1;
            Body.ResetNetArms();
            peakTime = -10;
            isRightAction = leftReach = twoHands = stretch = attackLocked = false;
            NetTarget = next == Drill.Dump ? 7 : 4;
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
                BeginSetting(next, out start, out yaw, out seconds);
            }
            else
            {
                yaw = next == Drill.Small ? 51 : next == Drill.Cross ? 38 :
                    next == Drill.Line ? 0 : next == Drill.BackAttack ? -4 : 24;
                bool forced = next == Drill.Forced;
                bool back = next == Drill.BackAttack;
                // Restore the inside lane of the original outside set. For
                // the pipe, the unplayed ball should LAND 2.5–3 m from the
                // net. The hitter leaves behind the line and drifts forward.
                var facing = Quaternion.Euler(0, yaw, 0);
                netFeedPoint = new Vector3(back ? 0 : -2.85f, forced ? 2.46f : 2.96f,
                    back ? -2.54f : next == Drill.Small ? -0.46f : -0.68f);
                start = netFeedPoint - facing * new Vector3(forced ? 0.64f : 0.20f, 0, back ? 4.60f : 3.55f);
                start.y = 0;
                r.feedOrigin = new Vector3(0.85f, 2.18f, -0.85f);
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

        // Footwork is tied to distance along the chosen run-up, not the feed
        // clock. Turning away, sidestepping or releasing W cancels the assist.
        private float ToPlant => Vector3.Dot(netFeedPoint - Player.Feet, Player.Forward) - 0.46f;

        internal void ClearLostPress()
        {
            // A lost key-up during a pause cancels an uncommitted jump. After
            // release, the motor owns the remaining steps of an attack plant.
            if (plantTicks > 0 && IsAttack) return;
            waitingForPlant = false;
            if (Player.Charging) Player.CancelCharge();
        }

        private void Approach(ref MotionInput input)
        {
            if (!Player.Grounded) return;
            float distance = ToPlant;
            float lateral = Vector3.Dot(netFeedPoint - Player.Feet, Player.Right);
            bool aligned = Remaining > 0 && distance > -0.25f && distance < 3.4f &&
                Mathf.Abs(lateral) < 0.86f && Mathf.Abs(input.Move.x) < 0.45f;
            bool advancing = aligned && input.Move.y > 0.2f;
            bool planted = aligned && stepBlend > 0 && input.Move.y >= 0 &&
                (distance < ClosingStep || (waitingForPlant || plantTicks > 0) && distance < .97f);
            if (advancing && stepBlend == 0) shuffle = Mathf.Sin(Player.Stride) < -0.1f;
            stepBlend = Mathf.MoveTowards(stepBlend, advancing || planted ? 1 : 0, 10f * Dt);
            // Release commits to a physical plant. A tap and a long hold
            // both drive the full attack jump. The last two ground contacts
            // brake the run as the hips drop, even if W was already released.
            if (input.JumpDown && plantTicks == 0) waitingForPlant = true;
            bool commit = waitingForPlant && input.JumpUp;
            input.JumpDown = input.JumpUp = false;
            if (commit)
            {
                waitingForPlant = false;
                plantTicks = PlantTicks;
                input.JumpDown = true;
            }
            else if (plantTicks > 0 && --plantTicks == 0)
            {
                input.JumpUp = true;
                strikingLeft = lateral < -.12f;
            }
            if (input.JumpUp && Mathf.Abs(lateral) < .86f && distance < ClosingStep)
            {
                float reserve = 1f - Mathf.InverseLerp(.56f, .78f, Clock - peakTime);
                Player.UsePlantSpeed(approachPeak * reserve);
            }
            if (!advancing && !planted) return;
            float speed = Vector3.Dot(Player.Velocity, Player.Forward);
            if (speed > approachPeak || Clock - peakTime > 0.7f)
            {
                approachPeak = speed;
                peakTime = Clock;
            }
            if (advancing) Player.BrakeForPlant(ref input, distance);
        }

        // The plant and the landing both own their support pose. Cross-fade
        // the ordinary running lean and arm pump on the ground so that they
        // cannot disappear or return in a single frame at the boundary.
        private float AttackGait
        {
            get
            {
                if (!Player.Grounded) return 1;
                if (Report.jumpLanded && Clock-Report.jumpLandingTime < .12f)
                    return Mathf.SmoothStep(0,1,(Clock-Report.jumpLandingTime)/.12f);
                return 1-stepBlend*Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.37f,.59f,ToPlant));
            }
        }

        // Keep the landing impulse and the jump height in the motor. The
        // visible knee bend begins on the penultimate stride and unwinds
        // through toe-off, before the heels trail the hips in flight.
        private float AttackCrouch
        {
            get
            {
                if (!Player.Grounded)
                    return .075f * Mathf.SmoothStep(1,0,(Clock-Report.jumpTime)/.05f);
                float release = plantTicks > 0 ? 1f-plantTicks/(float)PlantTicks : 0;
                // The motor reports landing before ApproachPose clears the
                // previous run-up. Never apply that load on the landing tick.
                float dip = Player.LandedSpeed > 0 ? 0 :
                    stepBlend * Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.38f,.66f,ToPlant));
                float plant = Mathf.Max(.33f*dip,.42f*Mathf.SmoothStep(0,1,release/.44f));
                float takeoff = Mathf.SmoothStep(0,1,(release-.45f)/.55f);
                float bend = Mathf.Lerp(plant,.075f,takeoff);
                if (!Report.jumpLanded) return bend;
                float age = Clock - Report.jumpLandingTime;
                float absorb = .54f*Mathf.SmoothStep(0,1,age/.094f)*Mathf.SmoothStep(1,0,(age-.094f)/.21f);
                return Mathf.Max(bend,absorb);
            }
        }

        private void ApproachPose(float swingAge)
        {
            if (Player.LandedSpeed > 0) stepBlend = 0;
            // Preserve the landing stance across the switch to ground gait.
            // Carry a small part of the braking distance under the hips,
            // then let normal walking take over if the player keeps running.
            if (!Player.Grounded || Report.jumpLanded)
            {
                float age = Player.Grounded ? Clock-Report.jumpLandingTime :
                    Clock-Report.jumpTime+Dt-2*Report.takeoffVelocity.y/9.81f;
                if (age > -.155f && age < .26f)
                {
                    var drift = Vector3.ProjectOnPlane(Report.takeoffVelocity,Vector3.up);
                    var travel = Player.Grounded ? Report.jumpLandingFeet-Player.Feet : Vector3.zero;
                    float weight = Mathf.SmoothStep(0,1,(age+.155f)/.155f) *
                        Mathf.SmoothStep(1,0,(age-.086f)/.174f);
                    Body.LandingStance(travel+Vector3.ClampMagnitude(drift*.048f,.11f),weight);
                }
            }
            float d = ToPlant;
            float phase = Mathf.InverseLerp(2.87f, 1.95f, d) +
                Mathf.InverseLerp(1.95f, .93f, d) +
                Mathf.InverseLerp(.93f, .50f, d);
            float air = Player.Grounded ? 0 : Clock - Report.jumpTime;
            // The closing foot has to arrive before takeoff even when the
            // player releases farther from the net than the reference drill.
            float release = plantTicks > 0 ? 1f-plantTicks/(float)PlantTicks : Player.Grounded ? 0 : 1;
            phase = Mathf.Lerp(phase,3,Mathf.SmoothStep(0,1,release));
            float adjust = shuffle && d > 2.76f ? Mathf.Sin(Mathf.PI * Mathf.InverseLerp(3.40f, 2.76f, d)) : 0;
            if (stepBlend > 0 && air < 0.12f)
                Body.ApproachFeet(phase, stepBlend * Mathf.SmoothStep(1, 0, air / 0.12f), adjust,d);
            float lift = Mathf.SmoothStep(0, 1, air / 0.22f);
            float gather = stepBlend * Mathf.SmoothStep(0, 1, phase / .92f);
            float load = Mathf.Lerp(gather, 1, lift) * Mathf.SmoothStep(1, 0, (air - 0.48f) / 0.2f);
            if (load <= 0) return;
            float foldAge = swingAge - AttackLead;
            Body.PrepareHit(release, air, load, strikingLeft, swingAge, foldAge, phase, AttackLead);
        }

        private void NetInput(ref MotionInput input)
        {
            var r = Report;
            bool click = input.Pass;
            input.Pass = false;
            bool open = !r.contacted && !Ball.Landed;
            bool setting = netRole == NetRole.Setter;
            bool blocking = netRole == NetRole.Blocker;
            if (IsAttack) Approach(ref input);
            if (blocking)
            {
                // A release can abort the block before contact. After impact
                // maintain the wall through descent, then absorb the landing.
                if (r.passed && (Player.Grounded || blockRecovery > 0)) blockRecovery += Dt;
                bool brace = r.passed && r.jumpTime <= r.contactTime && blockRecovery < .14f;
                // The previous touch belongs to its jump only. On another
                // takeoff bring both hands back to the ready position during
                // the knee bend. Only the button can extend them above it.
                bool preparing = !r.passed || !Player.Grounded || Player.Charging ||
                    input.JumpDown || click || input.Held || brace;
                blockReady = Mathf.MoveTowards(blockReady,preparing ? 1 : 0,Dt*6.3f);
                blockLift = Mathf.MoveTowards(blockLift, input.Held || click || brace ? 1 : 0, Dt*9);
                float speed = Vector3.Dot(Player.Velocity,Player.Right);
                blockLean = Mathf.MoveTowards(blockLean,Mathf.Clamp(speed/3.8f,-1,1),Dt*6);
            }
            if (setting && open)
            {
                if (Array.IndexOf(Routes, input.SetTarget) >= 0) NetTarget = input.SetTarget;
                if (input.Wheel != 0)
                {
                    int i = Array.IndexOf(Routes, NetTarget);
                    NetTarget = Routes[(i + Math.Sign(input.Wheel) + Routes.Length) % Routes.Length];
                }
            }
            // Follow the departing ball without re-arming the swing or
            // recording subsequent mouse motion as a change to this shot.
            if (!open) return;
            bool locked = LockView || (Tracking && IsAttack && Player.Charging && input.JumpUp);
            if (IsAttack && locked && !attackLocked)
            {
                r.adjustmentStart = (float)CalibrationMath.AdjustmentStart(Clock, r.predictedTime);
                adjustment = r.mouseAdjustment = Vector2.zero;
            }
            attackLocked = locked && IsAttack;
            if (!locked) return;
            if (!Easy && Clock >= r.adjustmentStart && Remaining >= -0.12f)
            {
                adjustment.x = Mathf.Clamp(adjustment.x + input.Mouse.x, -185, 185);
                r.mouseAdjustment = adjustment / 185f;
            }
            input.Mouse = Vector2.zero;
            bool alternate = input.RightClick && !blocking && (!setting || NetTarget != 7);
            if (!click && !alternate) return;
            if (!blocking && r.presses > 0 && Clock - swingStart < 0.27f) return;
            isRightAction = alternate && !click;
            r.presses++;
            r.clickTime = Clock;
            if (IsAttack)
            {
                swingStart = ActionTiming.Start(Clock, r.predictedTime - Dt, AttackLead, Easy);
                planAttack = true;
            }
            else swingStart = setting ? SetSwingStart() : Clock;
            r.Schedule(swingStart);
        }

        // Plan after the motor has applied any take-off impulse on this tick.
        // Chasing a world-space target every tick used to cancel out the
        // last centimetres of the arm swing as the athlete moved forwards.
        private void PlanAttack()
        {
            planAttack = false;
            float drift = Mathf.Clamp(Remaining,0,.34f);
            Vector3 relative = netFeedPoint - Player.Feet - Player.Velocity*drift;
            float side = Vector3.Dot(relative, Player.Right);
            float ahead = Vector3.Dot(relative, Player.Forward);
            twoHands = false;
            leftReach = strikingLeft;
            stretch = ahead > .59f || Mathf.Abs(side) > .54f;
            attackAim = new Vector3(
                Mathf.Clamp(side + (leftReach ? .201f : -.201f), -.66f, .66f),
                Mathf.Clamp(relative.y + 4.905f*drift*drift - 1.42f, .24f, .75f),
                Mathf.Clamp(ahead - .056f, -.04f, .71f));
        }

        private void NetPose()
        {
            if (planAttack) PlanAttack();
            if (netRole == NetRole.Setter) SettingPose();
            else AttackOrBlockPose();
            Body.StabiliseNetArms(Clock);
        }

        private void AttackOrBlockPose()
        {
            float age = Clock - swingStart;
            if (IsAttack) ApproachPose(swingStart < 0 ? -1 : age);
            if (netRole == NetRole.Blocker)
            {
                float height = Player.Feet.y/Mathf.Max(.01f,Player.LastRise);
                // A held block stays fully extended on descent even when
                // the ball misses the hands. Unload once both feet land.
                bool returning = Report.passed && Report.jumpTime <= Report.contactTime;
                float extend = returning ? Mathf.SmoothStep(1,0,blockRecovery/.14f) :
                    Report.jumpLanded ? Mathf.SmoothStep(1,0,(Clock-Report.jumpLandingTime)/.14f) :
                    !Player.Grounded && Player.Velocity.y<0 ? 1 :
                    Mathf.SmoothStep(0,1,Mathf.InverseLerp(.05f,.87f,height));
                handWeight = Mathf.SmoothStep(0,1,blockLift)*extend;
                twoHands = true;
                float offset = Report.mouseAdjustment.x * 0.18f;
                // Hands start in front of the net. Raising them above the tape
                // and activating the actual palm test still require the button.
                float ready = Mathf.Max(handWeight,Mathf.SmoothStep(0,1,blockReady));
                Body.BlockPose(ready,handWeight,blockLean,offset);
                return;
            }

            if (powerStroke.Active)
            {
                Body.FinishPower(powerStroke,Clock-Report.contactTime);
                return;
            }
            bool tip = stretch || isRightAction;
            float through = age - AttackLead;
            handWeight = Mathf.SmoothStep(0,1,(age-.072f)/.083f) *
                Mathf.SmoothStep(1,0,(through-.09f)/.18f);
            if (handWeight <= 0) return;
            // Zero is a point inside the swing, never the end of a blend.
            // On a miss this same arc carries on without waiting for a ball.
            // Meet the back of the descending ball with an open palm. Rolling
            // the arm over too soon makes the fingertips graze its underside.
            // The lag is part of the stroke, independent of the click window.
            float angle = tip ? through*3.2f : (through-.016f)*11.6f;
            Vector3 aim = Quaternion.AngleAxis(angle * Mathf.Rad2Deg,Vector3.right) * attackAim;
            float pulse = Mathf.SmoothStep(0,1,(through+(tip ? .03f : .041f))/.10f);
            Body.AttackReach(leftReach,handWeight,aim,tip,pulse);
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
            if (netRole == NetRole.Setter) { SettingContact(start, now); return; }
            // The returning arm is no longer an attack surface.
            if (IsAttack && Clock-swingStart > AttackLead + (isRightAction || stretch ? .096f : .063f)) return;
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
            else
            {
                bool soft = stretch || isRightAction || p.y < 2.54f;
                r.action = stretch || p.y < 2.54f ? "处理球" : soft ? "吊球" : "扣球";
                Vector3 direction = Quaternion.Euler(0, 32 * trim, 0) * Player.Forward;
                float depth = Mathf.Clamp(Vector3.Dot(p - Player.Feet, Player.Forward) - 0.32f, -0.35f, 0.35f);
                float angle = Mathf.Abs(direction.x);
                float drive = 7.2f + 1.5f * Mathf.Clamp01(angle / 0.52f) -
                    2.7f * Mathf.InverseLerp(0.55f, 0.82f, angle);
                float range = soft ? 2.9f : drive - depth * 4.8f;
                Vector3 goal = p + direction * range;
                goal.y = VolleyBall.Radius;
                float seconds = soft ? (p.y < 2.54f ? 1.1f : 0.88f) : 0.49f;
                // Off-net hits need a flatter launch and more flight time to clear the tape.
                if (p.z < -1.65f)
                {
                    float extra = -p.z - 1.65f;
                    goal += direction * (extra * 2f);
                    seconds += extra * 0.31f;
                }
                outgoing = VolleyBall.Aim(p, goal, seconds, true) + Player.Velocity * 0.10f;
                if (!soft)
                {
                    spin = Vector3.Cross(Vector3.up, direction.normalized) * 65f;
                    powerStroke = Body.CapturePower(leftReach, false);
                }
                // TrainingTrial.LockView ends this at the first bounce.
                followThroughUntil = float.PositiveInfinity;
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
                    if (netRole == NetRole.Setter && NetTarget != 7)
                        return NetTarget == 1 || NetTarget == 6
                            ? $"{NetTarget}号位 · {Report.action} · 落地距网 {Mathf.Abs(p.z):F2} m"
                            : $"{NetTarget}号位 · {Report.action} · 最高 {Report.passApex:F2} m";
                    return Report.action + (Mathf.Abs(p.x) > 4.5f || Mathf.Abs(p.z) > 9 ? " · 界外" :
                        p.z > 0 ? " · 对面落地" : " · 己方落地");
                }
                return $"{Report.action} · 触球高 {Report.contactPoint.y:F2} m";
            }
            if (Ball.Landed) return "未碰到球 · R 重试";
            if (netRole == NetRole.Setter) return SettingHint();
            bool block = netRole == NetRole.Blocker;
            if (Drill == Drill.MoveBlock && Player.Feet.x < 1.3f && Remaining > 0.82f)
                return "先按 D 向右并步约半秒，松开制动";
            if (Player.Grounded && Report.jumps == 0)
            {
                if (Remaining < 0.08f) return "起跳偏晚 · R 重试";
                if (IsAttack)
                {
                    if (Remaining > 1.58f) return "球一抛出，准备按住 Shift + W 助跑";
                    if (Remaining > 0.83f) return "按住 Shift + W · 左、右、左三步上步";
                    if (plantTicks > 0) return "最后一步下沉 · 准备挥臂";
                    if (Remaining <= .54f) return "松空格全力起跳 · 空中左扣右吊";
                    return waitingForPlant ? "最后一步制动 · 准备松空格" : "最后一步按空格 · 松开后下沉起跳";
                }
                if (Remaining <= 0.45f) return "现在松开空格起跳！";
                if (Player.Charging) return "保持空格 · 准备松开";
                if (Remaining < 0.97f) return "准备封网 · 松开空格全力起跳";
                return block ? "准备起跳封网" : "准备起跳 · 先看球";
            }
            if (block) return "按住左键架臂 · 随起跳伸手";
            if (Remaining > 0.32f) return "准备挥臂";
            if (Drill == Drill.Tip) return "点右键轻吊";
            return "现在出手 · 左扣右吊";
        }

        // n is the remaining number of 120 Hz ticks to the nominal hit.
        internal static MotionInput AttackExample(int n, bool tip, bool easy)
        {
            bool run = n <= 172 && n >= 48;
            bool click = n == (easy ? 30 : 20);
            return new MotionInput {
                Move = run ? Vector2.up : Vector2.zero, Sprint = run,
                JumpDown = n == 75, JumpUp = n == 48,
                Pass = click && !tip, RightClick = click && tip
            };
        }

        public static void VerifyNet(TrainingTrial t)
        {
            VerifyApproach(t);
            VerifyAttackAndBlock(t);
            VerifySwingTiming(t);
            foreach (bool easy in new[] { false, true })
            foreach (var drill in new[] { Drill.Spike, Drill.Tip, Drill.Small, Drill.Cross, Drill.Line,
                Drill.Forced, Drill.BackAttack, Drill.Block, Drill.MoveBlock })
            {
                t.Begin(drill, easy, 0.2f);
                bool block = drill == Drill.Block || drill == Drill.MoveBlock;
                bool jump = block || t.netRole == NetRole.Hitter;
                bool alternate = drill == Drill.Tip;
                int due = Mathf.RoundToInt((t.Report.predictedTime + 0.2f) / Dt);
                int lead = easy ? 30 : 20;
                for (int i = 0; i < 780 && !t.Ball.Landed; i++)
                {
                    int n = due - i;
                    t.Tick(t.IsAttack ? AttackExample(n, alternate, easy) : new MotionInput {
                        Move = drill == Drill.MoveBlock && i < 59 ? Vector2.right : Vector2.zero,
                        JumpDown = jump && n == 84, JumpUp = jump && n == 39,
                        Pass = n == lead && !alternate, RightClick = n == lead && alternate,
                        Held = block && n <= lead
                    });
                    if (t.IsAttack && t.Report.passed && t.LockView == t.Ball.Landed)
                        throw new InvalidOperationException($"Lost attack follow {drill} at {t.Clock:F3}");
                    if (t.Report.passed) t.CheckPowerFinish(t.Report.action == "扣球");
                }
                var r = t.Report;
                if (!r.passed || !r.landed || r.outgoing.sqrMagnitude < 0.1f ||
                    r.landingCenter.z <= 0 || r.landingCenter.z > 9 ||
                    Mathf.Abs(r.landingCenter.x) > 4.5f ||
                    (drill == Drill.Spike && r.action != "扣球") ||
                    (drill == Drill.Tip && r.action != "吊球") ||
                    (drill == Drill.BackAttack && (r.takeoffFeet.z >= -3 ||
                        r.playerAtTouch.z - r.takeoffFeet.z < .05f || r.action != "扣球")) ||
                    (drill == Drill.Forced && r.action != "处理球"))
                    throw new InvalidOperationException($"Net {drill}/{r.mode}: action={r.action} t={r.contactTime:F3} " +
                        $"feet={r.playerAtTouch} gap={r.closestArmGap:F4} incoming={r.incoming} " +
                        $"outgoing={r.outgoing} point={r.contactPoint} landing={r.landingCenter}");
            }
        }

        private static void VerifyAttackAndBlock(TrainingTrial t)
        {
            t.Begin(Drill.BackAttack,false,0);
            for (int i=0; i<390 && !t.Ball.Landed; i++) t.Tick(default);
            float z = t.Ball.FirstLanding.z;
            if (!t.Ball.Landed || z < -3 || z > -2.5f)
                throw new InvalidOperationException($"Unplayed back-row set landed at {z:F3}");

            // Even a one-frame tap plants and dips before the full attack jump.
            t.Begin(Drill.Spike,false,0);
            float release = 0;
            var palm = t.Body.Root.Find("Right hand");
            var forearm = t.Body.Root.Find("Right forearm");
            var shoe = t.Body.Root.Find("Court shoe");
            var belt = t.Body.Root.Find("Shorts");
            float extension = 0;
            for (int n = Mathf.RoundToInt(t.Report.predictedTime/Dt); n >= -65; n--)
            {
                var input = AttackExample(n,false,false);
                input.JumpDown = input.JumpUp;
                Quaternion hand = palm.localRotation, fore = forearm.localRotation;
                t.Tick(input);
                if (n == 48) release = t.Clock;
                if (n == 43 && (!t.Player.Grounded || t.Player.Crouch < .05f))
                    throw new InvalidOperationException("Attack left the floor without a plant");
                if (n == 10 && (forearm.localPosition.z-palm.localPosition.z < .10f ||
                                shoe.localPosition.z > -.25f))
                    throw new InvalidOperationException("Spike lost elbow lead or heel recovery");
                if (n == -13 && shoe.localPosition.z < .06f)
                    throw new InvalidOperationException("Spike did not swing the legs forward");
                // Measure the advancing ankle relative to the hips. The
                // leg should open, not tuck again, as the wrist rolls over.
                if (n <= 9 && n >= -10)
                {
                    float length = (shoe.localPosition+Vector3.up*.097f-belt.localPosition).magnitude;
                    if (length < extension-.002f)
                        throw new InvalidOperationException($"Spike second knee tuck at {n}: {extension:F3} -> {length:F3}");
                    extension = length;
                }
                if (t.Report.passed && t.Clock-t.Report.contactTime < .5f*Dt)
                {
                    var gap = t.Report.contactPoint-t.last.r1;
                    float ahead = Vector3.Dot(gap,t.Player.Forward);
                    Debug.Log($"Spike palm contact: ball above={gap.y:F3} ahead={ahead:F3}");
                    if (gap.y > .12f || ahead < .032f)
                        throw new InvalidOperationException($"Spike hit under ball: {gap:F3}");
                }
                float wristTurn = Quaternion.Angle(hand,palm.localRotation);
                float armTurn = Quaternion.Angle(fore,forearm.localRotation);
                if (wristTurn > 12.1f || armTurn > 80)
                    throw new InvalidOperationException($"Attack n={n} turned palm={wristTurn:F1} forearm={armTurn:F1}");
                if (n == 17)
                {
                    var point = palm.position;
                    t.UpdateView();
                    if ((point-palm.position).sqrMagnitude > 1e-8f)
                        throw new InvalidOperationException("View refresh moved the attacking hand");
                }
            }
            var r = t.Report;
            if (Mathf.Abs(r.jumpTime-release-PlantTicks*Dt) > .001f || r.jumpHeight < .8f || r.action != "扣球")
                throw new InvalidOperationException($"Tap spike delay={r.jumpTime-release:F3} rise={r.jumpHeight:F2} action={r.action}");

            // ATK-006 #210: a later run, release 433 ms ahead and click
            // 242 ms ahead. The follow-through must not pull down too soon.
            t.Begin(Drill.Cross,false,0);
            for (int n = Mathf.RoundToInt(t.Report.predictedTime/Dt); n >= -20; n--)
                t.Tick(new MotionInput {
                    Move = n <= 145 && n >= 56 ? Vector2.up : Vector2.zero,
                    Sprint = n <= 141 && n >= 57, JumpDown = n == 102,
                    JumpUp = n == 52, Pass = n == 29
                });
            if (t.Report.action != "扣球")
                throw new InvalidOperationException($"Early swing gap={t.Report.closestArmGap:F3} height={t.Report.jumpHeight:F2}");

            // A short press still gives a full block jump.
            // Keep both hands up before take-off, after the touch and on return.
            t.Begin(Drill.Block,false,0);
            for (int n = Mathf.RoundToInt(t.Report.predictedTime/Dt); n >= -66; n--)
            {
                t.Tick(new MotionInput { Held = true, JumpDown = n==41, JumpUp = n==39 });
                float height = palm.position.y;
                if (((n == 65 || n == -66) && (height < 1.38f || height > 1.90f)) ||
                    (n == 0 && height < 2.53f) || (n == -8 && height < 2.43f))
                    throw new InvalidOperationException($"Short block at n={n} wrist height={height:F3}");
            }
            if (!t.Report.passed || t.Report.action != "拦网" ||
                Mathf.Abs(t.Report.jumpHeight-t.profile.standingRise)>.001f)
                throw new InvalidOperationException($"Short block gap={t.Report.closestArmGap:F3}");

            // BLK-001 #39: no button in the ready stance, release immediately
            // on contact. The wrists used to drop 81 cm in the next 100 ms.
            t.Begin(Drill.Block,true,0);
            for (int n = Mathf.RoundToInt(t.Report.predictedTime/Dt); n >= -85; n--)
            {
                t.Tick(new MotionInput { Held = n<=14 && !t.Report.passed, Pass = n==14,
                    JumpDown = n==121, JumpUp = n==46 });
                if (n == 135 && palm.localPosition.y < 1.38f)
                    throw new InvalidOperationException("Blocker did not prepare with raised hands");
                if (t.Report.passed && !t.Player.Grounded && palm.localPosition.y < 1.86f)
                    throw new InvalidOperationException("Blocker folded the arms before landing");
            }
            if (!t.Report.passed || palm.localPosition.y > 1.38f)
                throw new InvalidOperationException("Expected a block followed by a relaxed landing");

            // BLK-001 #21: after a successful block, a second jump without
            // holding the button used to move each wrist 50 cm in one tick.
            float peakWrist = 0, peakElbow = 0;
            for (int i=0;i<112;i++)
            {
                var wrist = palm.localPosition;
                var elbow = forearm.localPosition;
                t.Tick(new MotionInput { JumpDown=i==0, JumpUp=i==14 });
                peakWrist = Mathf.Max(peakWrist,Vector3.Distance(wrist,palm.localPosition));
                peakElbow = Mathf.Max(peakElbow,Vector3.Distance(elbow,forearm.localPosition));
                if (i==45 && (t.Player.Grounded || palm.localPosition.y < 1.38f || palm.localPosition.y>1.86f))
                    throw new InvalidOperationException($"Second jump lost its ready guard {palm.localPosition:F3}");
            }
            if (t.Report.jumps != 2 || peakWrist>.095f || peakElbow>.095f)
                throw new InvalidOperationException($"Block repeat jumps={t.Report.jumps}, wrist={peakWrist:F3}, elbow={peakElbow:F3}");

            t.Begin(Drill.Block,false,0);
            // Too early. Keep the wall until the feet return, without
            // needing a ball impulse to trigger the landing phase.
            bool descended=false;
            for (int i=0;i<112;i++)
            {
                t.Tick(new MotionInput { Held=true, JumpDown=i==2, JumpUp=i==5 });
                if (!t.Player.Grounded && t.Player.Velocity.y < -1.7f)
                {
                    descended=true;
                    if (palm.localPosition.y<1.86f) throw new InvalidOperationException("Missed block folded early");
                }
            }
            if (!descended || t.Report.passed || palm.localPosition.y>1.90f)
                throw new InvalidOperationException("Missed block landing");

            t.Begin(Drill.MoveBlock,false,0);
            for (int i=0; i<45; i++) t.Tick(new MotionInput { Move = Vector2.right, Held = true });
            var torso = t.Body.Root.Find("Raglan jersey");
            if (Vector3.Dot(torso.up,t.Player.Right) < .05f)
                throw new InvalidOperationException("Lateral block did not lean into travel");
        }

        private static void VerifyApproach(TrainingTrial t)
        {
            // Same feed and release timing. Holding the key early must not
            // crouch through the run. Jumping from the start cannot reach it.
            foreach (bool running in new[] { true, false })
            {
                t.Begin(Drill.Spike, true, 0);
                float topSpeed = 0;
                int due = Mathf.RoundToInt(t.Report.predictedTime / Dt);
                for (int n = due; n >= -100 && !t.Ball.Landed; n--)
                {
                    var input = AttackExample(n, false, true);
                    input.JumpDown = n == 136;
                    if (!running) input.Move = Vector2.zero;
                    float prior = t.ToPlant;
                    t.Tick(input);
                    topSpeed = Mathf.Max(topSpeed, t.Player.Speed);
                    if (running && n > 48 && prior > ClosingStep && t.Player.Charging)
                        throw new InvalidOperationException($"Early crouch at {prior:F2} m before plant");
                }
                var r = t.Report;
                if (r.contacted != running || r.jumps != 1 ||
                    (running && (r.approachSpeed >= topSpeed || Mathf.Abs(r.contactPoint.x+2.85f)>.17f ||
                     r.jumpHeight < .80f || r.trialStart.z > -3 || r.trialStart.z < -4)))
                    throw new InvalidOperationException($"Approach run={running} peak={topSpeed:F2} " +
                        $"release={r.approachSpeed:F2} rise={r.jumpHeight:F2} contact={r.contactPoint}");
            }
        }
    }

    public sealed partial class AthleteView
    {
        // Each integer phase ends with a foot on the floor. The right foot
        // leads into the long braking stride, then the left closes beside it.
        internal void ApproachFeet(float phase, float weight, float shuffle, float distance)
        {
            int step = Mathf.Min(2, (int)phase);
            float t = phase - step;
            for (int i = 0; i < 2; i++)
            {
                int side = i * 2 - 1;
                var leg = limbs[i];
                bool stepping = i == step % 2;
                float swing = step == 2 ? Mathf.Clamp01(1.22f*t) : t;
                float lift = stepping ? Mathf.Sin(Mathf.PI * swing) * (step == 2 ? .073f : .159f) : 0;
                if (i == 1) lift += .066f * shuffle;
                float start = stepping ? (step==0 ? -.25f : -.32f) : (step==0 ? .16f : step==1 ? .23f : .30f);
                float end = step==0 ? .23f : step==1 ? .30f : .095f;
                float travel = step == 0 ? .92f : step == 1 ? 1.02f : .43f;
                // Match the rearward local velocity of the supporting foot
                // at touchdown. Sweep the trailing heel up before it swings.
                float advance = Mathf.Lerp(start,end,Mathf.SmoothStep(0,1,swing)) + travel*swing*swing*(1-swing);
                if (step == 0 && distance > 2.87f)
                {
                    float push = Mathf.InverseLerp(3.09f,2.87f,distance);
                    advance = stepping ? -.04f-.21f*push : .04f+.12f*push;
                    if (!stepping) lift += .06f*Mathf.Sin(Mathf.PI*push);
                }
                else if (!stepping)
                {
                    // Keep the support shoe stationary in court coordinates
                    // until toe-off. During the plant the right foot stays down.
                    advance = start - travel*t;
                    if (step == 2)
                    {
                        // Release may accelerate the closing foot, but the
                        // support foot stays down until the body catches up.
                        advance = .30f-Mathf.Clamp(.93f-distance,0,.43f);
                    }
                    else
                    {
                        float toe = Mathf.InverseLerp(start+.19f,travel,travel*t);
                        lift += .14f * Mathf.SmoothStep(0,1,toe);
                        advance = Mathf.Max(-.32f,advance)-.066f*Mathf.Sin(Mathf.PI*toe);
                    }
                }
                else if (step > 0)
                {
                    lift += .14f * Mathf.SmoothStep(1,0,swing*1.35f);
                }
                var hip = hips.localPosition + hips.localRotation * new Vector3(side * .094f, 0, 0);
                var foot = Vector3.Lerp(leg.shoe.localPosition,
                    new Vector3(side * (.13f + .045f * Mathf.Clamp01(phase - 2)), lift, advance), weight);
                PoseApproachLeg(leg,hip,foot,side);
                leg.shoe.localRotation = Quaternion.Slerp(leg.shoe.localRotation,
                    Quaternion.Euler(lift*122,side*8-16*Mathf.Clamp01(phase-1),0),weight);
            }
        }

        internal void LandingStance(Vector3 drift, float weight)
        {
            var local = Vector3.ClampMagnitude(root.InverseTransformDirection(drift),.19f);
            for (int i=0;i<2;++i)
            {
                int side = i*2-1;
                var leg = limbs[i];
                var target = new Vector3(side*.19f,0,side*.042f)+local;
                PoseApproachLeg(leg,leg.thigh.localPosition,Vector3.Lerp(leg.shoe.localPosition,target,weight),side);
                leg.shoe.localRotation = Quaternion.Slerp(leg.shoe.localRotation,Quaternion.Euler(0,side*9,0),weight);
            }
        }

        // Constrain the ankle by the two leg lengths without moving the root.
        private static void PoseApproachLeg(Limb leg,Vector3 hip,Vector3 foot,int side)
        {
            var ankle = foot + Vector3.up * .097f;
            Vector3 delta = ankle - hip;
            float reach = Mathf.Sqrt(Mathf.Max(0, .854f * .854f - delta.y * delta.y - delta.x * delta.x));
            delta.z = Mathf.Clamp(delta.z, -reach, reach);
            ankle = hip + delta;
            var bend = Vector3.ProjectOnPlane(new Vector3(.22f * side, 0, 1), delta).normalized;
            var knee = (hip + ankle) * .5f + bend * Mathf.Sqrt(Mathf.Max(.0001f, .427f * .427f - .25f * delta.sqrMagnitude));
            Segment(leg.thigh, hip, knee);
            Segment(leg.calf, knee, ankle);
            leg.shoe.localPosition = ankle - Vector3.up * .097f;
        }

        internal void AttackReach(bool left, float weight, Vector3 aim, bool tip, float pulse)
        {
            // RaiseArms starts at the neutral collar. Here the shoulder is
            // already retracted by the draw, so carry that offset into the
            // stroke without moving the swept palm or its contact timing.
            var arm = limbs[left ? 0 : 1];
            int side = left ? -1 : 1;
            Vector3 draw = arm.upper.localPosition;
            Vector3 hinge = arm.fore.localPosition;
            RaiseArms(left ? weight : 0,left ? 0 : weight,aim.z,aim.x,aim.y,
                tip ? HandShape.Tip : HandShape.Spike,pulse);
            if (weight >= 1) return;
            var rest = trunk.localPosition+trunk.localRotation*new Vector3(side*.201f,.483f,0);
            var offset = Quaternion.Inverse(trunk.localRotation)*
                (arm.upper.localPosition-rest+(draw-rest)*(1-weight));
            var shoulder = MoveShoulder(arm,side,offset.y,offset.z,-side*offset.x);
            var wrist = arm.hand.localPosition;
            // The elbow stays ahead of the drawn wrist until extension.
            // Pulling it back toward the neutral pose reverses its velocity
            // while the shoulder is still travelling forward.
            var pole = tip ? arm.fore.localPosition-shoulder : new Vector3(side*.26f,.6f,.9f);
            var elbow = BendArm(shoulder,wrist,hinge,pole,weight);
            PlaceArm(arm,shoulder,elbow,wrist);
        }

        internal void BlockPose(float weight, float extend, float lean, float lateral)
        {
            // Follow lateral momentum rather than a target coordinate. This also
            // moves both physical hand centres during a running block.
            trunk.localRotation *= Quaternion.Euler(0,0,-lean*12f);
            SetCollar();
            if (weight <= 0) return;
            for (int i=0; i<2; ++i)
            {
                int side = i*2-1;
                float x = side*Mathf.Lerp(.082f,-.09f,extend) + lateral;
                RaiseArms(i == 0 ? weight : 0, i == 1 ? weight : 0,
                    Mathf.Lerp(.29f,.215f,extend), x, Mathf.Lerp(.234f,.75f,extend), HandShape.Block,extend*.36f);
                // Elbows face out in the ready stance. As the wrists rise,
                // narrow both upper arms alongside the ears.
                var arm = limbs[i];
                var shoulder = arm.upper.localPosition;
                var wrist = arm.hand.localPosition;
                var elbow = BendArm(shoulder,wrist,arm.fore.localPosition,
                    new Vector3(side*.8f,-.45f,.11f),weight*(1-extend));
                PlaceArm(arm,shoulder,elbow,wrist);
            }
        }

        private void SetCollar()
        {
            head.localPosition = trunk.localPosition + trunk.localRotation * new Vector3(0,.533f,0)
                + new Vector3(0,.185f,.058f);
        }

        internal void PrepareHit(float release, float air, float load, bool left, float swingAge, float foldAge,
            float phase, float attackLead)
        {
            // Swing on a shoulder-centred arc through the bottom, rather than
            // passing straight from behind the hip to behind the head.
            float rising = Mathf.SmoothStep(0,1,(release*.083f+air)/.260f);
            float gather = Mathf.Lerp(50,-64,Mathf.SmoothStep(0,1,(phase-.85f)/1.26f));
            float carry = Mathf.Lerp(gather,154,rising)*Mathf.Deg2Rad;
            float cock = Mathf.SmoothStep(0,1,(air-.102f)/.145f);
            float coil = cock*load*Mathf.SmoothStep(1,0,(swingAge-.022f)/.12f);
            float fold = Mathf.SmoothStep(0,1,foldAge/.126f)*load;
            float point = Mathf.SmoothStep(1,0,(swingAge-.045f)/.186f);
            float recover = Mathf.SmoothStep(1,0,(swingAge-.157f)/.125f);
            float balance = Mathf.SmoothStep(1,0,(foldAge-.085f)/.25f);
            float shoulderDrive = load*Mathf.SmoothStep(0,1,(swingAge-.07f)/.10f) *
                Mathf.SmoothStep(1,0,foldAge/.13f);
            trunk.localRotation *= Quaternion.Euler(-25*coil + 17*fold,
                (left ? -1 : 1)*(24*coil-12*fold), (left ? -1 : 1)*8*shoulderDrive);
            SetCollar();
            if (air > 0) AttackLegs(air,swingAge,load,left);
            for (int i = 0; i < 2; i++)
            {
                int side = 2*i-1;
                bool hitting = left == (i == 0);
                float w = load * (hitting ? recover : Mathf.Max(point,fold)*balance);
                if (w <= 0) continue;
                var limb = limbs[i];
                var shoulder = MoveShoulder(limb,side,.04f*rising*w,
                    (hitting ? -.035f*coil : .036f*rising)*w,0);
                var reach = new Vector3(side*.095f,-.574f*Mathf.Cos(carry),.574f*Mathf.Sin(carry));
                float lead = cock * Mathf.SmoothStep(0,1,(swingAge-.012f)/.072f);
                if (hitting)
                {
                    // Retain the high draw, then lay the forearm back as the
                    // upper arm rotates forward. The palm catches up last.
                    var behindEar = new Vector3(-side*.035f,.337f-.055f*lead,-.233f-.045f*lead);
                    reach = Vector3.Lerp(reach,behindEar,cock);
                }
                else reach = Vector3.Lerp(reach,new Vector3(-side*.12f,-.38f,.29f),1-point);
                var wrist = Vector3.Lerp(limb.hand.localPosition,shoulder+reach,w);
                var pole = new Vector3(side*.77f,-.5f,-.49f);
                if (hitting)
                {
                    pole = Vector3.Lerp(pole,new Vector3(side,.48f,-.75f),cock);
                    pole = Vector3.Lerp(pole,new Vector3(side*.26f,.6f,.9f),lead);
                }
                var elbow = BendArm(shoulder,wrist,limb.fore.localPosition,pole,w);
                PlaceArm(limb,shoulder,elbow,wrist);
                limb.hand.localPosition = wrist;
                float pitch = Mathf.Lerp(130,-64,rising);
                if (hitting) pitch = Mathf.Lerp(pitch,-102-41*lead,cock);
                else pitch = Mathf.Lerp(pitch,38,1-point);
                var rotation = Quaternion.Euler(pitch,side*10,-side*Mathf.Lerp(57,21,rising));
                limb.hand.localRotation = Quaternion.Slerp(limb.hand.localRotation,rotation,w);
                limb.grip.Pose(hitting ? HandShape.Windup : HandShape.Reach,w);
            }
            GuideArm(left,swingAge,attackLead,load*balance*Mathf.SmoothStep(0,1,(air-.06f)/.105f));
        }

        // Heel recovery and the subsequent forward swing counter the trunk
        // rotation. Work in hip space so no animation moves the jump itself.
        private void AttackLegs(float air, float swingAge, float load, bool left)
        {
            float w = load * Mathf.SmoothStep(0,1,(air-.09f)/.13f);
            if (w <= 0) return;
            for (int i=0; i<2; ++i)
            {
                var leg = limbs[i];
                int side = i*2-1;
                bool hitting = left == (i==0);
                float swing = Mathf.SmoothStep(0,1,(swingAge-(hitting ? .092f : .073f))/.183f);
                var hip = leg.thigh.localPosition;
                var tucked = new Vector3(side*.064f,-.57f,hitting ? -.46f : -.40f);
                var through = new Vector3(side*.064f,-.79f,hitting ? .19f : .25f);
                var original = leg.shoe.localPosition + Vector3.up*.097f - hip;
                // Rotate the heel around the hip and unfold the knee
                // continuously. A chord through the two targets shortens
                // the leg by 8 cm halfway through, causing a second tuck.
                var arc = Vector3.Slerp(tucked,through,swing);
                var axis = Vector3.Slerp(original,arc,w);
                var bend = Vector3.ProjectOnPlane(new Vector3(.14f*side,0,1),axis).normalized;
                var knee = hip + .5f*axis + bend*Mathf.Sqrt(Mathf.Max(.0001f,.427f*.427f-.25f*axis.sqrMagnitude));
                Segment(leg.thigh,hip,knee);
                Segment(leg.calf,knee,hip+axis);
                leg.shoe.localPosition = hip+axis-Vector3.up*.097f;
                leg.shoe.localRotation = Quaternion.Slerp(leg.shoe.localRotation,
                    Quaternion.Euler(Mathf.Lerp(45,8,swing),side*8,0),w);
            }
        }

        // Two admissible elbow planes become nearly indistinguishable as
        // the arm straightens. Transport the last pole into the new plane
        // before steering it. A camera refresh at the same clock consumes
        // no angular budget, even if the display renders faster than 120 Hz.
        private readonly Vector3[] netPoles = new Vector3[2];
        private readonly Quaternion[] netPalms = new Quaternion[2];
        private float lastNetPoseTime;

        internal void ResetNetArms() => lastNetPoseTime = float.NaN;

        internal void StabiliseNetArms(float clock)
        {
            bool reset = float.IsNaN(lastNetPoseTime);
            float elapsed = reset ? 0 : Mathf.Max(0,clock-lastNetPoseTime);
            for (int i = 0; i < 2; ++i)
            {
                var arm = limbs[i];
                var hand = arm.hand;
                Vector3 shoulder = arm.upper.localPosition;
                Vector3 pole = arm.fore.localPosition - shoulder;
                Vector3 wrist = hand.localPosition;
                if (!reset)
                {
                    hand.localRotation = Quaternion.RotateTowards(netPalms[i],hand.localRotation,1440*elapsed);
                    // Keep the physical contact centre exactly where the
                    // solver put it while the fingers rotate around it.
                    Vector3 offset = hand.localRotation * Vector3.forward * palmOffset[i].magnitude;
                    wrist += root.InverseTransformDirection(palmOffset[i]) - offset;
                    palmOffset[i] = root.TransformDirection(offset);
                    hand.localPosition = wrist;
                }
                Vector3 axis = wrist - shoulder;
                pole = Vector3.ProjectOnPlane(pole,axis).normalized;
                if (!reset)
                {
                    Vector3 prior = Vector3.ProjectOnPlane(netPoles[i],axis).normalized;
                    if (prior.sqrMagnitude > .5f)
                        pole = Vector3.RotateTowards(prior,pole,1320*Mathf.Deg2Rad*elapsed,0);
                    var elbow = BendArm(shoulder,wrist,arm.fore.localPosition,pole,1);
                    PlaceArm(arm,shoulder,elbow,wrist);
                }
                netPalms[i] = hand.localRotation;
                netPoles[i] = pole;
            }
            lastNetPoseTime = clock;
        }
    }
}
