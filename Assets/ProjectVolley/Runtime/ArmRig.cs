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

        internal void RaiseArms(float left, float right, float forward, float lateral, float overhead,
            HandShape shape, float pulse = 0, bool setter = false)
        {
            bool both = Mathf.Min(left,right) > .01f;
            for (int i = 0; i < 2; ++i)
            {
                float w = i == 0 ? left : right;
                if (w <= 0) continue;
                var limb = limbs[i];
                int side = i*2-1;
                float high = Mathf.InverseLerp(-.2f,.7f,overhead);
                bool platform = shape == HandShape.Platform;
                float shrug = platform ? .043f : .012f+.043f*high;
                float reach = Mathf.Clamp(forward*.118f,-.036f,.06f);
                var shoulder = MoveShoulder(limb,side,shrug*w,reach*w,(platform ? .032f : .012f)*w);

                // Preserve the calibrated palm target. The wrist follows its own
                // orientation and the elbow bends around the moving shoulder.
                Vector3 origin = trunk.localPosition + trunk.localRotation * new Vector3(side*.201f,.483f,0);
                Vector3 aim = new Vector3(lateral - (both ? side*.09f : 0), overhead, forward);
                if (platform) aim += GripOffset(side,lateral) - Vector3.right*(side*.111f);
                Vector3 centre = origin + Vector3.ClampMagnitude(aim,.79f);
                var rotation = HandRotation(shape, side, lateral, pulse, centre-shoulder);
                limb.hand.localRotation = Quaternion.Slerp(limb.hand.localRotation,rotation,w);
                var offset = limb.hand.localRotation * Vector3.forward * (.065f*w);
                Vector3 palm = Vector3.Lerp(limb.hand.localPosition,centre,w);
                Vector3 wrist = palm-offset;
                // An overhead setting window needs both elbows in front of
                // the shoulders and open to the sides, even on a back set.
                // Steering the hinge leaves the swept palm centre untouched.
                var pole = shape == HandShape.Set ? new Vector3(side,-.25f,.40f)
                    : new Vector3(side*.55f,-.7f,-.55f);
                if (setter && both) pole = SettingPole(wrist-shoulder,side);
                var elbow = BendArm(shoulder,wrist,limb.fore.localPosition,
                    pole,w,platform ? .012f : (float?)null);
                PlaceArm(limb,shoulder,elbow,wrist);
                limb.hand.localPosition = wrist;
                limb.grip.Pose(shape,w,pulse);
                palmOffset[i] = root.TransformDirection(offset);
            }
        }

        private static Quaternion HandRotation(HandShape shape, int side, float lateral, float pulse, Vector3 aim)
        {
            // Roll is around the hand's long axis. Negative pitch raises the fingers.
            switch (shape)
            {
                case HandShape.Platform: return GripRotation(side,lateral,pulse);
                case HandShape.Block: return Quaternion.Euler(-77+9*pulse,lateral*80+side*5,-side*7);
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
