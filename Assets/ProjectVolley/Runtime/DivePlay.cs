using System;
using UnityEngine;

namespace ProjectVolley
{
    internal enum SaveMotion { None, Lunge, Dive, Roll, FlatHand }

    public sealed partial class AthleteView
    {
        internal Vector3 PlantKnee(bool left,out float opening)
        {
            var leg = limbs[left?0:1];
            var knee = leg.calf.position;
            var ankle = leg.shoe.TransformPoint(Vector3.up*.097f);
            opening = Vector3.Angle(leg.thigh.position-knee,ankle-knee);
            return knee;
        }

        private static float SaveBlend(float time, float begin, float end) =>
            Mathf.SmoothStep(0, 1, Mathf.InverseLerp(begin, end, time));

        // Support height of an elliptical section of the uniform, in metres.
        // Ease the last few millimetres as weight passes between sections.
        private static float RollFloor(float height, Quaternion frame, Vector3 section, float forward = 0)
        {
            var up = Quaternion.Inverse(frame)*Vector3.up;
            float x = section.x*up.x, z = section.z*up.z;
            float correction = Mathf.Sqrt(x*x+z*z)-up.y*section.y-up.z*forward-height;
            return height+.5f*(correction+Mathf.Sqrt(correction*correction+.000049f));
        }

        // The hips travel with the motor. Reach, landing and the push off the
        // floor move the joints around that centre; no limb is pinned to the ball.
        internal void StretchForSave(SaveMotion motion, Vector3 direction, float weight,
            float afterReach, float rise, int hand, float offset, float playing, float toStand, bool beach=false)
        {
            if (weight <= 0) return;
            bool roll = motion == SaveMotion.Roll, airborne = motion == SaveMotion.Dive;
            bool shortReach = motion == SaveMotion.Lunge, flat = motion == SaveMotion.FlatHand;
            // Drive the trailing leg long while there is still room under the
            // pelvis. The chest can then reach ahead of the knees.
            float drive = flat && afterReach<0 ? SaveBlend(weight,.026f,.551f)*
                (1-SaveBlend(weight,.615f,.974f)) : 0;
            // A knee slide carries the body through the dig. Transfer the
            // load continuously instead of stopping at the contact pose and
            // dropping the shoulders a second time before the hands arrive.
            float land = shortReach ? SaveBlend(afterReach,-.104f,.177f) :
                SaveBlend(afterReach,-.015f,airborne ? .175f : .095f);
            float brace = SaveBlend(afterReach, .009f, airborne ? .294f : .254f);
            float tuck = roll ? SaveBlend(afterReach, .06f, .33f) : 0;
            float unfold = roll ? SaveBlend(afterReach, .51f, .83f) : 0;
            float shoulderLoad = tuck * (1-SaveBlend(afterReach,.46f,.72f));
            float retract = .019f*shoulderLoad*(1-SaveBlend(afterReach,.354f,.404f));
            float kneel = roll ? SaveBlend(afterReach,.508f,.714f) : 0;
            var heading = roll ? Quaternion.identity : Quaternion.LookRotation(root.InverseTransformDirection(direction));
            float pelvis = Mathf.Lerp(shortReach ? .33f : flat ? .195f : .315f, .168f, land);
            float pitch = Mathf.Lerp(shortReach ? 73f : flat ? 93f : 94f, 92f, land);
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
                    .491f-.034f*shoulderLoad,.022f+.024f*unfold+.042f*shoulderLoad-retract);
                float transfer = SaveBlend(afterReach,.21f,.34f)*(1-SaveBlend(afterReach,.56f,.705f));
                pelvis = Mathf.Lerp(pelvis,Mathf.Max(.15f,.108f-bearing.y),transfer);
                // Waistband, sleeves and chest take turns touching the floor.
                pelvis = RollFloor(pelvis,belt,new Vector3(.156f,.116f,.113f));
                pelvis = RollFloor(pelvis,torso,new Vector3(.219f,.458f,.136f),.003f);
                pelvis = RollFloor(pelvis,torso,new Vector3(.206f,.419f,.141f),.005f);
                // On leaving the shoulder, fold the shins under the pelvis.
                // The new base of support is a hand and a knee, never a
                // second chest landing after the roll has already finished.
                pelvis = Mathf.Lerp(pelvis,.385f,kneel);
                torso = Quaternion.Slerp(torso,supportFrame*Quaternion.Euler(76,0,0),kneel);
                belt = Quaternion.Slerp(belt,supportFrame*Quaternion.Euler(58,0,0),kneel);
                rise = Mathf.Max(rise,SaveBlend(afterReach,.677f,1.195f));
                brace = unfold;
            }
            // Without the separate dig the arms prepare to brace the fall.
            // Leave a clear gap between the palms instead of joining them.
            float openReach = (1-playing)*(1-brace);
            if (!roll) brace = Mathf.Max(brace,1-playing);

            // On a centred save the hands must separate across the court
            // faster than the chest slides forward between them. Keep the
            // calibrated platform through the actual contact window.
            bool split = hand==0 && (airborne || shortReach);
            float turnOut = split ? SaveBlend(afterReach,.009f,.029f) : 0;
            float spread = split ? Mathf.Max(brace,SaveBlend(afterReach,.009f,.121f)) : brace;
            float foldArms = split ? Mathf.Max(brace,SaveBlend(afterReach,.009f,.205f)) : brace;
            float pushUp = beach ? SaveBlend(afterReach,.91f,1.12f) : SaveBlend(afterReach,.31f,.47f);

            var neckOffset = head.localPosition - trunk.localPosition -
                trunk.localRotation * Vector3.up * .545f - head.localRotation * new Vector3(0, .189f, .018f);
            // Press the floor before drawing a foot forward. Make room under
            // the pelvis for the thigh instead of rotating it out at hip level.
            float fold = Mathf.Sin(Mathf.PI*rise);
            float liftHips = rise + .226f*fold;
            var basePoint = new Vector3(0, Mathf.Lerp(pelvis, .44f, liftHips), -.09f * rise);
            // From palms and knee to a half-kneel. Move the trunk above
            // the new base while the free foot steps up beside it.
            int leadSide=roll ? hand : 1;
            float transferToFoot=SaveBlend(toStand,.583f,.342f)*(1-SaveBlend(toStand,.336f,.055f));
            basePoint.x += leadSide*.108f*transferToFoot;
            basePoint.z += .063f*transferToFoot;
            torso = Quaternion.Slerp(torso, heading * Quaternion.Euler(59, 0, 0), rise-.095f*fold);
            belt = Quaternion.Slerp(belt, heading * Quaternion.Euler(38, 0, 0), rise);
            trunk.localPosition = hips.localPosition = Vector3.Lerp(hips.localPosition, basePoint, weight);
            // A lateral running stride can leave the pelvis turned well
            // away from the ready stance. Carry its yaw through the plant
            // before the knees follow the new direction of support.
            if (beach && afterReach<0)
                hips.localRotation=Quaternion.Slerp(Quaternion.Inverse(root.rotation)*beachPelvis,hips.localRotation,
                    SaveBlend(afterReach+meetTime,0,.205f));
            if (roll && afterReach<0)
                hips.localRotation=Quaternion.Slerp(saveBase.hips,hips.localRotation,
                    SaveBlend(afterReach+meetTime,0,.146f));
            hips.localRotation = Quaternion.Slerp(hips.localRotation, belt, weight);
            trunk.localRotation = Quaternion.Slerp(trunk.localRotation, torso, weight);
            if (drive>0)
            {
                trunk.localPosition = hips.localPosition += Vector3.up*(.156f*drive);
                trunk.localRotation *= Quaternion.Euler(13*drive,0,0);
            }

            // Rotate around the collar, including when the back faces the floor.
            // A world-up offset would detach the neck during a shoulder roll.
            var collar = trunk.localPosition + trunk.localRotation * Vector3.up * .545f;
            // While crossing the supporting shoulder keep the chin tucked
            // away from the recovering upper arm. Turning the head back to
            // the court too early pushes the jaw through the sleeve.
            float chin=roll ? SaveBlend(afterReach,.342f,.49f)*(1-SaveBlend(afterReach,.606f,.715f)) : 0;
            var look = roll ? torso * Quaternion.Euler(57*shoulderLoad, -hand*19*tuck, -hand*(9+26*shoulderLoad-18*chin)) :
                heading * Quaternion.Euler(24f - 9f * rise, 0, 0);
            if (roll)
            {
                // Lead the wrapping sleeve with a small tilt away from the
                // playing arm. Pivot at the collar and keep the neck length.
                float avoid = SaveBlend(afterReach,.062f,.130f)*(1-SaveBlend(afterReach,.178f,.274f));
                look = Quaternion.AngleAxis(hand*12*avoid,torso*Vector3.forward)*look;
            }
            look = Quaternion.Slerp(look, heading * Quaternion.Euler(22, 0, 0),
                roll ? SaveBlend(afterReach, .61f, .80f) : 0);
            head.localRotation = Quaternion.Slerp(head.localRotation, look, weight);
            head.localPosition = collar + head.localRotation * new Vector3(0, .189f, .018f) +
                neckOffset * (1-weight);
            float headClearance = .174f + .047f*shoulderLoad;
            if (roll)
            {
                // As the shoulder turns over, turn the neck along the
                // floor towards the exit. A simple upward clamp would
                // telescope the neck and bury the jaw in the near sleeve.
                var neck=head.localPosition-collar;
                var spine=trunk.localRotation*Vector3.up;
                var forward=Vector3.ProjectOnPlane(spine,Vector3.up).normalized;
                var line=Vector3.ProjectOnPlane(neck,Vector3.up);
                float turn=SaveBlend(afterReach,.396f,.555f)*(1-SaveBlend(afterReach,.60f,.734f));
                var bearing=Vector3.Lerp(line,forward*neck.magnitude,turn).normalized;
                float reserve=neck.y+collar.y-headClearance;
                float pad=.106f*SaveBlend(afterReach,.49f,.58f)*(1-SaveBlend(afterReach,.661f,.738f));
                float height=Mathf.Max(neck.y,headClearance-collar.y);
                if (pad>.0001f && Mathf.Abs(reserve)<pad)
                {
                    float u=(reserve+pad)/(2*pad);
                    height=headClearance-collar.y+pad*u*u;
                }
                float span=Mathf.Sqrt(Mathf.Max(0,neck.sqrMagnitude-height*height));
                var adjusted=Vector3.up*height+bearing*span;
                var tilt=Quaternion.FromToRotation(neck,adjusted);
                head.localRotation=tilt*head.localRotation;
                head.localPosition=collar+adjusted;
            }

            for (int i = 0; i < 2; ++i)
            {
                var limb = limbs[i];
                int side = i * 2 - 1;
                bool reaching = hand == 0 || hand == side;
                bool stepThrough = side==leadSide;
                bool joined = hand == 0;
                var restPole = limb.fore.localPosition - .5f * (limb.upper.localPosition + limb.hand.localPosition);
                float rollLoad = reaching ? 0 : shoulderLoad;
                float lift = reaching ? (flat ? .004f : .036f)-.048f*chin : .008f;
                var shoulder = MoveShoulder(limb, side, (lift-.034f*rollLoad)*weight,
                    (.022f+.024f*brace+.042f*rollLoad-(reaching ? 0 : retract))*weight, (.013f+.028f*rollLoad)*weight);
                // Turn both landing targets and the hinge planes in the same
                // frame. Blending to a world-fixed pole here flips the knee
                // of the trailing leg as the feet come back under the body.
                // As the chest slides past the planted palms the elbows fold
                // back. The hands stay under the shoulders until push-off.
                float draw = roll ? 0 : SaveBlend(afterReach,.145f,.46f);
                var support = supportFrame * new Vector3(side * (.367f-.065f*rise), .049f + .064f*openReach,
                    (roll ? .529f : .702f-.169f*draw) + .13f*openReach - .075f*rise);
                if (roll && reaching)
                {
                    // Catch the roll with the playing palm beside the head
                    // before lifting the opposite hand to face the court.
                    float reach = .553f-.175f*SaveBlend(afterReach,.512f,.66f);
                    float shift = SaveBlend(afterReach,.661f,.902f);
                    support = Vector3.Lerp(new Vector3(side*reach,.048f,.514f),support,shift);
                }
                // The little-finger edge is still below the wrist while the
                // platform opens. Settle the palm only as it rotates flat.
                if (airborne) support.y += .018f*(1-SaveBlend(afterReach,.040f,.078f));
                var wrist = support;
                var handRotation = heading;
                var shape = HandShape.Floor;
                float post = roll && !reaching ? SaveBlend(afterReach,.207f,.347f)*
                    (1-SaveBlend(afterReach,.568f,.725f)) : 0;
                float pad = roll ? (reaching ? SaveBlend(afterReach,.411f,.492f)*
                    (1-SaveBlend(afterReach,.74f,.86f)) : SaveBlend(afterReach,.281f,.343f)*
                    (1-SaveBlend(afterReach,.555f,.61f))) : turnOut*(1-pushUp);
                float clearance = roll && !reaching ? SaveBlend(afterReach,.395f,.53f)*
                    (1-SaveBlend(afterReach,.59f,.77f)) : 0;
                if (roll)
                {
                    // Keep the playing arm out through the dig. Guide the hand
                    // into the chest frame before the back turns underneath it.
                    float wrap = reaching ? SaveBlend(afterReach,.094f,.298f) :
                        SaveBlend(afterReach,.03f,.22f);
                    wrist = reaching ? new Vector3(side*1.065f,.147f,offset-.055f) :
                        shoulder + trunk.localRotation * new Vector3(side*.09f,-.275f,.43f);
                    // Move the palms out around the jersey before bracing.
                    // Passing through the shoulder collapses the elbow axis and
                    // flips the bend plane when the fingers meet the floor.
                    float open = SaveBlend(afterReach,.405f,.64f);
                    var folded = shoulder + trunk.localRotation * Vector3.Lerp(
                        new Vector3(-side*.063f, reaching ? .062f : -.09f, reaching ? .38f : .325f),
                        new Vector3(side*.216f,.104f,.21f),open);
                    wrist = Vector3.Lerp(wrist,folded,wrap);
                    // Bring the playing arm round the outside of the temple.
                    // The straight chord from dig to tuck crosses the face.
                    if (reaching)
                        wrist += new Vector3(side*.045f,.12f,.255f)*(4*wrap*(1-wrap));
                    // The free hand posts early, beside the loaded shoulder.
                    // Let the body travel past it before lifting to reorient.
                    var palm = new Vector3(hand*(.615f-1.60f*(afterReach-.34f)),.047f-.018f*pad,-.073f);
                    wrist = Vector3.Lerp(wrist,palm,post);
                    if (!reaching)
                    {
                        // Circle around the shoulder on the way to the floor.
                        wrist.x += hand*.084f*SaveBlend(afterReach,.18f,.26f)*(1-SaveBlend(afterReach,.27f,.37f));
                        // Sweep in front of the thigh as this hand unloads.
                        wrist.z += .035f*SaveBlend(afterReach,.565f,.648f)*(1-SaveBlend(afterReach,.66f,.78f));
                    }
                    // Express the open and folded wrist axes in the same
                    // torso frame, avoiding a world-space twist halfway round.
                    var start = reaching ? Quaternion.Euler(0,hand*90,-hand*149) : Quaternion.identity;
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
                // The hands open and touch down before sliding back under
                // the shoulders. A single interpolation for all three axes
                // left the forearms hanging above the floor until slide end.
                float catchFall = Mathf.Max(brace,SaveBlend(afterReach,.003f,airborne ? .049f : .105f));
                float palmDown = roll ? SaveBlend(afterReach,reaching ? .337f : .18f,reaching ? .497f : .325f) : catchFall;
                if (split)
                {
                    // The edge of the hand arrives first. Lower the wrist
                    // another few centimetres as the fingers turn flat.
                    float settle = SaveBlend(afterReach,airborne ? .030f : .050f,airborne ? .083f : .093f);
                    float floor = Mathf.Lerp(airborne ? .074f : .049f,.029f,settle);
                    support.y = Mathf.Lerp(support.y,floor,pad);
                    catchFall = Mathf.Max(brace,Mathf.Lerp(catchFall,
                        SaveBlend(afterReach,.003f,airborne ? .040f : .090f),turnOut));
                    if (shortReach) palmDown = Mathf.Max(brace,Mathf.Lerp(palmDown,
                        SaveBlend(afterReach,.003f,.087f),turnOut));
                }
                handRotation = Quaternion.Slerp(handRotation, heading, palmDown);
                if (split && pad>0)
                {
                    float flatPalm = SaveBlend(afterReach,airborne ? .036f : .061f,airborne ? .101f : .107f);
                    float inward = flatPalm*(1-SaveBlend(afterReach,.125f,.31f));
                    handRotation *= Quaternion.Euler((6*flatPalm-3)*pad*palmDown,-side*19*inward,0);
                }
                float outside = roll && reaching ? SaveBlend(afterReach,.711f,.810f)*
                    (1-SaveBlend(afterReach,.857f,.970f)) : 0;
                if (roll && reaching)
                {
                    // Align the incoming palm with the forearm during the
                    // handoff. Keeping the fingers aimed at the net twists
                    // the wrist as the shoulder travels across it.
                    float face = SaveBlend(afterReach,.355f,.483f)*(1-SaveBlend(afterReach,.51f,.715f));
                    handRotation = Quaternion.Euler(2*pad,hand*(50*face-18*outside),0)*handRotation;
                    support.y = Mathf.Lerp(support.y,.029f,pad);
                }
                if (roll && !reaching)
                {
                    // The supporting arm points across the court. Post the
                    // palm along it, then turn the fingers after unloading.
                    float align = 102*SaveBlend(afterReach,.126f,.337f)+258*SaveBlend(afterReach,.564f,.856f);
                    handRotation = Quaternion.Euler(3*post,hand*align,0)*handRotation;
                }
                float plant = roll ? (reaching ? SaveBlend(afterReach,.342f,.518f) :
                    SaveBlend(afterReach,.68f,.86f)) : foldArms;
                var handTarget = Vector3.Lerp(wrist,support,plant);
                if (split) handTarget += heading*Vector3.right*
                    (Vector3.Dot(support-wrist,heading*Vector3.right)*(spread-foldArms));
                if (!roll) handTarget.y = Mathf.Lerp(wrist.y,support.y,catchFall);
                wrist = Vector3.Lerp(limb.hand.localPosition, handTarget, weight);
                if (roll) wrist=PostPalm(afterReach,reaching,wrist,handRotation);
                if (beach) wrist=PlantBeachHand(i,wrist,afterReach,rise,stepThrough);
                // The leading leg steps through first. Transfer support to the
                // other palm and sweep this forearm outside the incoming knee.
                float stepClear = stepThrough ? SaveBlend(rise,.42f,.81f)*SaveBlend(weight,.07f,.47f) : 0;
                wrist += heading*new Vector3(side*.162f,.114f,.125f)*stepClear;
                if (roll && !stepThrough)
                {
                    // The other knee follows as the back foot comes up.
                    // Release this palm first, then clear the kneepad on
                    // the way from the half-kneel to the ready stance.
                    float follow = SaveBlend(afterReach,1.141f,1.261f)*(1-SaveBlend(afterReach,1.298f,1.433f));
                    wrist += heading*new Vector3(side*.071f,0,.030f)*follow;
                }
                // Sweep outside the leading knee on the way down, before
                // joining the wrists for the dig.
                float kneeClear = shortReach && afterReach < 0 ?
                    SaveBlend(weight,0,.076f)*(1-SaveBlend(weight,.28f,.66f)) : 0;
                wrist += heading*new Vector3(side*.078f,0,.024f)*kneeClear;
                // On a long low reach the stepping knee rises under the
                // playing hand. Open the forearm to the outside, then
                // extend ahead of the knee before presenting a flat palm.
                // Late stabs have no time for a wide preparatory sweep.
                float sweepArm=0;
                if (flat && reaching && afterReach<0)
                {
                    float phase=1+afterReach/meetTime;
                    sweepArm=SaveBlend(meetTime,.259f,.422f)*SaveBlend(phase,0,.211f)*
                        (1-SaveBlend(phase,.389f,.638f));
                    wrist+=heading*Vector3.right*(side*.182f*sweepArm);
                }
                float reachLimit = .627f;
                if (flat && reaching)
                {
                    // Let the weight of the chest fold the arm progressively.
                    // A hard limit just shy of full length leaves the elbow
                    // almost straight, then flings it sideways as the chest
                    // passes the planted hand.
                    float remaining=.622f-Vector3.Distance(shoulder,wrist);
                    float range=.622f-.5f*(remaining+Mathf.Sqrt(remaining*remaining+.00077f));
                    reachLimit=Mathf.Max(.02f,range);
                }
                if (roll && !reaching)
                {
                    // Leave a little bend in the unloading elbow. Near full
                    // extension even a millimetre of wrist travel can snap
                    // the hinge straight and reverse its velocity.
                    float span = (wrist-shoulder).magnitude;
                    float handoff = SaveBlend(afterReach,.445f,.512f)*(1-SaveBlend(afterReach,.65f,.714f));
                    float gap = .622f-span;
                    float eased = .622f-.5f*(gap+Mathf.Sqrt(gap*gap+.0009f));
                    reachLimit = Mathf.Lerp(Mathf.Min(span,reachLimit),Mathf.Max(0,eased),handoff);
                }
                wrist = shoulder + Vector3.ClampMagnitude(wrist - shoulder, reachLimit);
                float wristFloor = .045f-.016f*pad;
                wrist.y = Mathf.Max(wristFloor, wrist.y);
                if (roll)
                {
                    float hover = reaching ? 0 : SaveBlend(afterReach,.36f,.51f)*(1-SaveBlend(afterReach,.746f,.889f));
                    // Lift the whole palm, including extended fingers, before
                    // rotating from the lateral post to the push-up position.
                    float sweep = reaching ? 0 : SaveBlend(afterReach,.575f,.695f)*(1-SaveBlend(afterReach,.771f,.87f));
                    wrist.y = Mathf.Max(wrist.y,wristFloor+.087f*hover*(1-post)+.062f*sweep);
                    wrist.y = Mathf.Max(wrist.y,.025f-.007f*pad - .16f*(handRotation*Vector3.forward).y);
                    // Ease the thumb pad off the floor as the elbows extend
                    // and the feet take over the weight of the torso.
                    wrist.y += .0075f*SaveBlend(afterReach,.985f,1.085f)*
                        (1-SaveBlend(afterReach,1.16f,1.25f));
                }
                var pole = supportFrame * new Vector3(side, .24f, -.48f*(roll ? 1 : foldArms));
                if (roll)
                {
                    pole = trunk.localRotation * Vector3.Lerp(new Vector3(side,-.46f,.16f),
                        new Vector3(side*.34f,-1,-.055f),SaveBlend(afterReach,.44f,.70f));
                    // Guide the free elbow over the planted shoulder as the
                    // hand passes outwards, clear of the forearm axis.
                    if (reaching)
                    {
                        pole += Vector3.forward*(.57f*SaveBlend(afterReach,.081f,.15f)*
                            (1-SaveBlend(afterReach,.185f,.30f)));
                        // The knee passes the posted hand twice. Bring the
                        // forearm forward on the first pass, then open the
                        // elbow outside the thigh as it folds underneath.
                        float pass = SaveBlend(afterReach,.555f,.609f)*(1-SaveBlend(afterReach,.635f,.741f));
                        if (pass+outside>0)
                        {
                            pole = Vector3.ProjectOnPlane(pole,wrist-shoulder).normalized +
                                Vector3.forward*(.16f*pass)+Vector3.right*(side*.76f*outside);
                        }
                    }
                    else
                    {
                        pole += Vector3.up*(1.35f*SaveBlend(afterReach,.42f,.525f)*
                            (1-SaveBlend(afterReach,.577f,.775f)));
                        pole = Vector3.Lerp(pole,new Vector3(side*.65f,.62f,-.68f),post);
                    }
                }
                else
                {
                    float cushion = SaveBlend(afterReach,.01f,.092f)*(1-SaveBlend(afterReach,.145f,.27f));
                    pole.y -= (split ? .13f : .41f)*cushion;
                    pole = Vector3.Lerp(pole,heading*new Vector3(side*.34f,.055f,-1f),draw);
                }
                // The shoulder and wrist have already followed the body blend.
                // Blend only the bend direction, then solve the elbow once.
                // Blending elbow positions a second time left it behind on recovery.
                if (weight < 1f) pole = Vector3.Lerp(restPole.normalized, pole.normalized, weight);
                pole += heading*Vector3.right*(side*(.17f*kneeClear+.29f*sweepArm));
                if (stepClear > 0)
                    pole = Vector3.Lerp(pole.normalized,heading*new Vector3(side,0,.16f),stepClear);
                if (beach && rise>0)
                {
                    // Unload the hands into the turning chest frame. The
                    // old support direction can be nearly opposite the new
                    // stance, leaving no definite elbow plane in between.
                    float release=SaveBlend(afterReach,.96f,1.26f)*SaveBlend(afterReach,1.56f,1.39f);
                    pole=Vector3.Lerp(pole,trunk.localRotation*new Vector3(side,-.21f,-.48f),release);
                }
                if (roll && reaching && afterReach < 0)
                    pole += Vector3.down*(.32f*SaveBlend(weight,.12f,.60f)*(1-SaveBlend(weight,.82f,.99f)));
                var elbow = SaveJoint(shoulder, wrist, pole, .314f, .061f);
                PlaceArm(limb, shoulder, elbow, wrist);
                limb.hand.localPosition = wrist;
                limb.hand.localRotation = Quaternion.Slerp(limb.hand.localRotation,handRotation,weight);
                limb.grip.Pose(shape,weight);
                if (flat && reaching)
                {
                    // Lay the fingertips down ahead of the wrist. A level
                    // hand leaves a gap beneath them and lets a late hand
                    // tunnel into the underside of the ball as it lands.
                    float down=weight*SaveBlend(afterReach,-.152f,-.047f)*
                        (1-SaveBlend(afterReach,.012f,.114f));
                    var current=limb.hand.localRotation;
                    var forward=current*Vector3.forward;
                    float angle=Mathf.Asin(Mathf.Clamp(forward.y,-1,1));
                    // Unload the outer fingers as the palm turns and takes
                    // the support. Their pads should skim the floor.
                    float fingerHeight=.014f+.005f*SaveBlend(afterReach,-.013f,.017f);
                    float slope=Mathf.Asin(Mathf.Clamp((wrist.y-fingerHeight)/.181f,0,.25f));
                    limb.hand.localRotation=Quaternion.AngleAxis(
                        Mathf.Clamp((angle+slope)*Mathf.Rad2Deg,0,15)*down,
                        Vector3.Cross(Vector3.up,forward))*current;
                    limb.grip.BraceThumb(down);
                }
                if (shape != HandShape.Floor && palmDown > 0) limb.grip.Pose(HandShape.Floor,palmDown*weight);
                if (pad>0) limb.grip.BraceThumb(pad*palmDown*weight);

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
                float point = Mathf.Lerp(76f, stepThrough ? 0 : 52, rise);
                // Keep the toe underneath the trailing shin until the knee
                // comes off the floor. The heel can settle after the step.
                if (stepThrough) point += 34*SaveBlend(rise,.026f,.49f)*(1-SaveBlend(rise,.58f,.90f));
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
                    foot = Vector3.Lerp(foot, supportFrame * new Vector3(side * .218f, .214f, -.463f), legOpen);
                    // Keep the outside shin clear while the hip crosses the
                    // support side. Let it rotate before loading that knee.
                    if (!reaching)
                        foot.y += .177f*SaveBlend(afterReach,.39f,.50f)*(1-SaveBlend(afterReach,.56f,.70f));
                    point *= unfold;
                }
                var planted = heading * new Vector3(side * .23f, stepThrough ? .097f : .215f, stepThrough ? .115f : -.45f);
                foot = Vector3.Lerp(foot, planted, rise-.092f*fold);
                if (stepThrough) foot += heading*Vector3.right*(side*.10f*fold);
                if (roll && afterReach>.548f)
                {
                    // Step out of the roll onto the lead leg. Let the other
                    // shin lie back along the floor. Planting both ankles
                    // level forces the knees to open sideways under the hip.
                    float exit=stepThrough ? SaveBlend(afterReach,.582f,.711f)*
                        (1-SaveBlend(afterReach,.842f,1.108f)) :
                        SaveBlend(afterReach,.556f,.724f)*(1-SaveBlend(afterReach,.896f,1.248f));
                    var under=hip+new Vector3(side*(stepThrough?.179f:.07f),0,
                        stepThrough?-.126f:-.691f);
                    under.y=foot.y;
                    foot=Vector3.Lerp(foot,under,exit);
                }
                var shoe = Quaternion.Slerp(limb.shoe.localRotation,
                    heading * Quaternion.Euler(point, side * 10f, 0), launch);
                var restFoot = limb.shoe.localPosition + limb.shoe.localRotation * Vector3.up * .097f;
                foot = Vector3.Lerp(restFoot, foot, launch);
                if (flat && afterReach<0)
                {
                    float push = leadLeg ? SaveBlend(weight,.432f,.855f) : SaveBlend(weight,.172f,.62f);
                    var forward = heading*Vector3.forward;
                    float height = Mathf.Max(0,hip.y-.212f);
                    float span = Mathf.Sqrt(Mathf.Max(.001f,.834f*.834f-height*height));
                    float trail = Mathf.Lerp(span,.795f,SaveBlend(weight,.817f,.988f));
                    foot -= forward*((Vector3.Dot(foot,forward)+trail)*push);
                }
                foot = hip + Vector3.ClampMagnitude(foot - hip, .853f);
                var sole = foot - shoe * Vector3.up * .097f;
                float minY = Mathf.Max(0, -(shoe * Vector3.forward).y * .198f);
                if (roll)
                {
                    // Leave room for the toe as the shin swings underneath.
                    // Establish ankle height before solving the knee.
                    float through = SaveBlend(afterReach,.426f,.551f)*(1-SaveBlend(afterReach,.66f,.756f));
                    minY = Mathf.Max(minY,.214f*through-(shoe*Vector3.up).y*.097f);
                    // Carry the descending heel around the folded knee.
                    // Enter the clearance arc before the low point so a
                    // falling ankle never bounces off an invisible stop.
                    float arc=.119f*SaveBlend(afterReach,.437f,.526f)*(1-SaveBlend(afterReach,.611f,.712f));
                    if (arc>.0001f && sole.y<minY+arc)
                    {
                        float ease=Mathf.Clamp01((sole.y-minY+arc)/(2*arc));
                        sole.y=minY+arc*ease*ease;
                    }
                }
                sole.y = Mathf.Max(sole.y, minY);
                if (!roll)
                {
                    // Keep a toe down through the push. The short sprawl
                    // transfers its weight from that foot to the bent knee.
                    float push = afterReach < 0 ? SaveBlend(weight,0,.22f) : launch;
                    if (airborne)
                        push *= 1-SaveBlend(afterReach,leadLeg ? -.214f : -.278f,leadLeg ? -.102f : -.161f);
                    sole.y = Mathf.Lerp(sole.y,minY,push);
                }
                if (stepThrough)
                    sole.y += .024f*SaveBlend(rise,.27f,.54f)*(1-SaveBlend(rise,.58f,.87f));
                // Finish each real step independently. A blend to a widening
                // squat otherwise skates both soles while the trunk rises.
                float place=stepThrough ? SaveBlend(toStand,.475f,.344f) : SaveBlend(toStand,.408f,.205f);
                if (place>0)
                {
                    var settled=Quaternion.Euler(0,side*9,0);
                    shoe=Quaternion.Slerp(shoe,settled,place);
                    sole=Vector3.Lerp(sole,new Vector3(.192f*side,0,.042f*side),place);
                    float clear=(stepThrough?.034f:.057f)*Mathf.Sin(Mathf.PI*place);
                    sole.y=Mathf.Max(sole.y,SoleHeight(i,shoe)+clear);
                    if (beach)
                    {
                        // The first step out of a beach save can already be
                        // in swing. Transfer each ankle to its current stride
                        // after its own plant, while the other leg bears load.
                        float release=SaveBlend(toStand,stepThrough?.29f:.205f,.023f);
                        var ankle=limb.calf.localPosition+limb.calf.localRotation*Vector3.up*limb.calf.localScale.y;
                        var centre=Vector3.Lerp(sole+shoe*Vector3.up*.097f,ankle,release);
                        shoe=Quaternion.Slerp(shoe,limb.shoe.localRotation,release);
                        sole=centre-shoe*Vector3.up*.097f;
                        sole.y=Mathf.Max(sole.y,SoleHeight(i,shoe));
                    }
                }
                float load = PushShoe(i,afterReach,roll,ref sole,ref shoe);
                limb.shoe.localPosition = sole;
                limb.shoe.localRotation = shoe;
                foot = sole + shoe * Vector3.up * .097f;
                if ((shortReach || flat) && afterReach<.018f)
                {
                    GuideShin(i,hip,afterReach,heading,ref foot);
                    limb.shoe.localPosition=foot-shoe*Vector3.up*.097f;
                }
                if (load>0)
                {
                    var limit=hip+Vector3.ClampMagnitude(foot-hip,.853f);
                    limb.shoe.localPosition+=limit-foot;
                    foot=limit;
                }
                // Solve the leg once about the already blended ankle. Blending
                // the knee again changes the lengths of both bones during push-off.
                var lateral = supportFrame*Vector3.right;
                float splay = airborne ? Mathf.Lerp(.28f,.055f,launch*(1-rise)) : .29f;
                // Sweep the planting knee around the ankle during the deep
                // fold. Otherwise the projected knee pole passes very close
                // to the floor limit and the knee snaps inward in one tick.
                if (stepThrough) splay += .57f*fold;
                var bend = Vector3.Cross(foot-hip,lateral).normalized + lateral*(side*splay);
                if (roll) bend = Vector3.Lerp(hips.localRotation * new Vector3(.2f * side, 0, 1),bend,unfold);
                bend.x += side*.36f*clearance;
                var restBend = limb.calf.localPosition - .5f*(limb.thigh.localPosition + restFoot);
                bend = Vector3.Lerp(restBend.normalized,bend,Mathf.Max(launch,weight));
                if (load>0)
                {
                    var previous=root.InverseTransformDirection(saveFeet[i].kneeBend);
                    bend=Vector3.Slerp(previous,bend,SaveBlend(afterReach+meetTime,0,.178f));
                }
                // The inside knee carries the turn while the outside leg
                // swings under the hip. Let the latter land after it turns.
                float swing = roll && reaching ? SaveBlend(afterReach,.536f,.639f)*
                    (1-SaveBlend(afterReach,.678f,.804f)) : 0;
                float kneeHeight = .092f+.093f*swing;
                // The free arc raises the pelvis above this provisional
                // pose. Settle the knees on the sand after balancing it.
                var knee = SaveJoint(hip, foot, bend, .427f,
                    beach && afterReach<.018f ? -1 : kneeHeight,.068f);
                if (roll)
                {
                    // Once unloaded the shoe follows the bent knee around
                    // the roll, pivoting at the ankle. A world-upright shoe
                    // turns the sole through the shin at the top of the arc.
                    float free = SaveBlend(afterReach,-.165f,-.017f)*(1-SaveBlend(afterReach,.52f,.817f));
                    free *= 1-load;
                    var shinUp = (knee-foot).normalized;
                    var toes = Vector3.ProjectOnPlane(knee-hip,shinUp);
                    if (free>0 && toes.sqrMagnitude>1e-6f)
                    {
                        var relaxed = Quaternion.LookRotation(toes,shinUp)*Quaternion.Euler(12,0,0);
                        shoe = Quaternion.Slerp(shoe,relaxed,free);
                        // The low edge changes as the shoe banks. Re-solve
                        // the knee at the supported ankle rather than moving
                        // the shoe mesh independently of the shin.
                        float supportY = SoleHeight(i,shoe)+(shoe*Vector3.up).y*.097f;
                        const float cushion = .012f;
                        if (foot.y<supportY+cushion)
                        {
                            float t = Mathf.Clamp01((foot.y-supportY+cushion)/(2*cushion));
                            foot.y = supportY+cushion*t*t;
                            knee = SaveJoint(hip,foot,bend,.427f,kneeHeight,.068f);
                        }
                        limb.shoe.localRotation = shoe;
                        limb.shoe.localPosition = foot-shoe*Vector3.up*.097f;
                    }
                }
                Segment(limb.thigh, hip, knee);
                Segment(limb.calf, knee, foot);
            }
            if(!beach) SaveBalance(motion,afterReach,heading,hand);
        }

        // Begin with the last measured vertical velocity. Even a completely
        // unloaded leg cannot make the centre fall faster than free flight.
        private const float DiveBrace=.060f,DiveCatch=.304f;
        private float beachLoad,beachContact,beachMid;
        private Vector3 beachSteer;
        private Quaternion beachPelvis;
        internal float BeachDiveLead()
        {
            float v=chaseVelocity.y;
            float drop=Mathf.Max(0,BodyCentre().y-DiveCatch);
            return Mathf.Max(.324f,(v+Mathf.Sqrt(v*v+19.62f*drop))/9.81f-DiveBrace+.021f);
        }

        private void PlanBeachSupport(Vector3 line,float lead)
        {
            // Leave time to load the incoming foot in a long running
            // stride, even if the other foot has already rolled clear.
            int last=saveFeet[0].leave-saveFeet[0].down>saveFeet[1].leave-saveFeet[1].down ? 0 : 1;
            var contact=saveFeet[last];
            if(contact.leave<contact.down+.074f)
            {
                contact.leave=contact.down+.074f;
                contact.unload=Mathf.Clamp(lead-contact.leave+.021f,.124f,.237f);
                saveFeet[last]=contact;
            }
            // A running player may still be between strides. Integrate
            // only the intervals where a foot is actually on the sand.
            float beachDown=lead;
            foreach(var leg in saveFeet)
                if(leg.down<leg.leave) beachDown=Mathf.Min(beachDown,leg.down);
            float beachPush=Mathf.Max(saveFeet[0].leave,saveFeet[1].leave);
            float total=lead+DiveBrace;
            float drop=saveCentre.y+departSpeed*total-4.905f*total*total-DiveCatch;
            float lift=BeachLift(total,out beachContact,out float moment);
            beachLoad=Mathf.Max(0,-drop/lift);

            // Use the same support intervals to redirect the entry stride.
            // A force proportional to (midpoint - time) has zero net impulse
            // but changes the launch position. Bound it on a short plant.
            beachMid=total-lift/beachContact;
            var reach=.143f*line-BeachMatch.Flat(saveCentre+chaseVelocity*beachMid);
            float duration=beachPush-beachDown;
            beachSteer=Vector3.ClampMagnitude(reach,1.75f*duration*duration)/
                Mathf.Max(.00001f,beachMid*lift-moment);
        }

        internal bool BeachDiveSupport(float time)
        {
            float t=time+meetTime;
            foreach(var leg in saveFeet)
                if(t>=leg.down && t<=leg.leave) return true;
            return false;
        }

        // Integrals of (time - s) and s * (time - s) over each contact.
        // Between feet and after toe-off both are linear in time.
        private float BeachLift(float time,out float impulse,out float moment)
        {
            float lift=0;
            impulse=moment=0;
            foreach(var leg in saveFeet)
            {
                float support=Mathf.Max(0,Mathf.Min(time,leg.leave)-leg.down);
                float mid=leg.down+.5f*support;
                lift+=support*(time-mid);
                moment+=support*(mid*(time-mid)-support*support/12);
                impulse+=support;
            }
            return lift;
        }

        internal void BalanceBeachDive(float time)
        {
            if(time>.254f)
            {
                AlignBeachAnkles(true,time);
                return;
            }
            float age=meetTime+time;
            float t=Mathf.Min(age,meetTime+DiveBrace);
            float lift=BeachLift(t,out float load,out float moment);
            float height=saveCentre.y+departSpeed*t-4.905f*t*t+beachLoad*lift;
            if(time>DiveBrace)
            {
                // The palms contact first. Keep the incoming speed and let
                // the elbows flex as the chest and thighs load the sand.
                float incoming=9.81f*t-departSpeed-beachLoad*load;
                const float settled=.19f;
                float absorb=2*(height-settled)/Mathf.Max(.1f,incoming);
                float remaining=1-Mathf.Clamp01((time-DiveBrace)/absorb);
                height=settled+(height-settled)*remaining*remaining;
            }

            // Steer through the last step only. Once the feet have cleared
            // the sand the motor carries the mass, not an animated lean.
            var offset=saveCentre+chaseVelocity*(t-lift/beachContact)+beachSteer*(beachMid*lift-moment);
            offset.y=height;
            var goal=Vector3.Lerp(root.InverseTransformDirection(offset),BodyCentre(),Ramp(time,.135f,.254f));
            for(int j=0;j<6;j++)
            {
                if(j==2)AlignBeachAnkles(true,time);
                var delta=goal-BodyCentre();
                if(j>=2 && delta.sqrMagnitude<1e-10f)break;
                MoveSaveMass(time,delta);
            }
            if(time<.20f)
            {
                var centre=BodyCentre();
                for(int i=0;i<2;i++)FinishDiveArm(i,time);
                // While airborne, extending one arm redistributes the mass
                // without injecting a new impulse into its trajectory.
                var correction=centre-BodyCentre();
                float free=Ramp(age,beachContact-.04f,beachContact)*Ramp(time,DiveBrace+.06f,DiveBrace);
                if(free>0)TranslatePose(correction*free,false);
            }
        }

        private void FinishDiveArm(int i,float time)
        {
            // The last centimetres of a save are a rotation at the elbow,
            // not a linear extension of the two bones. Carry last tick's
            // flexion and hinge across the straight-arm singularity.
            var previous=nextFrame.spans[i];
            if(previous.sqrMagnitude<.03f)return;
            var limb=limbs[i];
            var shoulder=limb.upper.localPosition;
            var wrist=limb.hand.localPosition;
            var axis=wrist-shoulder;
            float length=axis.magnitude;
            float prior=Vector3.Angle(nextFrame.forearms[i],previous);
            float want=Mathf.Acos(Mathf.Clamp01(length/.628f))*Mathf.Rad2Deg;
            float free=Ramp(time,.20f,.129f);
            const float maxRate=540*TrainingTrial.Dt;
            float delta=Mathf.Max(want,3f)-prior;
            float target=prior+maxRate*(float)System.Math.Tanh(delta/maxRate);
            float bend=Mathf.Lerp(want,target,free);
            var pole=limb.fore.localPosition-(shoulder+wrist)*.5f;
            // As a nearly straight dive arm starts to accept weight, bend
            // to the outside of the ribs. The extended forearm alone has
            // no reliable side and can point to the opposite floor tangent.
            float brace=Ramp(time,-.078f,.017f)*Ramp(time,.146f,.067f);
            if(brace>0)
            {
                var guide=Vector3.ProjectOnPlane(new Vector3(i*2-1,.21f,-.37f),axis).normalized;
                float open=brace*Ramp(want,37,8);
                pole=Vector3.Slerp(pole.normalized,guide,open)*Mathf.Max(pole.magnitude,.05f*open);
            }
            var carry=Quaternion.FromToRotation(previous,axis)*
                Vector3.ProjectOnPlane(-nextFrame.forearms[i],previous).normalized;
            float certainty=Ramp(pole.magnitude,.008f,.047f);
            if(carry.sqrMagnitude>.5f)
            {
                float room=.135f*certainty+.28f*brace*Ramp(prior,16,3);
                float travel=Vector3.Angle(carry,pole)*Mathf.Deg2Rad;
                if(travel>.0001f)
                {
                    float turn=Mathf.Max(.001f,room);
                    var aimed=Vector3.RotateTowards(carry,pole.normalized,
                        turn*(float)System.Math.Tanh(travel/turn),0);
                    pole=Vector3.Slerp(pole.normalized,aimed,free);
                }
            }
            if(pole.sqrMagnitude<.01f)pole=Vector3.Cross(axis.normalized,nextFrame.elbows[i]);
            float span=.628f*Mathf.Cos(bend*Mathf.Deg2Rad);
            float excess=length-span;
            float slide=.017f*(float)System.Math.Tanh(.54f*excess/.017f);
            var direction=axis.normalized;
            shoulder+=direction*slide;
            wrist=shoulder+direction*span;
            var elbow=SaveJoint(shoulder,wrist,pole,.314f,.061f,.012f);
            limb.shoulder.localPosition=shoulder;
            PlaceArm(limb,shoulder,elbow,wrist);
            limb.hand.localPosition=wrist;
        }

        // Post after the slide. The palm on the stepping side clears the
        // knee first, the other stays planted while the chest lifts.
        private Vector3 PlantBeachHand(int i,Vector3 wrist,float time,float rise,bool lead)
        {
            if(time<.66f) return wrist;
            int bit=1<<i;
            if((posted&bit)==0)
            {
                floorPalm[i]=root.TransformPoint(wrist);
                posted|=bit;
            }
            var mark=root.InverseTransformPoint(floorPalm[i]);
            return Vector3.Lerp(mark,wrist,Ramp(rise,lead ? .34f : .53f,lead ? .64f : .85f));
        }

        // A turning hip can drag a trailing shin through the stepping leg.
        // Keep both links in the outside half-plane of the moving pelvis.
        // The knee still lies on the circle set by both bone lengths.
        private Vector3 BeachLegSpace(Vector3 hip,Vector3 ankle,Vector3 knee,Vector3 outward,float lane)
        {
            var axis=ankle-hip;
            var centre=(ankle+hip)*.5f;
            var lateral=Vector3.ProjectOnPlane(outward,axis);
            float need=.088f+.5f*lane-Vector3.Dot(centre-hips.localPosition,outward);
            if(lateral.sqrMagnitude<.0001f || Vector3.Dot(knee-centre,lateral)>=need) return knee;
            float r2=Mathf.Max(0,.427f*.427f-axis.sqrMagnitude*.25f);
            float x=Mathf.Clamp(need/lateral.magnitude,-Mathf.Sqrt(r2),Mathf.Sqrt(r2));
            var tangent=Vector3.Cross(lateral,axis).normalized;
            var side=tangent*Mathf.Sign(Vector3.Dot(knee-centre,tangent));
            return centre+lateral.normalized*x+side*Mathf.Sqrt(Mathf.Max(0,r2-x*x));
        }

        private Vector3 SeparateBeachLeg(int i,Vector3 hip,ref Vector3 ankle,Vector3 knee,Quaternion turn,float recover)
        {
            var leg=limbs[i];
            var outward=(2*i-1)*BeachMatch.Flat(hips.localRotation*Vector3.right).normalized;
            float gap=Vector3.Dot(ankle-hips.localPosition,outward);
            // During a crossover the trailing foot can be the one
            // pushing. The other leg must stay on its own side of the
            // planted ankle, even as the hips move across that footprint.
            float elapsed=recover+meetTime;
            int pivotSide=saveFeet[1].down<saveFeet[0].down ? 1 : 0;
            var support=saveFeet[pivotSide];
            float share=Ramp(elapsed,support.leave+.10f,support.leave*.77f);
            float lane=0;
            if(share>0 && support.down<support.leave)
            {
                var centre=root.InverseTransformPoint(support.origin+support.orientation*Vector3.up*.097f);
                float sign=i==pivotSide ? 1 : -1;
                float cross=sign*Vector3.Dot(centre-hips.localPosition,outward)-.081f;
                float inset=Ramp(cross,-.01f,-.21f)*(i==pivotSide ? .017f : .091f);
                lane=share*sign*Mathf.Min(0,cross-inset);
                gap-=lane;
            }
            float spread=Ramp(elapsed,0,.071f);
            if(gap<.083f)
            {
                var bend=knee-.5f*(hip+ankle);
                ankle=hip+Vector3.ClampMagnitude(ankle+outward*((.083f-gap)*spread)-hip,.853f);
                leg.shoe.localPosition=ankle-turn*Vector3.up*.097f;
                knee=SaveJoint(hip,ankle,bend,.427f,.092f,.012f);
            }
            var foot=saveFeet[i];
            float since=meetTime+recover;
            if(foot.down<foot.leave && since<foot.leave+.093f)
            {
                float down=Ramp(since,foot.down-.046f,foot.down)*Ramp(since,foot.leave+.093f,foot.leave);
                var pivot=turn*Vector3.up*.097f;
                float floor=SoleHeight(i,turn)+pivot.y;
                if(down>0 && ankle.y>floor)
                {
                    var pole=knee-.5f*(hip+ankle);
                    float height=Mathf.Lerp(ankle.y,floor,down)-hip.y;
                    float length=Mathf.Sqrt(Mathf.Max(0,.842f*.842f-height*height));
                    ankle=hip+Vector3.up*height+Vector3.ClampMagnitude(BeachMatch.Flat(ankle-hip),length);
                    leg.shoe.localPosition=ankle-pivot;
                    knee=SaveJoint(hip,ankle,pole,.427f,.092f,.012f);
                }
            }
            // A reversing stride can bring the ankle almost up to the
            // hip. Trail the heel lower until it has cleared the pelvis.
            if(recover<0)
            {
                float close=.57f-(ankle-hip).magnitude;
                if(close>0 && since>.009f)
                {
                    var pivot=turn*Vector3.up*.097f;
                    float room=Mathf.Max(0,ankle.y-pivot.y-SoleHeight(i,turn)-.037f);
                    float lower=.72f*close*close/(close+.068f)*Ramp(since,.009f,.137f)*Ramp(recover,0,-.065f);
                    var bend=knee-.5f*(hip+ankle);
                    ankle.y-=room*lower/Mathf.Sqrt(.0001f+room*room+lower*lower);
                    leg.shoe.localPosition=ankle-pivot;
                    knee=SaveJoint(hip,ankle,bend,.427f,.092f,.012f);
                }
            }
            knee=BeachDiveKnee(i,hip,ankle,knee);
            var clear=BeachLegSpace(hip,ankle,knee,outward,lane);
            if(clear!=knee)
            {
                var mid=.5f*(hip+ankle);
                knee=mid+Vector3.Slerp(knee-mid,clear-mid,spread);
            }
            return knee;
        }

        private void TranslatePose(Vector3 offset, bool keepHands)
        {
            hips.localPosition += offset;
            trunk.localPosition += offset;
            head.localPosition += offset;
            neckBone.localPosition += offset;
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
        private bool saveArmed, yieldingFingers;
        private float digExtension, digStart;
        private float leanIn, launchCrouch;
        private int saveHand;
        private float saveAge, reachAt, slideAt, saveEnd, saveOffset, saveDrag, readyDrop, rollCarry;
        private float SaveCrouch => Mathf.Max(Player.Crouch, readyDrop);
        private Vector3 saveDir, driveVelocity, launchVelocity;
        private bool Diving => save != SaveMotion.None;
        private const float FeedTime = 128 * Dt;
        private float pushTime, releaseFoot;
        private const float ChordWindow = 11 * Dt;

        // Finish the airborne reach and absorb the first landing at full
        // speed. As load travels over the back, ease the turn down to 75%
        // and back up to normal for the stand. Integrating smoothstep keeps
        // the angular rate and acceleration continuous at both ends.
        private const float RollLoad=.132f, RollRelease=.942f, RollRamp=.18f;
        private const float RollSlow=.25f, RollExtra=RollSlow*(RollRelease-RollLoad);
        private static float LoadIntegral(float t)
        {
            if (t<=0) return 0;
            if (t>=RollRamp) return t-.5f*RollRamp;
            float u=t/RollRamp;
            return t*u*u*(1-.5f*u);
        }
        private float SavePhase
        {
            get
            {
                float time=saveAge-reachAt;
                if (save!=SaveMotion.Roll || time<=RollLoad) return time;
                if (time>=RollRelease+RollRamp) return time-RollExtra;
                return time-RollSlow*(LoadIntegral(time-RollLoad)-LoadIntegral(time-RollRelease));
            }
        }

        // Ramp force up and down over the first/last 12% of the plant.
        // Its integral is symmetric so the player travels exactly the
        // average of the entry and exit speeds over the push.
        private static float PushFraction(float phase)
        {
            const float edge = .12f;
            float t = Mathf.Min(.5f,Mathf.Clamp01(phase < .5f ? phase : 1-phase));
            float area = t<edge ? .5f*t*t/edge : t-.5f*edge;
            return phase < .5f ? area/(1-edge) : 1-area/(1-edge);
        }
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
            saveArmed = yieldingFingers = false;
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
            r.feedVelocity = VolleyBall.Aim(r.feedOrigin, landing, FeedTime, true);
            r.predictedTime = FeedTime;
            r.adjustmentStart = (float)CalibrationMath.AdjustmentStart(0, r.predictedTime);
            float atArm = FeedTime - .13f;
            var intercept = r.feedOrigin + VolleyBall.FeedTravel(r.feedVelocity, atArm, true);
            stance = new Vector3(intercept.x, 0, intercept.z - .67f);
            Ball.Launch(r.feedOrigin, r.feedVelocity, Vector3.zero, true);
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
            string command = "Shift + " + key;
            if (Remaining < .34f) return "下一球试着提早迈步，带着速度扑救";
            if (Remaining > .61f) return (Remaining > .84f ? "准备迈步   " : "向落点迈步   ") + command;
            return "现在扑救   " + command + (Drill == Drill.Dive ? " → 空格起扑 → 左键" : " + 左键");
        }

        private void DiveInput(ref MotionInput input)
        {
            // Load the stance progressively as this low feed descends. Running
            // up to the ball still allows a normal platform without diving.
            float drop = Tracking && !Diving && Player.Grounded
                ? .625f * Ease(-Ball.Velocity.y, -.65f, 4.65f)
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
                // Bracket the descending crossing only on the save command.
                // The velocity and air setting come from the live ball, so
                // a re-fed legacy shot keeps its original arrival time.
                float lo = 0, left = Easy ? .75f : .64f;
                float gap = Ball.Position.y - VolleyBall.Radius;
                if (gap + VolleyBall.FeedTravel(v, left, Ball.Air).y > 0) return;
                for (int k = 0; k < 16; ++k)
                {
                    float mid = (lo + left) * .5f;
                    if (gap + VolleyBall.FeedTravel(v, mid, Ball.Air).y > 0) lo = mid;
                    else left = mid;
                }
                if (left <= .03f) return;
                Vector3 goal = p + VolleyBall.FeedTravel(v, left, Ball.Air);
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
                var contact = p + VolleyBall.FeedTravel(v, meet, Ball.Air) - across * meet;
                float offset = Vector3.Dot(contact, side ? Player.Forward : Vector3.Cross(Vector3.up, direction));
                saveHand = side ? (int)Mathf.Sign(lateral) : flat || Mathf.Abs(offset) > .16f ?
                    (offset < -.005f ? -1 : 1) : 0;
                saveOffset = Mathf.Clamp(offset, -.46f, .46f);
                // The single-hand scoop leads with the fingers rather than the wrist.
                float palm = saveHand == 0 ? (near ? 1.02f : 1.045f) :
                    side ? 1.175f : near ? 1.07f : 1.13f;
                // Traction acts only while the feet can push. Reserve time
                // for the reach. With a running start the stance is shorter.
                // Never borrow the missing velocity from an airborne pose.
                bool brake = Vector3.Dot(contact,direction)-palm < (approach-.25f)*meet;
                float release = airborne && !flat ? (brake ? .137f : .206f) : side ? .125f : .095f;
                float available = Mathf.Max(.055f,meet-release);
                pushTime = Mathf.Min(available,Mathf.Clamp(.334f-.037f*approach,.092f,.334f));
                if (flat) pushTime=Mathf.Min(available,pushTime+.027f);
                float drive = (Vector3.Dot(contact, direction) - palm - .5f * pushTime * approach) /
                    (meet - .5f * pushTime);
                float limit = side ? 3.64f + approach*.42f : (flat ? 4.86f : 4.32f) + approach*.165f;
                // Extra lead time helps preparation, but a stationary player
                // cannot keep gliding through the air indefinitely. Only real
                // approach momentum can extend this last reach.
                if (flat) limit = Mathf.Min(limit, 2.42f / (meet - .5f * pushTime) + approach * .28f);
                float speed = Mathf.Clamp(drive, Mathf.Max(.32f, approach * .44f), limit);
                rollCarry = Mathf.Min(speed, 1.44f + approach*.18f);
                launchVelocity = Player.Velocity;
                driveVelocity = Vector3.MoveTowards(launchVelocity, direction * speed + across,
                    (brake ? 14.3f : 12.15f) * pushTime);
                speed = driveVelocity.magnitude;
                saveDir = direction;
                saveAge = 0;
                launchCrouch = SaveCrouch;
                reachAt = Mathf.Clamp(meet, flat ? .214f : .255f, .60f);
                // Horizontal acceleration can finish before the toe rolls
                // off the court, especially on an early command.
                releaseFoot=Mathf.Max(pushTime,reachAt-(side?.106f:flat?.204f:near?.145f:.215f));
                Body.PlantSave(saveDir,launchVelocity,driveVelocity,releaseFoot,reachAt,side,saveHand);
                slideAt = reachAt + (side ? .065f : near ? .072f : flat ? .055f : .15f);
                saveEnd = slideAt + (side ? 1.55f+RollExtra : near ? 1.22f : flat ? 1.27f : 1.42f);
                saveDrag = side ? Mathf.Max(1.8f, speed * speed / 1.85f) : near ? 9.5f : 8.10f;
                Player.LandedSpeed = 0;
                Player.Receive = 0;
            }
            else if (save == SaveMotion.Lunge && input.JumpDown && saveAge < Mathf.Min(pushTime,ChordWindow) && !Report.contacted)
            {
                // Allow the keys to arrive in either order within the push-off.
                save = SaveMotion.Dive;
                Report.action = "鱼跃";
                slideAt = reachAt + .15f;
                saveEnd = slideAt + 1.42f;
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
                    // Carry velocity is in metres per real second. Waiting for
                    // the foot plant before braking increases distance as well
                    // as duration without accelerating the lateral motion.
                    float carry = 1-Ease(SavePhase,.49f,.96f);
                    var roll = saveDir*(rollCarry*carry);
                    driveVelocity = Vector3.MoveTowards(driveVelocity,roll,Mathf.Max(4,saveDrag)*Dt);
                }
                else driveVelocity = Vector3.MoveTowards(driveVelocity, Vector3.zero, saveDrag * Dt);
            }
            var velocity = Vector3.Lerp(launchVelocity, driveVelocity, PushFraction((saveAge - .5f * Dt) / pushTime));
            Player.Grounded = save != SaveMotion.Dive || saveAge < releaseFoot || saveAge > reachAt+.032f;
            // Continue lowering from the pre-loaded running pose. Resetting
            // crouch to zero here briefly straightens the legs before the dive.
            float crouch = Mathf.Lerp(launchCrouch,1,Ease(saveAge,0,.8f*reachAt));
            Player.Crouch = Mathf.Min(crouch, 1 - Ease(saveAge, saveEnd - .756f, saveEnd));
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
            (1 - Ease(saveAge, saveEnd - .58f, saveEnd));

        private void DivePose()
        {
            if (Diving)
                Body.StretchForSave(save, saveDir, Extension, SavePhase,
                    Ease(saveAge, saveEnd - .835f, saveEnd - .382f), saveHand, saveOffset,
                    Mathf.SmoothStep(0,1,digExtension),saveEnd-saveAge-.07f);
        }

        private Vector3 DiveEye(Vector3 normalEye)
        {
            normalEye.y -= .32f*(SaveCrouch-Player.Crouch);
            if (!Diving) return normalEye;
            // Stable horizon and a gradual drop as the centre of gravity lowers.
            float brace = Ease(saveAge, reachAt, slideAt + .1f);
            float rise = Ease(saveAge, saveEnd - .59f, saveEnd - .12f);
            float height = (save == SaveMotion.Lunge ? .64f : save==SaveMotion.FlatHand ? .455f : .51f) -
                .096f * brace + .50f * rise;
            var eye = Player.Feet + saveDir * (.63f - .20f * rise) + Vector3.up * height;
            if (save == SaveMotion.Roll)
            {
                // Keep the lens outside the turning shoulders. Follow the
                // arc of the head around them, without inheriting its roll.
                float t=SavePhase;
                // Cross the shoulder to the far side of the pelvis before
                // settling back to centre. Stay low through the tuck. Lifting
                // the lens while the head drops makes the floor fall away.
                float across=.646f+.07f*Ease(t,0,.14f)-.85f*Ease(t,.15f,.66f)
                    +.12f*Ease(t,.66f,.91f);
                float front=.686f*Ease(t,.012f,.502f)-.233f*Ease(t,.762f,1.129f);
                float level=.651f-.262f*Ease(t,-.017f,.151f)+.024f*Ease(t,.16f,.27f)
                    -.048f*Ease(t,.27f,.477f)+.519f*Ease(t,.56f,.92f)+.43f*rise;
                eye=Player.Feet+saveDir*across+Player.Forward*front+Vector3.up*level;
            }
            return Vector3.Lerp(normalEye, eye, Extension);
        }

        internal bool SaveView => Diving;

        // Begin looking down the reaching arm before a low ball crosses
        // the eye line. Following the ball itself at this distance lags
        // behind the touch, then whips the view upwards as it passes us.
        internal void FrameSave(ref float pitch,ref float yaw)
        {
            float t=SavePhase;
            bool roll=save==SaveMotion.Roll;
            float down=roll ? 32 : save==SaveMotion.FlatHand ? 38 : 31;
            float side=Vector3.SignedAngle(Player.Forward,saveDir,Vector3.up);
            float reopen=Ease(t,.004f,roll ? .345f : .225f);
            float level=roll ? Ease(t,.46f,1.10f) : Ease(t,.36f,.81f);
            float into=Ease(t,roll ? -.25f : -.186f,-.011f);
            float low=Mathf.Lerp(down,roll ? -46 : -8,reopen);
            pitch=Mathf.Lerp(pitch,Mathf.Lerp(low,Player.Pitch,level),into);
            float limit=roll ? 72 : 83;
            float turn=Mathf.Clamp(side,-limit,limit)*(1-Ease(t,.01f,roll ? .485f : .31f));
            yaw=Mathf.Lerp(yaw,turn,roll ? Ease(t,-.26f,-.045f) : Ease(t,-.226f,-.032f));
        }

        // A descending ball may graze the tip while the bottom of its
        // sphere still has a clear path to the floor. At the exact sweep
        // time, look for backing from the palm or a proximal finger joint
        // under the bottom 3 mm cap. A fingertip alone cannot take the load.
        private bool SupportedDig(ArmPose now,SkinHit hit,Vector3 ball)
        {
            const float cap=.003f;
            float footprint=Mathf.Sqrt(cap*(2*VolleyBall.Radius-cap));
            var before=(hit.left ? last.left : last.right).centres;
            var after=(hit.left ? now.left : now.right).centres;
            for (int i=0;i<HandSurface.Wrist;i++)
            {
                if (i>=HandSurface.PadCount && (i-HandSurface.PadCount)%4>=2) continue;
                var patch=Vector3.Lerp(before[i],after[i],hit.at);
                float radius=HandSurface.radii[i];
                float width=footprint+radius;
                var delta=ball-patch;
                if (delta.x*delta.x+delta.z*delta.z<=width*width &&
                    delta.y>0 && delta.y<=VolleyBall.Radius+radius+.008f) return true;
            }
            return false;
        }

        private void GlanceOffFingers(SkinHit hit,Vector3 ball)
        {
            // Preserve the actual fingertip velocity in the contact report.
            // The unsupported tips yield under load. Use the reduced normal
            // velocity of that patch for the rebound, leaving gravity and
            // the swept floor test to decide the rest of the flight.
            Record(ball,hit,"手指");
            yieldingFingers=true;
            var r=Report;
            float closing=Vector3.Dot(hit.velocity-r.incoming,r.surfaceNormal);
            hit.velocity-=r.surfaceNormal*(.89f*closing);
            BrushSurface(ball,hit,hit.at);
            r.outgoing=Ball.Velocity;
            r.result="擦指未救起";
            Ball.ContinueStrike(r.contactTailSeconds);
        }

        private void DiveContact(Vector3 start, ArmPose now)
        {
            if (!Diving) { Contact(start, now); return; }
            if (!FirstSurface(start,now,out var hit,out var p)) return;
            if (!saveArmed || hit.body) { Deflect(p,hit,now); return; }
            bool hand=hit.probe<=HandSurface.Wrist;
            bool pancake=save==SaveMotion.FlatHand && hand && hit.left==(saveHand<0) && p.y<.21f;
            if (pancake && hit.probe>=HandSurface.PadCount && hit.probe<HandSurface.Wrist &&
                !SupportedDig(now,hit,p))
            {
                GlanceOffFingers(hit,p);
                return;
            }
            string part=hand ? (hit.left ? "左手" : "右手") : (hit.left ? "左前臂" : "右前臂");
            if (saveHand==0)
            {
                // Group a centred platform only when the other real surface
                // is within 5 mm at the same time. Do not bridge a gap.
                var previous=hit.left ? last.right : last.left;
                var next=hit.left ? now.right : now.left;
                int min=hand ? 0 : HandSurface.Wrist;
                int end=hand ? HandSurface.Wrist+1 : HandSurface.radii.Length;
                for (int i=min;i<end;i++)
                {
                    var point=Vector3.Lerp(previous.centres[i],next.centres[i],hit.at);
                    if (Vector3.Distance(point,p)>VolleyBall.Radius+HandSurface.radii[i]+.005f) continue;
                    part=hand ? "双手" : "双前臂";
                    break;
                }
            }
            Record(p, hit, pancake ? "手背" : part);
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
                var v = r.incoming;
                output = new Vector3(v.x * .42f, Mathf.Max(1.2f, -v.y * .89f), v.z * .42f) + drift;
            }
            else
            {
                // One-handed side digs carry the player's lateral momentum.
                // Turning to sprawl diagonally also limits the return crosscourt.
                float wide = Mathf.InverseLerp(.16f, .72f, Mathf.Abs(saveDir.x));
                // A deep side dig is still moving forward at setter height.
                // Aim farther off the net without clamping drift or the landing.
                var target = new Vector3(Mathf.Lerp(1f, p.x, wide), PassPlane, Mathf.Lerp(-1.65f, -2.2f, wide)) + drift;
                output = VolleyBall.Aim(p, target, 1.04f, true) + Player.Velocity * Mathf.Lerp(.10f, .25f, wide);
                output.x += r.incoming.x * .12f;
            }
            output += Player.Right * r.mouseAdjustment.x * 1.8f + Player.Forward * r.mouseAdjustment.y * 1.5f;
            r.outgoing = Vector3.ClampMagnitude(output, 9.4f);
            r.result = pancake ? "手背救起" : "扑救成功";
            r.passed = DidPass = true;
            var spin = Vector3.Cross(Vector3.up, r.outgoing);
            LimitStroke(r,ref r.outgoing,ref spin);
            Ball.PlayStrike(p, r.outgoing, spin);
            Ball.ContinueStrike(r.contactTailSeconds);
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
                bool leftLead=expected==SaveMotion.Roll && move.x<0;
                var shoulder = t.Body.Root.Find(leftLead ? "Left shoulder" : "Right shoulder");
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
                        // Support and clearance checks follow the anatomical
                        // phase. The travel check also samples real time.
                        int after = Mathf.RoundToInt(t.SavePhase/Dt);
                        if (motion == SaveMotion.Lunge && after == 14 &&
                            (Mathf.Max(t.last.l1.y,t.last.r1.y) > .064f || shoulder.position.y < .135f))
                            throw new InvalidOperationException($"Hands must brace before the chest lands: {drill} {press} " +
                                $"L={t.last.l1.y} R={t.last.r1.y} shoulder={shoulder.position.y}");
                        if (t.saveAge > t.saveEnd-.54f && t.saveAge < t.saveEnd-.14f)
                        {
                            var knee = t.Body.PlantKnee(leftLead,out float opening);
                            var fore=leftLead?t.last.l0:t.last.r0;
                            var wrist=leftLead?t.last.l1:t.last.r1;
                            float clearance = Mathf.Min(
                                Vector3.Distance(knee,Closest(knee,shoulder.position,fore)),
                                Vector3.Distance(knee,Closest(knee,fore,wrist)));
                            if (opening < 38 || clearance < .12f)
                                throw new InvalidOperationException($"Recovery knee {motion}: angle={opening} clearance={clearance} at {after}");
                        }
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
                            float centre = (t.Player.Feet.x + t.Body.BodyCentre().x)*move.x;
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
                            if (after == 90 && (t.saveAge-t.reachAt < .88f ||
                                (t.Player.Feet.x-lateralStart)*move.x < .64f))
                                throw new InvalidOperationException("Shoulder roll rushed or lost lateral carry");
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
                if (!r.feedDrag || !t.Ball.Air || motion != expected || r.passed != hit || t.Diving || !t.Player.Grounded ||
                    (airborne != (expected == SaveMotion.Dive)) ||
                    (hit && (r.contactTime >= FeedTime || r.outgoing.y <= 0)) ||
                    (hit && expected == SaveMotion.FlatHand && (r.bodyPart != "手背" || hang < 1.24f || hang > 1.34f)) ||
                    (hit && expected == SaveMotion.Roll && (r.bodyPart != (move.x < 0 ? "左手" : "右手")
                        || move.x * r.outgoing.x < -.1f || !r.measuredAtSetter || !r.landed || r.landingCenter.z > -.25f)) ||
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
                Play(Drill.Dive, easy, Vector2.up, 65, SaveMotion.Lunge, true, runTicks:22);
                Play(Drill.Dive, easy, Vector2.up, 65, SaveMotion.Dive, true, runTicks:22, space:65);
                Play(Drill.Dive, easy, Vector2.up, 65, SaveMotion.Dive, true, runTicks:22, space:60);
                Play(Drill.Dive, easy, Vector2.up, 65, SaveMotion.Dive, true, space:65);
                Play(Drill.Lunge, easy, Vector2.up, 65, SaveMotion.Dive, true, space:69);
                Play(Drill.RollLeft, easy, Vector2.left, 65, SaveMotion.Roll, true, runTicks:16);
                Play(Drill.RollRight, easy, Vector2.right, 65, SaveMotion.Roll, true, runTicks:16);
                Play(Drill.Pancake, easy, Vector2.up, 65, SaveMotion.FlatHand, true, runTicks:22);
                Play(Drill.Pancake, easy, Vector2.up, 65, SaveMotion.FlatHand, false);
                Play(Drill.OutOfReach, easy, Vector2.up, 65, SaveMotion.FlatHand, false);
            }
            // Same low feed with a late sprint and insufficient hand
            // coverage. A light finger event can precede the floor impact.
            Play(Drill.Pancake, false, Vector2.up, 104, SaveMotion.FlatHand, false, runTicks:55);
            Play(Drill.Pancake, true, Vector2.up, 73, SaveMotion.FlatHand, true, runTicks:28);
            Play(Drill.Pancake, true, Vector2.up, 73, SaveMotion.FlatHand, false);
            Play(Drill.Pancake, true, Vector2.up, 90, SaveMotion.FlatHand, false);
            Play(Drill.Pancake, true, Vector2.up, 65, SaveMotion.Lunge, true, step: 1f);
            // 0.9.2 #39 was 6.4 cm inside the old sprawl limit. A slightly
            // longer approach should still produce the regular two-arm save.
            Play(Drill.Pancake, false, Vector2.up, 93, SaveMotion.FlatHand, true, runTicks:53);
            Play(Drill.Pancake, false, Vector2.up, 93, SaveMotion.Lunge, true, runTicks:56);
            Play(Drill.OutOfReach, true, Vector2.up, 47, SaveMotion.FlatHand, false);
            // The old 37-step example could reach with just the tips.
            // Start the chase sooner to get the actual hand underneath it.
            Play(Drill.OutOfReach, true, Vector2.up, 65, SaveMotion.FlatHand, false, runTicks:37);
            Play(Drill.OutOfReach, true, Vector2.up, 65, SaveMotion.FlatHand, true, runTicks:43);
            Play(Drill.Dive, false, Vector2.up, 65, SaveMotion.Dive, true, lateral: .30f, runTicks:22, space:65);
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

            // Replaying the original feed and taking a new swing are distinct:
            // old unresisted launches retain their approach, never their return.
            t.Begin(Drill.Lunge, false, 0);
            var legacy = t.Report.Copy();
            legacy.feedDrag = false;
            legacy.feedVelocity = VolleyBall.Aim(legacy.feedOrigin,
                PlayerMotor.Start + new Vector3(0, VolleyBall.Radius, 2.10f), FeedTime, false);
            t.UseRecordedFeed(legacy, true);
            if (t.Ball.Air || t.Report.feedDrag)
                throw new InvalidOperationException("Legacy feed air setting lost.");
            for (int i = 0; i < 165; ++i)
                t.Tick(new MotionInput { Move = i == 65 ? Vector2.up : Vector2.zero, Sprint = i == 65, Pass = i == 65 });
            if (!t.Report.passed || !t.Ball.Air || t.Report.feedDrag ||
                Mathf.Abs(t.Report.incoming.z - legacy.feedVelocity.z) > .001f ||
                !(t.Ball.Velocity.z < t.Report.outgoing.z - .03f))
                throw new InvalidOperationException("Re-fed legacy dig must use air only after contact.");
            t.Begin(Drill.Short, true, 0);
            if (!t.Report.feedDrag || !t.Ball.Air)
                throw new InvalidOperationException("Short feed bypassed drag.");
        }
    }
}
