using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // Snapshot the contact pose once. The outgoing ball, a later step,
        // or a refresh of the same tick must not retarget the striking arm.
        internal struct PowerStroke
        {
            internal int side;
            internal float clearanceSide, clearanceWeight;
            internal Vector3 shoulder, arm, bend;
            internal Quaternion hand;
            internal float duration,acrossRate,extensionRate,planeYaw;
            internal bool serve,carry;
            internal bool Active => side != 0;
        }

        internal PowerStroke CapturePower(bool left, bool serve, float towardNet = 0,float planeYaw=0)
        {
            var limb = limbs[left ? 0 : 1];
            Vector3 shoulder = limb.upper.localPosition;
            Vector3 arm = limb.hand.localPosition - shoulder;
            var prior=lastFrame.spans[left ? 0 : 1];
            var speed=(arm.normalized-prior.normalized)/TrainingTrial.Dt;
            // Choose the net-parallel path once. A wrist can cross the
            // shoulder line during recovery, when switching sides would
            // reverse the sweep in one frame.
            float path = (root.forward+root.right*(left ? .14f : -.14f)).x;
            // Plan clearance once from the balanced shoulder at contact.
            // Include horizontal flight through the longest reach, plus
            // room for the turning chest. Per-frame shoulder depth before
            // airborne mass balance can be more than 10 cm too far forward.
            float room = -limb.upper.position.z - Mathf.Max(0,towardNet)*.15f;
            return new PowerStroke {
                side = left ? -1 : 1,
                clearanceSide = Mathf.Sign(path),
                clearanceWeight = Mathf.SmoothStep(0,1,(.935f-room)/.09f),
                shoulder = Quaternion.Inverse(trunk.localRotation)*(shoulder-trunk.localPosition),
                arm = arm,
                planeYaw = planeYaw,
                acrossRate = Mathf.Clamp((Quaternion.AngleAxis(-planeYaw,Vector3.up)*speed).x,-8,8),
                extensionRate = Mathf.Clamp((arm.magnitude-prior.magnitude)/TrainingTrial.Dt,0,3.8f),
                bend = Vector3.ProjectOnPlane(limb.fore.localPosition-shoulder,arm).normalized,
                hand = limb.hand.localRotation,
                serve = serve,
                duration = serve ? .294f : .264f
            };
        }

        internal void FinishPower(PowerStroke stroke, float age, float? overhandSnap = null)
        {
            float phase = Mathf.Clamp01(age/stroke.duration);
            float relax = Mathf.SmoothStep(0,1,(age-stroke.duration)/.25f);
            if (relax >= 1) return;

            int side = stroke.side;
            int i = side < 0 ? 0 : 1;
            var arm = limbs[i];
            var rest = arm.upper.localPosition;
            var baseOffset = Quaternion.Inverse(trunk.localRotation)*(rest-trunk.localPosition);
            // Let the shoulder travel with the turning chest, then lower it.
            var offset = Vector3.Lerp(stroke.shoulder,new Vector3(.18f*side,.475f,.031f),
                Mathf.SmoothStep(0,1,phase/.71f));
            offset = Vector3.Lerp(offset,baseOffset,relax);
            var shoulder = MoveShoulder(arm,side,offset.y-.483f,offset.z,.201f-side*offset.x);

            PowerArc(stroke,age,shoulder,out var reach,out var hand);
            // Near the tape let the swing travel along the net. Turn the
            // entire arm and palm together to retain the open elbow.
            float depth = -root.TransformPoint(shoulder).z;
            if (stroke.clearanceWeight > 0 && depth < 1.14f)
            {
                float along = stroke.clearanceSide;
                // Anticipate the turn over a short portion of the authored
                // arc. Sampling the curve (not future play) keeps the wrist
                // moving; a hard change of steering at the tape looks like
                // a second impact. The shoulder stays in today's frame.
                float shift=ArcClearance(reach,hand,depth,along);
                if (!stroke.serve)
                {
                    float total=shift;
                    for (int j=-3;j<=3;j++)
                    {
                        if (j==0) continue;
                        PowerArc(stroke,Mathf.Max(0,age+j*TrainingTrial.Dt),shoulder,out var r,out var h);
                        total+=ArcClearance(r,h,depth,along);
                    }
                    shift=Mathf.Lerp(shift,total/7,Mathf.SmoothStep(0,1,age/.027f));
                }
                var steer = Quaternion.AngleAxis(along*shift*stroke.clearanceWeight,Vector3.up);
                reach = steer*reach;
                hand = steer*hand;
            }
            var wrist = shoulder + Vector3.Slerp(reach,arm.hand.localPosition-rest,relax);
            var pole = Vector3.Slerp(stroke.bend,new Vector3(side,.08f,-.25f),Mathf.SmoothStep(0,1,phase/.49f));
            var elbow = BendArm(shoulder,wrist,arm.fore.localPosition,pole,1-relax);
            PlaceArm(arm,shoulder,elbow,wrist);
            hand = Quaternion.Slerp(hand,arm.hand.localRotation,relax);
            arm.hand.SetLocalPositionAndRotation(wrist,hand);
            palmOffset[i] = root.TransformDirection(hand*Vector3.forward*(.065f*(1-relax)));
            // A standing serve already has a finger curl in progress. Carry
            // its original clock through contact, including early strikes.
            arm.grip.Pose(overhandSnap.HasValue ? HandShape.OverServe : HandShape.Spike,1-relax,
                overhandSnap ?? Mathf.SmoothStep(.08f,1,phase/.26f));
        }

        private float ArcClearance(Vector3 reach,Quaternion hand,float depth,float along)
        {
            var fore=root.TransformDirection(reach);
            var tip=fore+root.TransformDirection(hand*Vector3.forward)*.18f;
            return Mathf.Max(NetClearance(fore,depth-.05f,along),NetClearance(tip,depth-.046f,along));
        }

        private void PowerArc(PowerStroke stroke,float age,Vector3 shoulder,
            out Vector3 reach,out Quaternion hand)
        {
            float phase=Mathf.Clamp01(age/stroke.duration);
            int side=stroke.side;
            // Sweep the radius in the sagittal plane. Interpolating straight
            // from the high hand to the body would collapse the elbow halfway.
            var planeTurn=Quaternion.AngleAxis(-stroke.planeYaw,Vector3.up);
            Vector3 initial = planeTurn*stroke.arm.normalized;
            float start = Mathf.Atan2(initial.z,initial.y);
            float sweep = 1-Mathf.Pow(1-phase,1.52f);
            if (stroke.serve) sweep += .38f*phase*Mathf.Pow(1-phase,8);
            float angle = Mathf.Lerp(start,2.92f,sweep);
            float across = Mathf.Lerp(initial.x,-side*.23f,Mathf.SmoothStep(0,1,phase/.7f));
            // A ball leaving straight ahead cannot stop the hand's
            // lateral velocity. Carry the incoming tangent across the
            // shoulder line before the long follow-through takes over.
            if (stroke.serve || stroke.carry)
            {
                float coast=Mathf.Clamp01(1-age/.098f);
                across+=stroke.acrossRate*age*coast*coast;
            }
            float radial = Mathf.Sqrt(Mathf.Max(0,1-across*across));
            Vector3 axis = new Vector3(across,radial*Mathf.Cos(angle),radial*Mathf.Sin(angle));
            // Keep the original swing plane through ball separation.
            // Return to the midline as the upper arm passes the chest.
            var basis=Quaternion.AngleAxis(stroke.planeYaw*Mathf.SmoothStep(1,0,(phase-.18f)/.58f),Vector3.up);
            axis=basis*axis;
            float length = Mathf.Lerp(stroke.arm.magnitude,.627f,Mathf.SmoothStep(0,1,phase/.21f));
            if (stroke.serve && stroke.extensionRate>0 && stroke.arm.magnitude<.627f)
            {
                float room=.627f-stroke.arm.magnitude;
                length+= (.627f-length)*(1-Mathf.Exp(-stroke.extensionRate*age/room));
            }

            // Keep the elbow open past shoulder level, then finish low on
            // the striking side, below the guide hand tucked at the stomach.
            float finish = Mathf.SmoothStep(0,1,(phase-.53f)/.47f);
            var low = trunk.localPosition + trunk.localRotation * new Vector3(side*.083f,.024f,.242f);
            reach = Vector3.Slerp(axis*length,low-shoulder,finish);

            // The palm rolls over the ball and the fingers trail the forearm.
            var plane = Quaternion.LookRotation(axis,Vector3.Cross(axis,basis*Vector3.right));
            var roll = plane*Quaternion.Euler(34,0,-side*18);
            // Begin pronating in the first frame of follow-through, while
            // the arm still points above the tape. Ease out of the snap so
            // the fingers are already turning when the ball leaves.
            float snap = Mathf.Clamp01(phase/.235f);
            hand = Quaternion.Slerp(stroke.hand,roll,snap*(1.55f-.55f*snap));
            hand = Quaternion.Slerp(hand,Quaternion.Euler(58,-side*31,-side*48),finish);
        }

        private static float NetClearance(Vector3 reach,float space,float along)
        {
            // Ease into the clearance constraint before the tangent. For
            // a hard cutoff, d(acos)/dx is unbounded at first contact.
            const float margin = .185f;
            if (reach.z <= space-margin || reach.z <= 0) return 0;
            float radius = Mathf.Max(.001f,new Vector2(reach.x,reach.z).magnitude);
            float soft = Mathf.Max(0,space-reach.z+margin);
            float target = Mathf.Acos(Mathf.Clamp((space-soft*soft/(4*margin))/radius,-1,1));
            float ease = Mathf.SmoothStep(0,1,(reach.z-space+margin)/margin);
            return ease*Mathf.Clamp((target-Mathf.Atan2(reach.x*along,reach.z))*Mathf.Rad2Deg,0,45);
        }
    }
}
