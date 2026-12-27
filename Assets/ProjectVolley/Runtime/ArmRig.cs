using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        private void BuildArm(Limb limb, int side)
        {
            string name = side < 0 ? "Left " : "Right ";
            limb.shoulder = Part(name+"shoulder");
            // Rounded raglan cap overlaps the clavicle and the mobile sleeve.
            Oval(Navy, -side*.025f, 0,0, .102f,.082f,.099f);
            Oval(Navy, -side*.067f,.015f,0, .08f,.067f,.093f);
            limb.upper = Part(name+"upper arm");
            Form(Navy,R(-.18f,.04f,.04f),R(-.09f,.078f,.079f),R(.04f,.087f,.087f),
                R(.17f,.088f,.088f),R(.29f,.087f,.088f),R(.36f,.081f,.083f),
                R(.39f,.085f,.086f),R(.46f,.083f,.084f),R(.51f,.078f,.08f));
            Form(Gold,R(.38f,.086f,.088f),R(.429f,.085f,.087f));
            Form(Ink,R(.465f,.084f,.085f),R(.51f,.081f,.083f));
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
            Form(Skin, R(-.23f,.056f,.056f),R(-.17f,.061f,.061f),R(-.13f,.063f,.063f),
                R(-.089f,.060f,.060f),R(-.058f,.054f,.054f),R(-.04f,.051f,.051f),
                R(-.022f,.050f,.050f), R(-.009f,.051f,.051f),R(0,.052f,.052f),
                R(.009f,.052f,.052f),R(.024f,.053f,.053f),R(.044f,.054f,.054f),
                R(.074f,.055f,.055f),R(.115f,.052f,.052f),R(.173f,.045f,.045f),
                R(.227f,.037f,.037f),R(.275f,.032f,.032f),R(.311f,.028f,.028f),
                R(.322f,.026f,.026f),R(.333f,.021f,.021f),R(.343f,.001f,.001f));
            Form(White,R(.258f,.037f,.037f),R(.262f,.038f,.038f),R(.311f,.035f,.035f),
                R(.32f,.034f,.034f));
            Form(side > 0 ? Coral : Navy,R(.262f,.038f,.038f),R(.268f,.0378f,.0378f));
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

        internal void RaiseArms(float left, float right, float forward, float lateral, float overhead,
            HandShape shape, float pulse = 0)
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
                var elbow = BendArm(shoulder,wrist,limb.fore.localPosition,
                    new Vector3(side*.55f,-.7f,-.55f),w,platform ? .012f : (float?)null);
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
