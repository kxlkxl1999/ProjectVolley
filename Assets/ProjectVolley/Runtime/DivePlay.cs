using System;
using UnityEngine;

namespace ProjectVolley
{
    internal enum SaveMotion { None, Lunge, Dive, Roll, FlatHand }

    public sealed partial class AthleteView
    {
        internal void SaveFingers(int fist, out Vector3 left, out Vector3 right)
        {
            // A curled hand presents the thumb/index edge. The middle
            // fingertip folds into the palm and must not act as its leading edge.
            left = fist == -1 ? limbs[0].hand.TransformPoint(.022f,0,.09f) : limbs[0].grip.FingerPad;
            right = fist == 1 ? limbs[1].hand.TransformPoint(-.022f,0,.09f) : limbs[1].grip.FingerPad;
        }

        private static float SaveBlend(float time, float begin, float end) =>
            Mathf.SmoothStep(0, 1, Mathf.InverseLerp(begin, end, time));

        // The hips travel with the motor. Reach, landing and the push off the
        // floor move the joints around that centre; no limb is pinned to the ball.
        internal void StretchForSave(SaveMotion motion, Vector3 direction, float weight,
            float afterReach, float rise, int hand, float offset, float playing)
        {
            if (weight <= 0) return;
            bool roll = motion == SaveMotion.Roll, airborne = motion == SaveMotion.Dive;
            bool shortReach = motion == SaveMotion.Lunge, flat = motion == SaveMotion.FlatHand;
            float land = SaveBlend(afterReach, -.015f, airborne ? .175f : .095f);
            float brace = SaveBlend(afterReach, .018f, airborne ? .33f : .395f);
            float tuck = roll ? SaveBlend(afterReach, .06f, .33f) : 0;
            float unfold = roll ? SaveBlend(afterReach, .51f, .83f) : 0;
            float shoulderLoad = tuck * (1-SaveBlend(afterReach,.46f,.72f));
            var heading = roll ? Quaternion.identity : Quaternion.LookRotation(root.InverseTransformDirection(direction));
            float pelvis = Mathf.Lerp(shortReach ? .285f : flat ? .195f : .315f, .168f, land);
            float pitch = Mathf.Lerp(shortReach ? 78f : flat ? 93f : 94f, 92f, land);
            var torso = heading * Quaternion.Euler(pitch, 0, 0);
            var belt = heading * Quaternion.Euler(pitch - 8, 0, 0);
            var supportFrame = heading;
            if (roll)
            {
                // Lead with the hand while the head is still above the ball.
                // Only let the side of the hip and then the back take the load
                // once the dig is through. Roll diagonally over one shoulder.
                float back = SaveBlend(afterReach,.045f,.26f);
                float turn = SaveBlend(afterReach,.208f,.765f);
                float hipsOver = SaveBlend(afterReach,.148f,.71f);
                float bank = 53f + 37f*SaveBlend(afterReach,.012f,.175f);
                // Turn while crossing the back, rather than swivelling the
                // entire chest after the hands have already landed.
                float redirect = SaveBlend(afterReach,.34f,.875f);
                supportFrame = Quaternion.AngleAxis(-hand*90*(1-redirect),Vector3.up);
                var spine = supportFrame * Quaternion.AngleAxis(-90 - 180*turn,Vector3.right);
                // Move across the outside of the shoulder. Unwind the chest
                // yaw as the weight arrives, keeping the crown out of the arc.
                float diagonal = SaveBlend(afterReach,.24f,.40f)*(1-SaveBlend(afterReach,.537f,.712f));
                var bias = Quaternion.Euler(0,-hand*19*shoulderLoad*(1-SaveBlend(afterReach,.34f,.53f)),
                    -hand*(34*shoulderLoad+32*diagonal));
                torso = Quaternion.Slerp(Quaternion.AngleAxis(-hand*bank,Vector3.forward),
                    spine*bias,back);
                belt = Quaternion.Slerp(Quaternion.AngleAxis(-hand*(51+39*tuck),Vector3.forward),
                    supportFrame*Quaternion.AngleAxis(-90-180*hipsOver,Vector3.right)*
                    Quaternion.AngleAxis(-hand*42*diagonal,Vector3.forward),back);
                // The hips travel over a load-bearing shoulder, not through
                // the court. A tucked chin keeps the head clear of the floor.
                float arch = Mathf.Sin(Mathf.PI*turn);
                pelvis = .31f - .16f*back + .27f*arch;
                float lowShoulder = (torso * Vector3.up).y*.515f - Mathf.Abs((torso * Vector3.right).y)*.19f;
                pelvis = Mathf.Max(pelvis, .116f - lowShoulder);
                // Follow the actual load-bearing shoulder through the arch.
                // An unconstrained hip arc lifts the whole back off the court.
                var bearing = torso * new Vector3(-hand*(.188f-.028f*shoulderLoad),
                    .491f-.034f*shoulderLoad,.022f+.024f*unfold+.042f*shoulderLoad);
                float transfer = SaveBlend(afterReach,.21f,.34f)*(1-SaveBlend(afterReach,.56f,.705f));
                pelvis = Mathf.Lerp(pelvis,Mathf.Max(.135f,.108f-bearing.y),transfer);
                brace = unfold;
            }
            // Without the separate dig the arms prepare to brace the fall.
            // Leave a clear gap between the palms instead of joining them.
            float openReach = (1-playing)*(1-brace);
            if (!roll) brace = Mathf.Max(brace,1-playing);

            var neckOffset = head.localPosition - trunk.localPosition -
                trunk.localRotation * Vector3.up * .545f - head.localRotation * new Vector3(0, .189f, .018f);
            var basePoint = new Vector3(0, Mathf.Lerp(pelvis, .44f, rise), -.09f * rise);
            torso = Quaternion.Slerp(torso, heading * Quaternion.Euler(59, 0, 0), rise);
            belt = Quaternion.Slerp(belt, heading * Quaternion.Euler(38, 0, 0), rise);
            trunk.localPosition = hips.localPosition = Vector3.Lerp(hips.localPosition, basePoint, weight);
            hips.localRotation = Quaternion.Slerp(hips.localRotation, belt, weight);
            trunk.localRotation = Quaternion.Slerp(trunk.localRotation, torso, weight);

            // Rotate around the collar, including when the back faces the floor.
            // A world-up offset would detach the neck during a shoulder roll.
            var collar = trunk.localPosition + trunk.localRotation * Vector3.up * .545f;
            var look = roll ? torso * Quaternion.Euler(57*shoulderLoad, -hand*19*tuck, -hand*(9+26*shoulderLoad)) :
                heading * Quaternion.Euler(24f - 9f * rise, 0, 0);
            look = Quaternion.Slerp(look, heading * Quaternion.Euler(22, 0, 0),
                roll ? SaveBlend(afterReach, .57f, .80f) : 0);
            head.localRotation = Quaternion.Slerp(head.localRotation, look, weight);
            head.localPosition = collar + head.localRotation * new Vector3(0, .189f, .018f) +
                neckOffset * (1-weight);
            float headClearance = .174f + .047f*shoulderLoad;
            if (roll && head.localPosition.y < headClearance)
                head.localPosition += Vector3.up * (headClearance - head.localPosition.y);

            for (int i = 0; i < 2; ++i)
            {
                var limb = limbs[i];
                int side = i * 2 - 1;
                bool reaching = hand == 0 || hand == side;
                bool joined = hand == 0;
                var restPole = limb.fore.localPosition - .5f * (limb.upper.localPosition + limb.hand.localPosition);
                float rollLoad = reaching ? 0 : shoulderLoad;
                float lift = reaching ? (flat ? .004f : .036f) : .008f;
                var shoulder = MoveShoulder(limb, side, (lift-.034f*rollLoad)*weight,
                    (.022f+.024f*brace+.042f*rollLoad)*weight, (.013f+.028f*rollLoad)*weight);
                // Turn both landing targets and the hinge planes in the same
                // frame. Blending to a world-fixed pole here flips the knee
                // of the trailing leg as the feet come back under the body.
                // As the chest slides past the planted palms the elbows fold
                // back. The hands stay under the shoulders until push-off.
                float draw = roll ? 0 : SaveBlend(afterReach,.145f,.46f);
                var support = supportFrame * new Vector3(side * (.337f-.055f*rise), .049f + .064f*openReach,
                    (roll ? .465f : .665f-.19f*draw) + .13f*openReach - .075f*rise);
                var wrist = support;
                var handRotation = heading;
                var shape = HandShape.Floor;
                float post = roll && !reaching ? SaveBlend(afterReach,.207f,.347f)*
                    (1-SaveBlend(afterReach,.515f,.68f)) : 0;
                float clearance = roll && !reaching ? SaveBlend(afterReach,.395f,.53f)*
                    (1-SaveBlend(afterReach,.59f,.77f)) : 0;
                if (roll)
                {
                    // Keep the playing arm out through the dig. Guide the hand
                    // into the chest frame before the back turns underneath it.
                    float wrap = reaching ? SaveBlend(afterReach,.094f,.298f) :
                        SaveBlend(afterReach,.03f,.22f);
                    wrist = reaching ? new Vector3(side*1.065f,.153f,offset) :
                        shoulder + trunk.localRotation * new Vector3(side*.09f,-.275f,.43f);
                    // Move the palms out around the jersey before bracing.
                    // Passing through the shoulder collapses the elbow axis and
                    // flips the bend plane when the fingers meet the floor.
                    float open = SaveBlend(afterReach,.405f,.64f);
                    var folded = shoulder + trunk.localRotation * Vector3.Lerp(
                        new Vector3(-side*.063f, reaching ? .062f : -.09f, reaching ? .38f : .325f),
                        new Vector3(side*.216f,.104f,.21f),open);
                    wrist = Vector3.Lerp(wrist,folded,wrap);
                    // The free hand posts early, beside the loaded shoulder.
                    // Let the body travel past it before lifting to reorient.
                    var palm = new Vector3(hand*(.54f-1.60f*(afterReach-.34f)),.039f,.025f);
                    wrist = Vector3.Lerp(wrist,palm,post);
                    if (!reaching)
                    {
                        // Circle around the shoulder on the way to the floor.
                        wrist.x += hand*.084f*SaveBlend(afterReach,.18f,.26f)*(1-SaveBlend(afterReach,.27f,.37f));
                        wrist.z -= .12f*SaveBlend(afterReach,.515f,.605f)*(1-SaveBlend(afterReach,.63f,.75f));
                    }
                    // Express the open and folded wrist axes in the same
                    // torso frame, avoiding a world-space twist halfway round.
                    var start = reaching ? Quaternion.Euler(0,hand*90,-hand*89) : Quaternion.identity;
                    var closed = Quaternion.Euler(-25,-side*38,-side*61);
                    handRotation = Quaternion.Slerp(start,trunk.localRotation*closed,wrap);
                    shape = reaching ? HandShape.Dig : HandShape.Ready;
                }
                else if (reaching)
                {
                    if (joined)
                    {
                        // The joined forearms play the ball. Only after the
                        // contact window do the palms open to catch the body.
                        wrist = heading * (new Vector3(offset,shortReach ? .195f : .165f,
                            shortReach ? 1.078f : 1.105f) + GripOffset(side,0));
                        handRotation = heading * GripRotation(side,0,0);
                        shape = HandShape.Platform;
                    }
                    else
                    {
                        // The pancake hand arrives nearly straight. Let the
                        // torso catch up to it instead of dragging it along.
                        float reach = flat ? 1.094f-.145f*SaveBlend(afterReach,-.024f,.054f) :
                            shortReach ? .977f : 1.051f;
                        wrist = heading * new Vector3(offset,flat ? .045f : shortReach ? .195f : .165f,reach);
                        if (!flat)
                        {
                            handRotation = heading * Quaternion.Euler(0,0,-side*89);
                            shape = HandShape.Dig;
                        }
                    }
                }
                float palmDown = roll ? SaveBlend(afterReach,reaching ? .335f : .18f,reaching ? .55f : .325f) : brace;
                handRotation = Quaternion.Slerp(handRotation, heading, palmDown);
                float plant = roll ? SaveBlend(afterReach,.662f,.84f) : brace;
                wrist = Vector3.Lerp(limb.hand.localPosition, Vector3.Lerp(wrist, support, plant), weight);
                wrist = shoulder + Vector3.ClampMagnitude(wrist - shoulder, .627f);
                wrist.y = Mathf.Max(.045f-.006f*post, wrist.y);
                if (roll)
                {
                    float hover = SaveBlend(afterReach,.36f,.51f)*(1-SaveBlend(afterReach,.705f,.865f));
                    wrist.y = Mathf.Max(wrist.y,.045f-.006f*post+.087f*hover*(1-post));
                    wrist.y = Mathf.Max(wrist.y,.025f - .16f*(handRotation*Vector3.forward).y);
                }
                var pole = supportFrame * new Vector3(side, .24f, -.48f*(roll ? 1 : brace));
                if (roll)
                {
                    pole = trunk.localRotation * Vector3.Lerp(new Vector3(side,-.46f,.16f),
                        new Vector3(side*.34f,-1,-.055f),SaveBlend(afterReach,.44f,.70f));
                    // Guide the free elbow over the planted shoulder as the
                    // hand passes outwards, clear of the forearm axis.
                    if (reaching)
                        pole += Vector3.forward*(.57f*SaveBlend(afterReach,.081f,.15f)*
                            (1-SaveBlend(afterReach,.185f,.30f)));
                    else
                    {
                        pole += Vector3.up*(1.35f*SaveBlend(afterReach,.42f,.525f)*
                            (1-SaveBlend(afterReach,.577f,.775f)));
                        pole = Vector3.Lerp(pole,new Vector3(side*.65f,.62f,-.68f),post);
                    }
                }
                else pole = Vector3.Lerp(pole,heading*new Vector3(side*.34f,.055f,-1f),draw);
                // The shoulder and wrist have already followed the body blend.
                // Blend only the bend direction, then solve the elbow once.
                // Blending elbow positions a second time left it behind on recovery.
                if (weight < 1f) pole = Vector3.Lerp(restPole.normalized, pole.normalized, weight);
                if (roll && reaching && afterReach < 0)
                    pole += Vector3.down*(.32f*SaveBlend(weight,.12f,.60f)*(1-SaveBlend(weight,.82f,.99f)));
                var elbow = SaveJoint(shoulder, wrist, pole, .314f, .061f);
                PlaceArm(limb, shoulder, elbow, wrist);
                limb.hand.localPosition = wrist;
                limb.hand.localRotation = Quaternion.Slerp(limb.hand.localRotation,handRotation,weight);
                limb.grip.Pose(shape,weight);
                if (shape != HandShape.Floor && palmDown > 0) limb.grip.Pose(HandShape.Floor,palmDown*weight);

                var hip = hips.localPosition + hips.localRotation * new Vector3(side * .094f, 0, 0);
                bool leadLeg = side == (hand == 0 ? 1 : hand);
                // Keep the front knee loaded while the trail leg opens up.
                // An unjumped sprawl holds that low step a little longer.
                float launch = roll || afterReach >= 0 ? weight : leadLeg
                    ? Mathf.Pow(weight,airborne ? 1.19f : 1.38f)
                    : 1-Mathf.Pow(1-weight,1.75f);
                // Only the long dive pushes off both feet. The heels rise highest
                // as the chest takes the load. The shorter sprawl drags its toes.
                float kickAge = afterReach + (leadLeg ? -.055f : .035f);
                float kick = airborne ? SaveBlend(kickAge, -.185f, .18f) *
                    (1 - SaveBlend(kickAge, .22f, .68f)) : 0;
                float point = Mathf.Lerp(76f, side > 0 ? 0 : 52, rise);
                var foot = heading * new Vector3(side * .164f, .213f, -.795f);
                if (airborne)
                {
                    // Keep the thigh behind the hip and flex at the knee.
                    // The shin trails the chest landing; a fixed projected
                    // pole used to reverse when the heel crossed that plane.
                    float shin = (12f + kick*(51f+side*4f))*Mathf.Deg2Rad;
                    var kneeAnchor = new Vector3(.114f*side, pelvis-.047f+.055f*kick, -.422f);
                    foot = heading*(kneeAnchor + new Vector3(0,.427f*Mathf.Sin(shin),-.427f*Mathf.Cos(shin)));
                    point += kick*49f;
                }
                if (roll)
                {
                    foot = new Vector3(-hand * (side == hand ? .36f : .73f), .114f, side == hand ? .36f : -.07f);
                    // One knee leads the turn, then the other foot lands.
                    // Offsetting the shins also leaves a channel for the head.
                    float legTuck = reaching ? SaveBlend(afterReach,.049f,.304f) :
                        SaveBlend(afterReach,.117f,.391f);
                    float legOpen = reaching ? SaveBlend(afterReach,.48f,.78f) :
                        SaveBlend(afterReach,.565f,.881f);
                    var folded = hips.localPosition + hips.localRotation *
                        new Vector3(.205f*side, reaching ? -.25f : -.435f, reaching ? .475f : .295f);
                    foot = Vector3.Lerp(foot, folded, legTuck);
                    foot = Vector3.Lerp(foot, supportFrame * new Vector3(side * .19f, .214f, -.77f), legOpen);
                    // Keep the outside shin clear while the hip crosses the
                    // support side. Let it rotate before loading that knee.
                    if (!reaching)
                        foot.y += .177f*SaveBlend(afterReach,.39f,.50f)*(1-SaveBlend(afterReach,.56f,.70f));
                    point *= unfold;
                }
                var planted = heading * new Vector3(side * .222f, side > 0 ? .097f : .215f, side > 0 ? .105f : -.45f);
                foot = Vector3.Lerp(foot, planted, rise);
                var shoe = Quaternion.Slerp(limb.shoe.localRotation,
                    heading * Quaternion.Euler(point, side * 10f, 0), launch);
                var restFoot = limb.shoe.localPosition + limb.shoe.localRotation * Vector3.up * .097f;
                foot = Vector3.Lerp(restFoot, foot, launch);
                foot = hip + Vector3.ClampMagnitude(foot - hip, .853f);
                var sole = foot - shoe * Vector3.up * .097f;
                float minY = Mathf.Max(0, -(shoe * Vector3.forward).y * .198f);
                sole.y = Mathf.Max(sole.y, minY);
                if (!roll)
                {
                    // Keep a toe down through the push. The short sprawl
                    // transfers its weight from that foot to the bent knee.
                    float push = afterReach < 0 ? SaveBlend(weight,0,.22f) : launch;
                    if (airborne) push *= afterReach < 0 ? 1-SaveBlend(weight,.31f,.65f) : 0;
                    sole.y = Mathf.Lerp(sole.y,minY,push);
                }
                limb.shoe.localPosition = sole;
                limb.shoe.localRotation = shoe;
                foot = sole + shoe * Vector3.up * .097f;
                // Solve the leg once about the already blended ankle. Blending
                // the knee again changes the lengths of both bones during push-off.
                var lateral = supportFrame*Vector3.right;
                float splay = airborne ? Mathf.Lerp(.28f,.055f,launch*(1-rise)) : .29f;
                // Sweep the planting knee around the ankle during the deep
                // fold. Otherwise the projected knee pole passes very close
                // to the floor limit and the knee snaps inward in one tick.
                if (side > 0) splay += 1.35f*Mathf.Sin(Mathf.PI*rise);
                var bend = Vector3.Cross(foot-hip,lateral).normalized + lateral*(side*splay);
                if (roll) bend = Vector3.Lerp(hips.localRotation * new Vector3(.2f * side, 0, 1),bend,unfold);
                bend.x += side*.36f*clearance;
                var restBend = limb.calf.localPosition - .5f*(limb.thigh.localPosition + restFoot);
                bend = Vector3.Lerp(restBend.normalized,bend,Mathf.Max(launch,weight));
                var knee = SaveJoint(hip, foot, bend, .427f, .092f,.068f);
                Segment(limb.thigh, hip, knee);
                Segment(limb.calf, knee, foot);
            }
            if (roll) CarryRoll(afterReach, hand);
            else if (airborne) CarryFlight(afterReach,weight,heading);
        }

        // Approximate mass centre of the articulated rig in root space.
        // Each segment contributes its mass to its two end points. Weights sum
        // to one, including both legs and arms.
        internal Vector3 SaveCentre()
        {
            var centre = .28f*hips.localPosition + .08f*head.localPosition;
            foreach (var limb in limbs)
            {
                var ankle = limb.shoe.localPosition + limb.shoe.localRotation * Vector3.up * .097f;
                centre += .05f*limb.thigh.localPosition + .075f*limb.calf.localPosition +
                    .035f*ankle + .105f*limb.shoulder.localPosition +
                    .035f*limb.fore.localPosition + .02f*limb.hand.localPosition;
            }
            return centre;
        }

        private void CarryRoll(float afterReach, int hand)
        {
            // During the turn the hips are not the centre of mass. If they
            // follow the motor rigidly, swinging the legs over the shoulder
            // briefly reverses the whole athlete. Counterbalance after the
            // contact window, fading out before the feet take the load.
            float carry = SaveBlend(afterReach,.105f,.225f)*(1-SaveBlend(afterReach,.77f,.92f));
            if (carry <= 0) return;
            float target = hand*.16f*(1-SaveBlend(afterReach,.24f,.82f));
            TranslatePose(Vector3.right*((target-SaveCentre().x)*carry),false);
        }

        private void CarryFlight(float time, float weight, Quaternion heading)
        {
            // The motor already owns horizontal velocity. During flight the
            // arms can reach, but cannot speed up the body or arrest its fall.
            // Meet the chest slide with the same incoming velocity, then
            // absorb it over 150 ms. Leave wrist targets intact throughout.
            float flight = SaveBlend(weight,.20f,.57f)*SaveBlend(time,-.22f,-.125f)*
                (1-SaveBlend(time,.085f,.15f));
            if (flight <= 0) return;
            float height = .31f-1.60f*time+(time < 0 ? -4.905f : 1.60f/.30f)*time*time;
            var forward = heading*Vector3.forward;
            var centre = SaveCentre();
            var offset = forward*(.143f-Vector3.Dot(forward,centre)) + Vector3.up*(height-centre.y);
            // Exclude the fixed wrists and half the forearms from the shift.
            offset = Vector3.ClampMagnitude(offset,.125f)*(flight/.925f);
            foreach (var limb in limbs)
                offset.y = Mathf.Max(offset.y,.092f-limb.calf.localPosition.y);
            TranslatePose(offset,true);
        }

        private void TranslatePose(Vector3 offset, bool keepHands)
        {
            hips.localPosition += offset;
            trunk.localPosition += offset;
            head.localPosition += offset;
            foreach (var limb in limbs)
            {
                limb.shoulder.localPosition += offset;
                if (keepHands)
                {
                    var wrist = limb.hand.localPosition;
                    var pole = limb.fore.localPosition-.5f*(limb.upper.localPosition+wrist);
                    var pivot = limb.shoulder.localPosition;
                    PlaceArm(limb,pivot,SaveJoint(pivot,wrist,pole,.314f,.061f),wrist);
                }
                else
                {
                    limb.upper.localPosition += offset;
                    limb.fore.localPosition += offset;
                    limb.hand.localPosition += offset;
                }
                limb.thigh.localPosition += offset;
                limb.calf.localPosition += offset;
                limb.shoe.localPosition += offset;
            }
        }

        private static Vector3 SaveJoint(Vector3 a, Vector3 b, Vector3 pole, float length, float low,
            float soften = 0)
        {
            var axis = b - a;
            var direction = Vector3.ProjectOnPlane(pole, axis).normalized;
            var centre = (a + b) * .5f;
            float radius = Mathf.Sqrt(Mathf.Max(0, length * length - axis.sqrMagnitude * .25f));
            var joint = centre + direction * radius;
            if (joint.y >= low+soften) return joint;
            // Blend the knee's free path and the floor tangent. A hard switch
            // here makes the knee snap sideways as it leaves the court.
            if (soften > 0 && joint.y > low-soften)
            {
                float t = (joint.y-low+soften)/(2*soften);
                low += soften*t*t;
            }
            // Rotate the bend plane rather than shortening the shin/forearm on the floor.
            var up = Vector3.ProjectOnPlane(Vector3.up, axis).normalized;
            var sideways = Vector3.Cross(up, axis).normalized;
            float height = Mathf.Clamp((low - centre.y) / Mathf.Max(.001f, up.y), -radius, radius);
            float width = Mathf.Sqrt(Mathf.Max(0, radius * radius - height * height));
            return centre + up * height + sideways * (width * Mathf.Sign(Vector3.Dot(sideways, pole)));
        }
    }

    internal sealed partial class TrainingTrial
    {
        private SaveMotion save;
        private bool saveArmed;
        private float digExtension, digStart;
        private float leanIn, launchCrouch;
        private int saveHand;
        private float saveAge, reachAt, slideAt, saveEnd, saveOffset, saveDrag, readyDrop, rollCarry;
        private float SaveCrouch => Mathf.Max(Player.Crouch, readyDrop);
        private Vector3 saveDir, driveVelocity, launchVelocity, previousL, previousR, tipL, tipR;
        private bool Diving => save != SaveMotion.None;
        private const float FeedTime = 128 * Dt;
        private const float PushTime = 11 * Dt;
        private static float Ease(float t, float from, float to) =>
            Mathf.SmoothStep(0, 1, Mathf.InverseLerp(from, to, t));

        private void ResetDive()
        {
            if (Diving)
            {
                Player.FinishSave();
                Player.Grounded = true;
                Player.Crouch = Player.Receive = 0;
                Player.Velocity = Vector3.zero;
            }
            save = SaveMotion.None;
            saveArmed = false;
            digExtension = 0;
            saveAge = readyDrop = leanIn = 0;
        }

        // Only this setup method knows the selected drill. The low feeds have
        // the same arc, and even the shortest tip clears the tape by a ball width.
        private void BeginDive(Drill next, bool reset)
        {
            if (reset) Player.Feet = PlayerMotor.Start;
            passType = "双臂垫球";
            var r = Report;
            var landing = PlayerMotor.Start;
            switch (next)
            {
                case Drill.Lunge: landing.z += 2.10f; break;
                case Drill.Dive: landing.z += 2.70f; break;
                case Drill.RollLeft: landing += new Vector3(-2.60f, 0, -.20f); break;
                case Drill.RollRight: landing += new Vector3(2.60f, 0, -.20f); break;
                case Drill.Pancake: landing.z += 3.05f; break;
                case Drill.OutOfReach: landing.z += 4f; break;
                default: throw new ArgumentOutOfRangeException(nameof(next));
            }
            landing.y = VolleyBall.Radius;
            r.trialStart = Player.Feet;
            r.feedOrigin = new Vector3(0, 3f, .58f);
            r.feedVelocity = VolleyBall.Aim(r.feedOrigin, landing, FeedTime, false);
            r.predictedTime = FeedTime;
            r.adjustmentStart = (float)CalibrationMath.AdjustmentStart(0, r.predictedTime);
            float atArm = FeedTime - .13f;
            var intercept = r.feedOrigin + r.feedVelocity * atArm - Vector3.up * (4.905f * atArm * atArm);
            stance = new Vector3(intercept.x, 0, intercept.z - .67f);
            Ball.Launch(r.feedOrigin, r.feedVelocity, Vector3.zero, false);
        }

        internal string DiveHint()
        {
            if (Diving)
            {
                if (!saveArmed && Tracking) return "向前腾身  ·  现在点左键救球";
                return saveAge < slideAt ? Report.action : saveAge < saveEnd - .59f ?
                    (save == SaveMotion.Roll ? "后滚缓冲" : "着地缓冲") : "撑地起身";
            }
            if (Report.contacted || Ball.Landed) return "";
            float side = Report.feedVelocity.x;
            string key = side < -1 ? "A" : side > 1 ? "D" : "W";
            string command = "Shift + " + key + (Drill == Drill.Dive ? " → 空格起扑 → 左键" : " + 左键");
            if (Remaining < .39f) return "先看落点，下一球试着早点启动";
            return Remaining < .62f ? "现在扑救   " + command : "等球下降   " + command;
        }

        private void DiveInput(ref MotionInput input)
        {
            // Load the stance progressively as this low feed descends. Running
            // up to the ball still allows a normal platform without diving.
            float drop = Tracking && !Diving && Player.Grounded
                ? .52f * Ease(-Ball.Velocity.y, .2f, 5.25f)
                * Ease((stance - Player.Feet).magnitude, .22f, 1.28f) : 0;
            if (!Diving)
            {
                bool forward = input.Sprint && input.Move.y > 0 && Mathf.Abs(input.Move.x)<.73f;
                leanIn = Mathf.MoveTowards(leanIn, forward && drop>0 ?
                    Ease(Remaining,.58f,.22f)*Mathf.Clamp01(drop*3.4f) : 0, Dt*4.2f);
                readyDrop = Mathf.MoveTowards(readyDrop, Mathf.Max(drop,.74f*leanIn), Dt*3f);
                bool leap = input.JumpDown && forward;
                if (!Tracking || !Player.Grounded || !(input.Pass || leap) || !input.Sprint ||
                    input.Move.sqrMagnitude < .1f) return;
                var v = Ball.Velocity;
                var p = Ball.Position - Player.Feet;
                float left = (v.y + Mathf.Sqrt(Mathf.Max(0, v.y * v.y +
                    19.62f * (p.y - VolleyBall.Radius)))) / 9.81f;
                if (left > (Easy ? .75f : .64f) || left <= .03f) return;
                Vector3 goal = p + v * left;
                goal.y = 0;
                var direction = (input.Move.x * Player.Right + input.Move.y * Player.Forward).normalized;
                float distance = Vector3.Dot(goal, direction);
                // If a step suffices, the same chord leaves the normal pass available.
                if (distance < 1.38f || Vector3.Dot(goal.normalized, direction) < .50f) return;
                float lateral = Vector3.Dot(direction, Player.Right);
                float approach = Mathf.Max(0, Vector3.Dot(Player.Velocity, direction));
                float reach = 1.10f + Mathf.Min(.525f, left) * 3.27f + approach * .075f;
                bool side = Mathf.Abs(lateral) > .73f;
                // A low, reachable forward chase takes off horizontally on Space.
                // The player's separate dig command can arrive during flight.
                bool airborne = input.Move.y > 0 && (input.JumpDown || Player.Charging);
                // Reserve just the last palm-width of an unjumped sprawl for
                // a flat hand. Leave the maximum reach and jump chord intact.
                if (!airborne) reach -= .075f;
                saveArmed = input.Pass;
                if (saveArmed) Report.Schedule(Clock);
                digExtension = saveArmed ? 1 : 0;
                save = side ? SaveMotion.Roll : distance > reach ? SaveMotion.FlatHand :
                    airborne ? SaveMotion.Dive : SaveMotion.Lunge;
                Player.CancelCharge();
                bool near = save == SaveMotion.Lunge, flat = save == SaveMotion.FlatHand;
                Report.action = side ? "侧扑翻滚" : near ? "前扑" : flat ? "Pancake" : "鱼跃";

                // Estimate a contact point just before floor level. Pick a hand
                // and a push impulse once; later ball motion can't steer the torso.
                float lead = flat ? Dt : near ? .031f : .025f;
                float meet = Mathf.Max(.10f, left - lead);
                Vector3 across = Vector3.ProjectOnPlane(Player.Velocity, direction) * .30f;
                var contact = p + v * meet - across * meet;
                float offset = Vector3.Dot(contact, side ? Player.Forward : Vector3.Cross(Vector3.up, direction));
                saveHand = side ? (int)Mathf.Sign(lateral) : flat || Mathf.Abs(offset) > .16f ?
                    (offset < -.005f ? -1 : 1) : 0;
                saveOffset = Mathf.Clamp(offset, -.46f, .46f);
                // The single-hand scoop leads with the fingers rather than the wrist.
                float palm = saveHand == 0 ? (near ? 1.02f : 1.045f) :
                    side ? 1.175f : near ? 1.07f : 1.13f;
                // A finite push phase preserves approach speed and costs time.
                float drive = (Vector3.Dot(contact, direction) - palm - .5f * PushTime * approach) /
                    (meet - .5f * PushTime);
                float limit = side ? 3.64f + approach*.42f : (flat ? 4.86f : 4.32f) + approach*.165f;
                // Extra lead time helps preparation, but a stationary player
                // cannot keep gliding through the air indefinitely. Only real
                // approach momentum can extend this last reach.
                if (flat) limit = Mathf.Min(limit, 2.42f / (meet - .5f * PushTime) + approach * .28f);
                float speed = Mathf.Clamp(drive, Mathf.Max(.32f, approach * .44f), limit);
                rollCarry = Mathf.Min(speed, 1.44f + approach*.18f);
                launchVelocity = Player.Velocity;
                driveVelocity = direction * speed + across;
                saveDir = direction;
                saveAge = 0;
                launchCrouch = SaveCrouch;
                reachAt = Mathf.Clamp(meet, flat ? .214f : .255f, .60f);
                slideAt = reachAt + (side ? .065f : near ? .072f : flat ? .055f : .15f);
                saveEnd = slideAt + (side ? 1.48f : near ? 1.15f : flat ? 1.20f : 1.35f);
                saveDrag = side ? Mathf.Max(1.8f, speed * speed / 1.85f) : near ? 9.5f : 8.10f;
                Player.LandedSpeed = 0;
                Player.Receive = 0;
            }
            else if (save == SaveMotion.Lunge && input.JumpDown && saveAge < PushTime && !Report.contacted)
            {
                // Allow the keys to arrive in either order within the push-off.
                save = SaveMotion.Dive;
                Report.action = "鱼跃";
                slideAt = reachAt + .15f;
                saveEnd = slideAt + 1.35f;
                saveDrag = 8.10f;
            }

            // A separate mid-air click closes the platform on the way out.
            // Never delay takeoff or retime the root, and never restart a dig.
            if (input.Pass && Tracking && !saveArmed)
            {
                saveArmed = true;
                digStart = ActionTiming.Start(saveAge, reachAt, .10f, Easy);
                Report.Schedule(Clock - saveAge + digStart);
            }
            if (saveArmed && digExtension < 1)
                digExtension = Mathf.InverseLerp(digStart, Mathf.Max(digStart + .08f, reachAt), saveAge + Dt);
            readyDrop = Mathf.MoveTowards(readyDrop, 0, Dt*2.6f);
            leanIn = Mathf.MoveTowards(leanIn,0,Dt*3.2f);
            input = default;
            saveAge += Dt;
            if (saveAge >= saveEnd) { ResetDive(); return; }
            Player.LandedSpeed = 0;
            if (saveAge > slideAt)
            {
                if (saveAge - Dt <= slideAt) Player.LandedSpeed = 2.1f;
                if (save == SaveMotion.Roll)
                {
                    // Transfer the remaining push through the opposite shoulder
                    // in the original direction, fading before the feet plant.
                    float carry = 1-Ease(saveAge-reachAt,.49f,.96f);
                    var roll = saveDir*(rollCarry*carry);
                    driveVelocity = Vector3.MoveTowards(driveVelocity,roll,Mathf.Max(4,saveDrag)*Dt);
                }
                else driveVelocity = Vector3.MoveTowards(driveVelocity, Vector3.zero, saveDrag * Dt);
            }
            var velocity = Vector3.Lerp(launchVelocity, driveVelocity, Ease(saveAge - .5f * Dt, 0, PushTime));
            Player.Grounded = save != SaveMotion.Dive || saveAge < Mathf.Max(PushTime,reachAt-.21f) || saveAge > slideAt;
            // Continue lowering from the pre-loaded running pose. Resetting
            // crouch to zero here briefly straightens the legs before the dive.
            float crouch = Mathf.Lerp(launchCrouch,1,Ease(saveAge,0,.8f*reachAt));
            Player.Crouch = Mathf.Min(crouch, 1 - Ease(saveAge, saveEnd - .32f, saveEnd));
            // Reserve space for the outstretched arm, not just the root point.
            // Apply extra braking only after the reach so the feed and contact
            // tests determine the save and cannot be helped by a teleport.
            if (saveAge >= reachAt && velocity.z > 0)
            {
                float margin = Mathf.Max(0,-Player.Feet.z-1.28f);
                velocity.z = Mathf.Min(velocity.z, Mathf.Sqrt(2*saveDrag*margin));
            }
            var candidate = Player.Feet + velocity * Dt;
            candidate.x = Mathf.Clamp(candidate.x, -10.9f, 10.9f);
            candidate.z = Mathf.Clamp(candidate.z, -15.1f, -.35f);
            Player.Velocity = (candidate - Player.Feet) / Dt;
            Player.Feet = candidate;
        }

        private float Extension => Ease(saveAge, 0, reachAt) *
            (1 - Ease(saveAge, saveEnd - .436f, saveEnd));

        private void DivePose()
        {
            if (Diving)
                Body.StretchForSave(save, saveDir, Extension, saveAge - reachAt,
                    Ease(saveAge, saveEnd - .73f, saveEnd - .28f), saveHand, saveOffset,
                    Mathf.SmoothStep(0,1,digExtension));
            previousL = tipL;
            previousR = tipR;
            Body.SaveFingers(Diving && save != SaveMotion.FlatHand ? saveHand : 0, out tipL, out tipR);
        }

        private Vector3 DiveEye(Vector3 normalEye)
        {
            normalEye.y -= .32f*(SaveCrouch-Player.Crouch);
            if (!Diving) return normalEye;
            // Stable horizon and a gradual drop as the centre of gravity lowers.
            float brace = Ease(saveAge, reachAt, slideAt + .1f);
            float rise = Ease(saveAge, saveEnd - .59f, saveEnd - .12f);
            float height = (save == SaveMotion.Lunge ? .68f : .55f) - .115f * brace + .50f * rise;
            var eye = Player.Feet + saveDir * (.67f - .24f * rise) + Vector3.up * height;
            if (save == SaveMotion.Roll)
                eye += (Player.Forward * .48f - saveDir * .65f) * Ease(saveAge, slideAt, slideAt + .60f);
            return Vector3.Lerp(normalEye, eye, Extension);
        }

        private void DiveContact(Vector3 start, ArmPose now)
        {
            if (!Diving) { Contact(start, now); return; }
            if (!saveArmed) return;
            // Sweep the actual articulated arms and fingertips. The other hand
            // braces on the floor during a one-handed save, never a phantom bridge.
            for (int i = 1; i <= 5; i++)
            {
                float f = i * .2f;
                Vector3 p = Vector3.Lerp(start, Ball.Position, f);
                float gap = float.PositiveInfinity;
                string part = "";
                float Test(Vector3 a, Vector3 b, float radius, string name)
                {
                    var q = Closest(p, a, b);
                    float d = (q - p).magnitude - VolleyBall.Radius - radius;
                    if (d < gap) { gap = d; part = name; }
                    return d;
                }
                var lw = Vector3.Lerp(last.l1, now.l1, f);
                var rw = Vector3.Lerp(last.r1, now.r1, f);
                bool flat = save == SaveMotion.FlatHand;
                float leftArm = Test(Vector3.Lerp(last.l0, now.l0, f), lw, flat && saveHand < 0 ? .034f : ArmRadius, "左前臂");
                float rightArm = Test(Vector3.Lerp(last.r0, now.r0, f), rw, flat && saveHand > 0 ? .034f : ArmRadius, "右前臂");
                float leftHand = Test(lw, Vector3.Lerp(previousL, tipL, f), .033f, "左手");
                float rightHand = Test(rw, Vector3.Lerp(previousR, tipR, f), .033f, "右手");
                if (saveHand == 0 && Extension > .86f && (rw - lw).sqrMagnitude < .0225f)
                    Test(lw, rw, .044f, "双手");
                Report.closestArmGap = Mathf.Min(Report.closestArmGap, Mathf.Max(0, gap));
                if (gap > 0) continue;
                // A few millimetres of wrist stagger should not report one
                // isolated arm on a centred two-arm pass. A real hit is still
                // required before grouping the two contact surfaces.
                float stagger = saveHand == 0 && Mathf.Min(leftArm,rightArm) <= 0 ? .005f : 0;
                if (leftArm <= stagger && rightArm <= stagger) part = "双前臂";
                else if (leftHand <= 0 && rightHand <= 0) part = "双手";
                bool pancake = flat && part == (saveHand < 0 ? "左手" : "右手") && p.y < .21f;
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
                    // A flat palm backed by the floor carries a stronger upward
                    // impulse. Keep the ball's horizontal direction, not a setter aim.
                    var v = Ball.Velocity;
                    output = new Vector3(v.x * .42f, Mathf.Max(1.2f, -v.y * .794f), v.z * .42f) + drift;
                }
                else
                {
                    // One-handed side digs carry the player's lateral momentum.
                    // Turning to sprawl diagonally also limits the return crosscourt.
                    float wide = Mathf.InverseLerp(.16f, .72f, Mathf.Abs(saveDir.x));
                    var target = new Vector3(Mathf.Lerp(1f, p.x, wide), PassPlane, -1.65f) + drift;
                    output = VolleyBall.Aim(p, target, 1.04f, false) + Player.Velocity * Mathf.Lerp(.10f, .25f, wide);
                    output.x += Ball.Velocity.x * .12f;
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
            void Play(Drill drill, bool easy, Vector2 move, int press, SaveMotion expected, bool hit,
                float step = 0, float lateral = 0, int runTicks = 0, int space = -1)
            {
                t.Begin(drill, easy, 0);
                t.Player.Feet += new Vector3(lateral, 0, step);
                t.UpdateView();
                SaveMotion motion = SaveMotion.None;
                bool airborne = false;
                float lateralStart = 0;
                float previousCentre = 0;
                // The first knee belongs to the same rig side in both mirrored
                // plays, exercising both its leading and trailing paths.
                var kneeJoint = t.Body.Root.Find("Calf and knee pad");
                var previousKnee = kneeJoint.localPosition;
                for (int i = 0; i < 355; i++)
                {
                    var previousPose = t.last;
                    bool attempt = i == press;
                    bool moving = i >= press - runTicks && i <= press;
                    t.Tick(new MotionInput { Move = moving ? move : Vector2.zero, Sprint = moving, Pass = attempt,
                        JumpDown = i == space, JumpUp = space >= 0 && i == space+16 });
                    if (t.Diving)
                    {
                        motion = t.save;
                        int after = Mathf.RoundToInt((t.saveAge-t.reachAt)/Dt);
                        if (after == 0 && hit && (motion == SaveMotion.Roll || motion == SaveMotion.FlatHand))
                        {
                            var pivot = t.Body.Root.Find(t.saveHand < 0 ? "Left shoulder" : "Right shoulder");
                            var wrist = t.saveHand < 0 ? t.last.l1 : t.last.r1;
                            if (Vector3.Distance(wrist,pivot.position) < .589f)
                                throw new InvalidOperationException($"Save folded the reaching elbow during {motion}");
                            if (motion == SaveMotion.FlatHand && wrist.y > .058f)
                                throw new InvalidOperationException("Pancake hand did not settle on the court");
                            if (motion == SaveMotion.Roll && t.Body.Root.Find("Head").position.y-wrist.y < .40f)
                                throw new InvalidOperationException("Side dig hid the hand behind the head");
                        }
                        if (motion == SaveMotion.Roll)
                        {
                            var chest = t.Body.Root.Find("Raglan jersey");
                            float centre = (t.Player.Feet.x + t.Body.SaveCentre().x)*move.x;
                            if (after >= 30 && after <= 90 && centre < previousCentre)
                                throw new InvalidOperationException($"Roll reversed its centre of mass at {after}");
                            previousCentre = centre;
                            if (after >= 15 && after <= 100 &&
                                (Vector3.Distance(previousPose.l0,t.last.l0) > .12f ||
                                Vector3.Distance(previousPose.r0,t.last.r0) > .12f ||
                                Vector3.Distance(previousKnee,kneeJoint.localPosition) > .12f))
                                throw new InvalidOperationException($"Shoulder roll flipped an elbow or knee at {after}");
                            previousKnee = kneeJoint.localPosition;
                            if (after == 30)
                            {
                                lateralStart = t.Player.Feet.x;
                                if (chest.forward.y < .78f)
                                    throw new InvalidOperationException("Roll bypassed the back");
                            }
                            var bearing = t.Body.Root.Find(move.x < 0 ? "Right shoulder" : "Left shoulder");
                            if (after >= 41 && after <= 58 && Mathf.Abs(bearing.localPosition.y-.108f) > .025f)
                                throw new InvalidOperationException($"Roll lifted the loaded shoulder {after}: {bearing.localPosition}");
                            if (after >= 43 && after <= 60 && (move.x < 0 ? t.last.r1 : t.last.l1).y > .069f)
                                throw new InvalidOperationException("Free hand missed the shoulder post");
                            if (after >= 48 && after <= 72)
                            {
                                var head = t.Body.Root.Find("Head").localPosition;
                                if (chest.up.y < -.61f || chest.localPosition.y > .535f ||
                                    head.z-chest.localPosition.z < .403f || head.y < .17f ||
                                    (after == 58 && chest.right.y*move.x < .76f))
                                    throw new InvalidOperationException($"Roll loaded the head at {after}: hip={chest.localPosition}, head={head}, axis={chest.up}");
                            }
                            if (after == 90 && (t.Player.Feet.x-lateralStart)*move.x < .48f)
                                throw new InvalidOperationException("Roll lost its lateral carry");
                        }
                        if (motion == SaveMotion.Dive && after == 23 && lateral == 0)
                        {
                            var knee = t.Body.Root.Find("Calf and knee pad").localPosition;
                            var shoe = t.Body.Root.Find("Court shoe").localPosition;
                            if (Mathf.Abs(knee.x) > .21f || knee.z > -.36f || shoe.y-knee.y < .29f)
                                throw new InvalidOperationException($"Dive leg folded at hip: knee={knee} shoe={shoe}");
                        }
                        if (motion == SaveMotion.Dive && after == 56 &&
                            (t.last.l1.y > .06f || t.last.r1.y > .06f ||
                            t.last.l1.z-t.last.l0.z < .18f || t.last.r1.z-t.last.r0.z < .18f))
                            throw new InvalidOperationException("Dive did not fold the elbows behind the planted palms");
                        if (t.Extension > 0 && ((t.last.l1-t.last.l0).magnitude > .35f ||
                            (t.last.r1-t.last.r0).magnitude > .35f))
                            throw new InvalidOperationException($"Overextended save forearm {drill} frame={i}");
                    }
                    airborne |= !t.Player.Grounded;
                }
                var r = t.Report;
                float hang = r.landingTime - r.contactTime;
                if (motion != expected || r.passed != hit || t.Diving || !t.Player.Grounded ||
                    (airborne != (expected == SaveMotion.Dive)) ||
                    (hit && (r.contactTime >= FeedTime || r.outgoing.y <= 0)) ||
                    (hit && expected == SaveMotion.FlatHand && (r.bodyPart != "手背" || hang < 1.24f || hang > 1.34f)) ||
                    (hit && expected == SaveMotion.Roll && (r.bodyPart != (move.x < 0 ? "左手" : "右手")
                        || move.x * r.outgoing.x < -.1f)) ||
                    (hit && lateral != 0 && r.bodyPart != (lateral > 0 ? "左手" : "右手")) ||
                    (!hit && (r.netHits > 0 || Mathf.Abs(r.landingTime - FeedTime) > .005f)))
                    throw new InvalidOperationException($"Save {drill} {r.mode} {motion}/{expected} " +
                        $"hit={r.passed} wanted={hit} time={r.contactTime} part={r.bodyPart} gap={r.closestArmGap} " +
                        $"hang={hang} outgoing={r.outgoing} net={r.netHits} press={press}");
                var before = t.Player.Feet;
                for (int i = 0; i < 12; ++i) t.Tick(new MotionInput { Move = Vector2.down });
                if (t.Player.Feet.z >= before.z - .01f)
                    throw new InvalidOperationException("Movement did not recover after " + drill);
            }
            foreach (bool easy in new[] { true, false })
            {
                // Same key order as the recorded sprint. Space up must not turn
                // the dive into a standing jump. Leaping alone cannot play it.
                foreach (int click in new[] { 109, -1, 131 })
                {
                    t.Begin(Drill.Dive,easy,0);
                    bool inAir=false;
                    for (int i=0;i<170;i++)
                    {
                        t.Tick(new MotionInput { Sprint=i>=27, Move=i>=28 ? Vector2.up : Vector2.zero,
                            JumpDown=i==89, JumpUp=i==102, Pass=i==click });
                        if (i==89 && (!t.Diving || t.saveAge < Dt))
                            throw new InvalidOperationException("Dive takeoff delayed by dig timing");
                        if (i==109) inAir=t.save==SaveMotion.Dive && !t.Player.Grounded;
                        if (i==119 && click==109 && (t.digExtension <= 0 || t.digExtension >= 1 ||
                            Mathf.Abs(t.Report.scheduledActionTime - t.Report.clickTime) > (easy ? .1251f : .0501f)))
                            throw new InvalidOperationException($"Midair platform timing {easy} {t.digExtension}");
                    }
                    if (!inAir || t.Player.Jumps>0 || t.Report.passed!=(click==109))
                        throw new InvalidOperationException($"Dive sequence {easy} {click}: {t.Report.action}, airborne={inAir}, hit={t.Report.passed}, gap={t.Report.closestArmGap}");
                }
                Play(Drill.Lunge, easy, Vector2.up, 65, SaveMotion.Lunge, true);
                Play(Drill.Dive, easy, Vector2.up, 65, SaveMotion.Lunge, true);
                Play(Drill.Dive, easy, Vector2.up, 65, SaveMotion.Dive, true, space:65);
                Play(Drill.Dive, easy, Vector2.up, 65, SaveMotion.Dive, true, space:60);
                Play(Drill.Lunge, easy, Vector2.up, 65, SaveMotion.Dive, true, space:69);
                Play(Drill.RollLeft, easy, Vector2.left, 65, SaveMotion.Roll, true);
                Play(Drill.RollRight, easy, Vector2.right, 65, SaveMotion.Roll, true);
                Play(Drill.Pancake, easy, Vector2.up, 65, SaveMotion.FlatHand, true);
                Play(Drill.OutOfReach, easy, Vector2.up, 65, SaveMotion.FlatHand, false);
            }
            Play(Drill.Pancake, true, Vector2.up, 73, SaveMotion.FlatHand, true);
            Play(Drill.Pancake, true, Vector2.up, 90, SaveMotion.FlatHand, false);
            Play(Drill.Pancake, true, Vector2.up, 65, SaveMotion.Lunge, true, step: 1f);
            // 0.9.2 #39 was 6.4 cm inside the old sprawl limit. A slightly
            // longer approach should still produce the regular two-arm save.
            Play(Drill.Pancake, false, Vector2.up, 93, SaveMotion.FlatHand, true, runTicks:53);
            Play(Drill.Pancake, false, Vector2.up, 93, SaveMotion.Lunge, true, runTicks:56);
            Play(Drill.OutOfReach, true, Vector2.up, 47, SaveMotion.FlatHand, false);
            Play(Drill.OutOfReach, true, Vector2.up, 65, SaveMotion.FlatHand, true, runTicks: 37);
            Play(Drill.Dive, false, Vector2.up, 65, SaveMotion.Dive, true, lateral: .30f, space:65);
            Play(Drill.Lunge, false, Vector2.up, 65, SaveMotion.Lunge, true, lateral: -.30f);
            Play(Drill.Dive, false, Vector2.zero, -1, SaveMotion.None, false);
            // A normal shuffle started 230 ms after the feed used to catch
            // both lateral drills. Test the observed non-sprinting input.
            foreach (int sign in new[] { -1,1 })
            {
                t.Begin(sign < 0 ? Drill.RollLeft : Drill.RollRight, false, 0);
                for (int i=0;i<133;i++)
                    t.Tick(new MotionInput { Move = i>=27 && i<124 ? Vector2.right*sign : Vector2.zero, Pass = i==90 });
                if (t.Report.passed)
                    throw new InvalidOperationException("A routine shuffle still catches the wide roll feed.");
            }
            t.Begin(Drill.Lunge,false,0);
            for (int i=0;i<83;i++) t.Tick(default);
            if (t.SaveCrouch < .16f || t.Eye(Vector3.up*1.61f).y > 1.56f)
                throw new InvalidOperationException("Low feed did not lower stance and eye before the sprawl.");
            // Same feed a few steps closer. No dive chord or special reach should be needed.
            t.Begin(Drill.Dive, false, 0);
            t.Player.Feet = t.stance;
            t.UpdateView();
            for (int i = 0; i < 150; ++i) t.Tick(new MotionInput { Pass = i == 92 });
            if (!t.Report.passed || t.Report.action != "双臂垫球")
                throw new InvalidOperationException("Normal platform unavailable after moving into position.");
        }
    }
}
