using System;
using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        internal void SaveFingers(out Vector3 left, out Vector3 right)
        {
            left = limbs[0].fingers.TransformPoint(Vector3.forward * .082f);
            right = limbs[1].fingers.TransformPoint(Vector3.forward * .082f);
        }

        // Pose() has already built the ordinary stance for this tick. Reuse its
        // joints for the load and recovery, keeping the mesh and strike geometry together.
        internal void StretchForSave(Vector3 direction, float blend, float revolution,
            bool kneel, bool flat, bool landed)
        {
            if (blend <= 0) return;
            var heading = Quaternion.LookRotation(root.InverseTransformDirection(direction));
            var twist = Quaternion.AngleAxis(360f * revolution, Vector3.up);
            float fold = Mathf.Sin(Mathf.PI * Mathf.Abs(revolution));
            float rise = kneel ? .47f : .214f + .14f * fold;
            var pelvis = new Vector3(0, rise, 0);
            var torso = heading * Quaternion.Euler(kneel ? 54f : 85f, 0, 0) * twist;
            var belt = heading * Quaternion.Euler(kneel ? 12 : 78, 0, 0) * twist;
            trunk.localPosition = hips.localPosition = Vector3.Lerp(hips.localPosition, pelvis, blend);
            hips.localRotation = Quaternion.Slerp(hips.localRotation, belt, blend);
            trunk.localRotation = Quaternion.Slerp(trunk.localRotation, torso, blend);
            var neck = trunk.localPosition + trunk.localRotation * Vector3.up * .544f;
            head.localPosition = neck + Vector3.Lerp(new Vector3(0,.185f,.058f),
                heading * new Vector3(0, .148f, .123f), blend);
            head.localRotation = Quaternion.Slerp(head.localRotation,
                heading * Quaternion.Euler(kneel ? 12f : 24f, 0, -360f * revolution), blend);

            for (int i = 0; i < 2; ++i)
            {
                var limb = limbs[i];
                int side = i * 2 - 1;
                var shoulder = trunk.localPosition + trunk.localRotation * new Vector3(side * .201f, .483f, 0);
                var wrist = kneel ? new Vector3(side * .057f, .34f, .877f) :
                    flat ? (i == 1 ? new Vector3(0, .046f, 1.03f) : new Vector3(-.27f, .08f, .71f)) :
                    new Vector3(side * .052f, .17f, 1.065f);
                var folded = trunk.localPosition + trunk.localRotation * new Vector3(side * .10f, .44f, .19f);
                wrist = Vector3.Lerp(limb.hand.localPosition, Vector3.Lerp(heading * wrist, folded, fold), blend);
                var axis = wrist - shoulder;
                var elbowOut = Vector3.ProjectOnPlane(heading * new Vector3(side, .22f, 0), axis).normalized;
                var elbow = (shoulder + wrist) * .5f + elbowOut *
                    Mathf.Sqrt(Mathf.Max(.0003f, .314f * .314f - axis.sqrMagnitude * .25f));
                elbow = Vector3.Lerp(limb.fore.localPosition, elbow, blend);
                elbow.y = Mathf.Max(.066f, elbow.y);
                wrist.y = Mathf.Max(.046f, wrist.y);
                Segment(limb.upper, shoulder, elbow);
                Segment(limb.fore, elbow, wrist);
                limb.hand.localPosition = wrist;
                limb.hand.localRotation = Quaternion.Slerp(limb.hand.localRotation,
                    heading * Quaternion.Euler(kneel ? 7f : 0, side * 20f * fold, 0), blend);
                limb.fingers.localPosition = wrist + limb.hand.localRotation * Vector3.forward * .081f;
                limb.fingers.localRotation = Quaternion.Slerp(limb.fingers.localRotation,
                    limb.hand.localRotation, blend);

                var hip = hips.localPosition + hips.localRotation * new Vector3(side * .094f, 0, 0);
                var end = kneel ? new Vector3(side * .205f, .097f, side > 0 ? .24f : -.61f) :
                    new Vector3(side * (.146f + .045f * side), landed ? .14f : .29f, -.81f);
                var foot = Vector3.Lerp(heading * end, pelvis + torso * new Vector3(.14f * side, -.54f, -.18f), fold);
                foot = Vector3.Lerp(limb.shoe.localPosition + Vector3.up * .097f, foot, blend);
                axis = foot - hip;
                var bend = Vector3.ProjectOnPlane(heading * new Vector3(.22f * side, kneel ? 0 : -.42f, 1), axis);
                var knee = (hip + foot) * .5f + bend.normalized *
                    Mathf.Sqrt(Mathf.Max(.001f, .427f * .427f - axis.sqrMagnitude * .25f));
                knee.y = Mathf.Max(knee.y, .09f);
                Segment(limb.thigh, hip, knee);
                Segment(limb.calf, knee, foot);
                float point = kneel ? (side > 0 ? 0 : 50f) : 78f;
                limb.shoe.localRotation = Quaternion.Slerp(limb.shoe.localRotation,
                    heading * Quaternion.Euler(point, side * 12f, 0), blend);
                var sole = foot - limb.shoe.localRotation * Vector3.up * .097f;
                sole.y = Mathf.Max(sole.y, .19f * Mathf.Sin(point * blend * Mathf.Deg2Rad));
                limb.shoe.localPosition = sole;
            }
        }
    }

    internal sealed partial class TrainingTrial
    {
        private enum SaveMotion { None, Lunge, Dive, Roll, FlatHand }
        private SaveMotion save;
        private float saveAge, slideAt, saveEnd, rollSign;
        private Vector3 saveDir, saveVelocity, previousL, previousR, tipL, tipR;
        private bool Diving => save != SaveMotion.None;
        private static float Ease(float t, float from, float to) =>
            Mathf.SmoothStep(0, 1, Mathf.InverseLerp(from, to, t));

        private void ResetDive()
        {
            if (Diving)
            {
                Player.Grounded = true;
                Player.Crouch = Player.Receive = 0;
                Player.Velocity = Vector3.zero;
            }
            save = SaveMotion.None;
            saveAge = 0;
        }

        // Only this setup method knows which feed was selected. Use a fixed world
        // landing point so E can move the player relative to the identical ball.
        private void BeginDive(Drill next, bool reset)
        {
            if (reset) Player.Feet = PlayerMotor.Start;
            passType = "双臂垫球";
            var r = Report;
            var landing = PlayerMotor.Start;
            switch (next)
            {
                case Drill.Lunge: landing.z += 1.35f; break;
                case Drill.Dive: landing.z += 2.10f; break;
                case Drill.RollLeft: landing += new Vector3(-2.1f, 0, -.20f); break;
                case Drill.RollRight: landing += new Vector3(2.1f, 0, -.20f); break;
                case Drill.Pancake: landing.z += 2.60f; break;
                case Drill.OutOfReach: landing.z += 4f; break;
                default: throw new ArgumentOutOfRangeException(nameof(next));
            }
            landing.y = VolleyBall.Radius;
            r.trialStart = Player.Feet;
            r.feedOrigin = new Vector3(0, 3f, 1.30f);
            r.feedVelocity = VolleyBall.Aim(r.feedOrigin, landing, .90f, false);
            r.predictedTime = .90f;
            r.adjustmentStart = (float)CalibrationMath.AdjustmentStart(0, r.predictedTime);
            // Stance for a player who got there early and can use a normal platform.
            Vector3 intercept = r.feedOrigin + r.feedVelocity * .754f - Vector3.up * (4.905f * .754f * .754f);
            stance = new Vector3(intercept.x, 0, intercept.z - .67f);
            Ball.Launch(r.feedOrigin, r.feedVelocity, Vector3.zero, false);
        }

        internal string DiveHint()
        {
            if (Diving)
                return saveAge < slideAt ? Report.action : saveAge < saveEnd - .35f ?
                    (save == SaveMotion.Roll ? "侧滚缓冲" : "着地缓冲") : "起身";
            if (Report.contacted || Ball.Landed) return "";
            float side = Report.feedVelocity.x;
            string key = side < -1 ? "A" : side > 1 ? "D" : "W";
            string command = "Shift + " + key + " + 左键";
            if (Remaining < .40f) return "先看落点，下一球试着早点启动";
            return Remaining < .59f ? "现在扑救   " + command : "等球下降   " + command;
        }

        private void DiveInput(ref MotionInput input)
        {
            if (!Diving)
            {
                if (!Tracking || !Player.Grounded || !input.Pass || !input.Sprint ||
                    input.Move.sqrMagnitude < .1f || Player.Charging) return;
                var v = Ball.Velocity;
                var p = Ball.Position - Player.Feet;
                float left = (v.y + Mathf.Sqrt(Mathf.Max(0, v.y * v.y +
                    19.62f * (p.y - VolleyBall.Radius)))) / 9.81f;
                if (left > (Easy ? .75f : .64f) || left <= .03f) return;
                Vector3 goal = p + v * left;
                goal.y = 0;
                var direction = (input.Move.x * Player.Right + input.Move.y * Player.Forward).normalized;
                float distance = Vector3.Dot(goal, direction);
                // A player already behind the ball may still receive without diving.
                if (distance < .38f || Vector3.Dot(goal.normalized, direction) < .50f) return;
                float lateral = Vector3.Dot(direction, Player.Right);
                float approach = Mathf.Max(0, Vector3.Dot(Player.Velocity, direction));
                float reach = 1.07f + Mathf.Min(.50f, left) * 2.55f + approach * .08f;
                bool side = Mathf.Abs(lateral) > .73f;
                save = side ? SaveMotion.Roll : distance < 1.63f ? SaveMotion.Lunge :
                    distance > reach ? SaveMotion.FlatHand : SaveMotion.Dive;
                bool near = save == SaveMotion.Lunge, flat = save == SaveMotion.FlatHand;
                Report.action = side ? "侧扑翻滚" : near ? "前扑" : flat ? "Pancake" : "鱼跃";
                rollSign = Mathf.Sign(lateral);
                // Choose the launch velocity once. After takeoff the body has a
                // finite reach and cannot chase a missed ball or snap into contact.
                float meet = Mathf.Max(.11f, left - (near ? .08f : flat ? .011f : .043f));
                float wrist = near ? .93f : flat ? 1.13f : 1.02f;
                float drive = (Vector3.Dot(p + v * meet, direction) - wrist) / meet;
                float speedLimit = (near ? 2.6f : flat ? 3.64f : 3.26f) + approach * .22f;
                float speed = Mathf.Clamp(drive, Mathf.Max(.42f, approach * .55f), speedLimit);
                saveVelocity = direction * speed +
                    Vector3.ProjectOnPlane(Player.Velocity, direction) * .36f;
                saveDir = direction;
                saveAge = 0;
                slideAt = Mathf.Clamp(meet, near ? .25f : .33f, near ? .49f : .56f);
                saveEnd = slideAt + (side ? 1.08f : near ? .54f : .88f);
                Player.LandedSpeed = 0;
                Player.Receive = 0;
            }

            input = default;
            saveAge += Dt;
            if (saveAge >= saveEnd) { ResetDive(); return; }
            Player.LandedSpeed = 0;
            if (saveAge > slideAt)
            {
                if (saveAge - Dt <= slideAt) Player.LandedSpeed = 2.1f;
                saveVelocity = Vector3.MoveTowards(saveVelocity, Vector3.zero,
                    (save == SaveMotion.Lunge ? 11 : 8.4f) * Dt);
            }
            Player.Grounded = save == SaveMotion.Lunge || saveAge < .09f || saveAge > slideAt;
            Player.Crouch = Mathf.Min(Ease(saveAge, 0, .13f), 1 - Ease(saveAge, saveEnd - .32f, saveEnd));
            var candidate = Player.Feet + saveVelocity * Dt;
            candidate.x = Mathf.Clamp(candidate.x, -10.9f, 10.9f);
            candidate.z = Mathf.Clamp(candidate.z, -15.1f, -.35f);
            Player.Velocity = (candidate - Player.Feet) / Dt;
            Player.Feet = candidate;
        }

        private float Extension => Ease(saveAge, .035f, slideAt * .95f)
            * (1 - Ease(saveAge, saveEnd - .42f, saveEnd));

        private void DivePose()
        {
            if (Diving)
            {
                float roll = save == SaveMotion.Roll ?
                    rollSign * Ease(saveAge, slideAt + .055f, slideAt + .655f) : 0;
                Body.StretchForSave(saveDir, Extension, roll, save == SaveMotion.Lunge,
                    save == SaveMotion.FlatHand, saveAge > slideAt);
            }
            previousL = tipL;
            previousR = tipR;
            Body.SaveFingers(out tipL, out tipR);
        }

        private Vector3 DiveEye(Vector3 normalEye)
        {
            if (!Diving) return normalEye;
            // No bank on side rolls. Follow the centreline rather than the rotating head.
            bool near = save == SaveMotion.Lunge;
            var eye = Player.Feet + saveDir * (near ? .56f : .73f) + Vector3.up * (near ? .97f : .53f);
            return Vector3.Lerp(normalEye, eye, Extension);
        }

        private void DiveContact(Vector3 start, ArmPose now)
        {
            if (!Diving) { Contact(start, now); return; }
            // Sweep both actual forearms, then the articulated hands. The hand must
            // reach the ball before the floor; floor contact terminates this attempt.
            for (int i = 1; i <= 5; i++)
            {
                float f = i * .2f;
                Vector3 p = Vector3.Lerp(start, Ball.Position, f);
                float gap = float.PositiveInfinity;
                string part = "";
                void Test(Vector3 a, Vector3 b, float radius, string name)
                {
                    var q = Closest(p, a, b);
                    float d = (q - p).magnitude - VolleyBall.Radius - radius;
                    if (d < gap) { gap = d; part = name; }
                }
                var lw = Vector3.Lerp(last.l1, now.l1, f);
                var rw = Vector3.Lerp(last.r1, now.r1, f);
                Test(Vector3.Lerp(last.l0, now.l0, f), lw, ArmRadius, "左前臂");
                // On the flat hand the wrist narrows to meet the back of the hand.
                // Extending a full elbow-sized capsule would hit before the palm.
                Test(Vector3.Lerp(last.r0, now.r0, f), rw,
                    save == SaveMotion.FlatHand ? .034f : ArmRadius, "右前臂");
                Test(lw, Vector3.Lerp(previousL, tipL, f), .033f, "左手");
                Test(rw, Vector3.Lerp(previousR, tipR, f), .033f, "右手");
                if (save != SaveMotion.FlatHand && Extension > .86f && (rw - lw).sqrMagnitude < .0225f)
                    Test(lw, rw, .044f, "双手");
                Report.closestArmGap = Mathf.Min(Report.closestArmGap, Mathf.Max(0, gap));
                if (gap > 0) continue;
                bool pancake = save == SaveMotion.FlatHand && part == "右手" && p.y < .21f;
                Record(p, Ball.Velocity, pancake ? "手背" : part);
                var r = Report;
                r.aimD90 = pancake ? 2.5f : save == SaveMotion.Roll ? 1.4f : save == SaveMotion.Lunge ? .70f : 1f;
                var rng = new System.Random(r.randomSeed);
                double spread = CalibrationMath.SigmaFromD90(r.aimD90) * Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble()));
                double angle = Math.PI * 2 * rng.NextDouble();
                var drift = new Vector3((float)(spread * Math.Cos(angle)), 0, (float)(spread * Math.Sin(angle)));
                Vector3 output;
                if (pancake)
                {
                    var v = Ball.Velocity;
                    output = new Vector3(v.x * .42f, Mathf.Max(1.2f, -v.y * .61f), v.z * .42f) + drift;
                }
                else
                {
                    var target = new Vector3(1f, PassPlane, -1.65f) + drift;
                    output = VolleyBall.Aim(p, target, 1.04f, false) + Player.Velocity * .16f;
                }
                output += Player.Right * r.mouseAdjustment.x * 1.8f + Player.Forward * r.mouseAdjustment.y * 1.5f;
                r.outgoing = Vector3.ClampMagnitude(output, 9.4f);
                r.result = pancake ? "手背救起" : "扑救成功";
                r.passed = DidPass = true;
                Ball.Strike(p, r.outgoing, Vector3.Cross(Vector3.up, r.outgoing));
                return;
            }
        }

        public static void VerifyDive(TrainingTrial t)
        {
            void Play(Drill drill, bool easy, Vector2 move, int press, SaveMotion expected, bool hit)
            {
                t.Begin(drill, easy, 0);
                SaveMotion motion = SaveMotion.None;
                for (int i = 0; i < 265; i++)
                {
                    bool attempt = i == press;
                    t.Tick(new MotionInput { Move = attempt ? move : Vector2.zero, Sprint = attempt, Pass = attempt });
                    if (t.Diving) motion = t.save;
                }
                var r = t.Report;
                if (motion != expected || r.passed != hit || t.Diving || !t.Player.Grounded ||
                    (hit && (r.contactTime >= .90f || r.outgoing.y <= 0)) ||
                    (hit && drill == Drill.Pancake && r.bodyPart != "手背"))
                    throw new InvalidOperationException($"Save {drill} {r.mode} {motion}/{expected} " +
                        $"hit={r.passed} wanted={hit} time={r.contactTime} part={r.bodyPart} gap={r.closestArmGap}");
                // A missed save must return movement control just like a successful one.
                var before = t.Player.Feet;
                for (int i = 0; i < 12; ++i) t.Tick(new MotionInput { Move = Vector2.down });
                if (t.Player.Feet.z >= before.z - .01f)
                    throw new InvalidOperationException("Movement did not recover after " + drill);
            }
            foreach (bool easy in new[] { true, false })
            {
                Play(Drill.Lunge, easy, Vector2.up, 47, SaveMotion.Lunge, true);
                Play(Drill.Dive, easy, Vector2.up, 47, SaveMotion.Dive, true);
                Play(Drill.RollLeft, easy, Vector2.left, 47, SaveMotion.Roll, true);
                Play(Drill.RollRight, easy, Vector2.right, 47, SaveMotion.Roll, true);
                Play(Drill.Pancake, easy, Vector2.up, 47, SaveMotion.FlatHand, true);
                Play(Drill.OutOfReach, easy, Vector2.up, 47, SaveMotion.FlatHand, false);
            }
            Play(Drill.Dive, false, Vector2.up, 95, SaveMotion.FlatHand, false);
            Play(Drill.Dive, false, Vector2.zero, -1, SaveMotion.None, false);
            // Same feed a few steps closer. No dive chord or special reach should be needed.
            t.Begin(Drill.Dive, false, 0);
            t.Player.Feet = t.stance;
            t.UpdateView();
            for (int i = 0; i < 125; ++i) t.Tick(new MotionInput { Pass = i == 70 });
            if (!t.Report.passed || t.Report.action != "双臂垫球")
                throw new InvalidOperationException("Normal platform unavailable after moving into position.");
        }
    }
}
