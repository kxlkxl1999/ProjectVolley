using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        private void BuildArm(Limb limb, int side)
        {
            string name = side < 0 ? "Left " : "Right ";
            limb.shoulder = Part(name+"shoulder");
            BuildCap(side);
            limb.upper = Part(name+"upper arm");
            BuildSleeve();
            Flush();
            limb.fore = new GameObject(name+"forearm").transform;
            limb.fore.SetParent(root,false);
            BuildArmSkin(limb,side);
            limb.grip = new HandRig(this,side);
            limb.hand = limb.grip.Palm;
        }

        // Keep the elbow on the bend plane, using the two segment lengths
        // throughout the swing. Keep the terminal pose for calibrated contacts.
        private static Vector3 BendArm(Vector3 shoulder, Vector3 wrist, Vector3 initial,
            Vector3 pole, float w, float? lockedBend = null)
        {
            var axis = wrist-shoulder;
            var pivot = shoulder + .51f*axis;
            var rest = Vector3.ProjectOnPlane(initial-shoulder,axis).normalized;
            var target = Vector3.ProjectOnPlane(pole,axis).normalized;
            float flex = Mathf.Sqrt(Mathf.Max(.0002f,.315f*.315f-.25f*axis.sqrMagnitude));
            // At full reach, a hard square-root cutoff folds a straight
            // elbow by twenty degrees in one tick on the way back. Carry
            // the tangent through the last few centimetres of extension.
            if (axis.sqrMagnitude>.593f*.593f)
            {
                float t=Mathf.InverseLerp(.593f,.648f,axis.magnitude);
                float start=Mathf.Sqrt(.315f*.315f-.25f*.593f*.593f);
                flex=Mathf.SmoothStep(start,.01414f,t)-.055f*.593f/(4*start)*t*(1-t)*(1-t);
            }
            var bend = Vector3.Slerp(rest,target,w)*flex;
            if (lockedBend.HasValue)
                bend = Vector3.Lerp(bend,pole*lockedBend.Value,Mathf.SmoothStep(0,1,(w-.84f)/.16f)
                    * Mathf.InverseLerp(.56f,.63f,axis.magnitude));
            return pivot + bend;
        }

        // Both bones use the same hinge axis. Independent shortest rotations
        // can twist a blended elbow by 180 degrees during an overhead reach.
        private static void PlaceArm(Limb limb, Vector3 shoulder, Vector3 elbow, Vector3 wrist)
        {
            var a = elbow-shoulder;
            var b = wrist-elbow;
            Vector3 hinge = Vector3.Cross(a,b);
            if (hinge.sqrMagnitude < 1e-10f)
                hinge = Vector3.Cross(a,Mathf.Abs(a.normalized.x) < .9f ? Vector3.right : Vector3.up);
            limb.upper.localPosition = shoulder;
            limb.upper.localScale = new Vector3(1,a.magnitude,1);
            limb.fore.localPosition = elbow;
            limb.fore.localScale = new Vector3(1,b.magnitude,1);
            limb.upper.localRotation = Quaternion.LookRotation(hinge,a);
            limb.fore.localRotation = Quaternion.LookRotation(hinge,b);
        }

        private void BuildArmSkin(Limb limb, int side)
        {
            // Bind at a straight elbow (y = 0), then distribute the bend over
            // the rings on either side. The wrist tape follows the forearm.
            BuildBareArm(side);
            var mesh = new Mesh { name = limb.fore.name };
            var weights = new BoneWeight[vertices.Count];
            for (int j=0; j<vertices.Count; j++)
            {
                float t = Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.049f,.049f,vertices[j].y));
                weights[j] = new BoneWeight { boneIndex0=0, weight0=1-t, boneIndex1=1, weight1=t };
            }
            var scale = new Vector3(1,.32f,1);
            mesh.bindposes = new[] {
                Matrix4x4.TRS(Vector3.down*.32f,Quaternion.identity,scale).inverse,
                Matrix4x4.Scale(scale).inverse
            };
            var renderer = limb.fore.gameObject.AddComponent<SkinnedMeshRenderer>();
            FillMesh(mesh,renderer);
            mesh.boneWeights = weights;
            renderer.bones = new[] { limb.upper, limb.fore };
            renderer.rootBone = limb.fore;
            renderer.localBounds = new Bounds(Vector3.zero,new Vector3(1.4f,4,1.4f));
            renderer.quality = SkinQuality.Bone2;
            renderer.sharedMesh = mesh;
        }

        private Vector3 MoveShoulder(Limb limb, int side, float lift, float forward, float inward)
        {
            Vector3 offset = new Vector3(side*(.201f-inward),.483f+lift,forward);
            limb.shoulder.localPosition = trunk.localPosition+trunk.localRotation*offset;
            limb.shoulder.localRotation = trunk.localRotation *
                Quaternion.Euler(0,-side*forward*230,side*lift*270);
            return limb.shoulder.localPosition;
        }

        private static Vector3 GripOffset(int side, float lateral) =>
            Quaternion.Euler(0, lateral*44, 0) * new Vector3(side*.0335f, 0, side*.008f);

        private static Quaternion GripRotation(int side, float lateral, float pulse) =>
            Quaternion.Euler(14+5*pulse,lateral*44,0) * Quaternion.Euler(0,-side*1.5f,-side*89);

        // In a two-handed set, guide each elbow about 30 degrees out of
        // the sagittal plane. Preserve the hand target and bone lengths.
        private static Vector3 SettingPole(Vector3 arm, int side)
        {
            Vector3 outer = Vector3.ProjectOnPlane(Vector3.right*side,arm);
            float flex = Mathf.Sqrt(Mathf.Max(.0002f,.315f*.315f-.25f*arm.sqrMagnitude));
            float fraction = Mathf.Clamp((.156f-.51f*side*arm.x) /
                Mathf.Max(.001f,flex*outer.magnitude),0,.999f);
            Vector3 front = Vector3.Cross(Vector3.right,arm).normalized;
            return outer.normalized*fraction + front*Mathf.Sqrt(1-fraction*fraction);
        }

        // As one arm reaches for a fast pass, the far arm trails the
        // torso and opens out. Rotate each segment about its own joint.
        internal void CounterReach(bool left,float open,float trail)
        {
            int side=left ? 1 : -1;
            var arm=limbs[left ? 1 : 0];
            var shoulder=arm.upper.localPosition;
            var lower=arm.hand.localPosition-arm.fore.localPosition;
            var upper=Quaternion.Euler(31*open,0,side*29*open);
            var fore=Quaternion.Euler(16*trail,side*39*trail,side*12*trail);
            var elbow=shoulder+upper*(arm.fore.localPosition-shoulder);
            var wrist=elbow+fore*lower;
            PlaceArm(arm,shoulder,elbow,wrist);
            arm.hand.SetLocalPositionAndRotation(wrist,fore*arm.hand.localRotation);
        }

        // Tilt the entire joined platform at the shoulder girdle. Keeping
        // both arm chains in the same frame preserves the grip and span.
        // A positive trim opens the normal toward the player's right.
        internal void SteerPlatform(float degrees)
        {
            if(Mathf.Abs(degrees)<.001f)return;
            var a=limbs[0];var b=limbs[1];
            var axis=new Vector3(0,.65f,-.76f);
            var turn=Quaternion.AngleAxis(degrees,axis);
            var girdle=(a.upper.localPosition+b.upper.localPosition)*.5f;
            var centre=(a.hand.localPosition+b.hand.localPosition)*.33f+
                (a.fore.localPosition+b.fore.localPosition)*.17f;
            var pivot=Vector3.Lerp(girdle,centre,.44f);
            Vector3 Tilt(Vector3 p)=>pivot+turn*(p-pivot);
            for(int i=0;i<2;i++)
            {
                var arm=limbs[i];
                var shoulder=Tilt(arm.upper.localPosition);
                var wrist=Tilt(arm.hand.localPosition);
                arm.shoulder.localPosition=shoulder;
                arm.shoulder.localRotation=turn*arm.shoulder.localRotation;
                PlaceArm(arm,shoulder,Tilt(arm.fore.localPosition),wrist);
                arm.hand.SetLocalPositionAndRotation(wrist,turn*arm.hand.localRotation);
                palmOffset[i]=root.TransformDirection(turn*root.InverseTransformDirection(palmOffset[i]));
            }
            trunk.localRotation=Quaternion.AngleAxis(.38f*degrees,axis)*trunk.localRotation;
            SetCollar();
        }

        internal void RaiseArms(float left, float right, float forward, float lateral, float overhead,
            HandShape shape, float pulse = 0, bool setter = false,float lowMix=0, float reachOpen=0,
            bool overExisting=false)
        {
            bool both = Mathf.Min(left,right) > .01f;
            for (int i = 0; i < 2; ++i)
            {
                float w = i == 0 ? left : right;
                if (w <= 0) continue;
                var limb = limbs[i];
                int side = i*2-1;
                float high = Mathf.InverseLerp(-.2f,.7f,overhead);
                float mix = shape == HandShape.Platform ? 1 : lowMix;
                float shrug = Mathf.Lerp(.012f+.043f*high,.043f,mix);
                float reach = Mathf.Clamp(forward*.118f,-.036f,.06f);
                // A one-handed adjustment is layered over an already
                // raised platform. Zero weight must preserve both shoulders.
                var prior=overExisting ? Quaternion.Inverse(trunk.localRotation)*
                    (limb.upper.localPosition-trunk.localPosition) : new Vector3(side*.201f,.483f,0);
                var shoulder = MoveShoulder(limb,side,Mathf.Lerp(prior.y-.483f,shrug,w),
                    Mathf.Lerp(prior.z,reach,w),Mathf.Lerp(.201f-side*prior.x,Mathf.Lerp(.012f,.032f,mix),w));

                // Preserve the calibrated palm target. The wrist follows its own
                // orientation and the elbow bends around the moving shoulder.
                Vector3 origin = trunk.localPosition + trunk.localRotation * new Vector3(side*.201f,.483f,0);
                Vector3 aim = new Vector3(lateral - (both ? side*.09f : 0), overhead, forward);
                if (mix>0) aim += mix*(GripOffset(side,lateral) - Vector3.right*(side*.111f));
                Vector3 centre = origin + Vector3.ClampMagnitude(aim,.79f);
                var rotation = HandRotation(shape, side, lateral, pulse, centre-shoulder);
                if (lowMix>0)
                    rotation=Quaternion.Slerp(rotation,HandRotation(HandShape.Platform,side,lateral,pulse,centre-shoulder),lowMix);
                limb.hand.localRotation = Quaternion.Slerp(limb.hand.localRotation,rotation,w);
                var offset = limb.hand.localRotation * Vector3.forward * (.065f*w);
                Vector3 palm = Vector3.Lerp(limb.hand.localPosition,centre,w);
                Vector3 wrist = palm-offset;
                if (reachOpen>0)
                {
                    // Open the elbow while reading a wide dig. Swing the long
                    // lever about the shoulder, retaining a little flexion.
                    // The hand and collision probes follow the same wrist.
                    var line=wrist-shoulder;
                    wrist=shoulder+Vector3.Lerp(line,line.normalized*.641f,reachOpen);
                }
                // An overhead setting window needs both elbows in front of
                // the shoulders and open to the sides, even on a back set.
                // Steering the hinge leaves the swept palm centre untouched.
                var pole = shape == HandShape.Set ? new Vector3(side,-.25f,.40f)
                    : new Vector3(side*.55f,-.7f,-.55f);
                if (setter && both) pole = SettingPole(wrist-shoulder,side);
                if (lowMix>0) pole=Vector3.Slerp(pole,new Vector3(side*.55f,-.7f,-.55f),lowMix);
                var elbow = BendArm(shoulder,wrist,limb.fore.localPosition,
                    pole,w,mix>0 ? .012f : (float?)null);
                PlaceArm(limb,shoulder,elbow,wrist);
                limb.hand.localPosition = wrist;
                if (lowMix<1) limb.grip.Pose(shape,w*(1-lowMix),pulse);
                if (lowMix>0) limb.grip.Pose(HandShape.Platform,w*lowMix,pulse);
                if(overExisting)
                    offset+=limb.hand.localRotation*Vector3.forward*((1-w)*palmOffset[i].magnitude);
                palmOffset[i] = root.TransformDirection(offset);
            }
        }

        private static Quaternion HandRotation(HandShape shape, int side, float lateral, float pulse, Vector3 aim)
        {
            // Roll is around the hand's long axis. Negative pitch raises the fingers.
            switch (shape)
            {
                case HandShape.Platform: return GripRotation(side,lateral,pulse);
                case HandShape.Block: return Quaternion.Euler(-77+18*pulse,lateral*64+side*5,-side*7);
                case HandShape.Set: return Quaternion.Euler(-106-21*pulse,lateral*40+side*19,-side*34);
                case HandShape.Dig:
                    // Turn the radial edge up. Do not present an open palm to a hard serve.
                    return Quaternion.LookRotation(aim,Vector3.up)*Quaternion.Euler(0,0,-side*89);
                case HandShape.Spike: return Quaternion.Euler(-100+66*pulse,lateral*39,-side*7);
                case HandShape.Tip: return Quaternion.Euler(-66+20*pulse,lateral*45,-side*15);
                case HandShape.Toss: return Quaternion.Euler(-16,0,-side*175);
                case HandShape.Windup:
                    return Quaternion.Slerp(Quaternion.LookRotation(aim,Vector3.up)*Quaternion.Euler(0,0,-side*45),
                        Quaternion.Euler(-92,side*18,-side*27), Mathf.SmoothStep(0,1,pulse/.76f));
                default:
                    return Quaternion.LookRotation(aim,Vector3.up) * Quaternion.Euler(0,0,-side*143);
            }
        }
    }
}
