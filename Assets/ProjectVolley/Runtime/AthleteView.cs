using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectVolley
{
    /// <summary>Articulated athlete. Local forward is +Z. All dimensions are in metres.</summary>
    public sealed partial class AthleteView
    {
        private const int Ink = 0x18233D, Navy = 0x263859, Coral = 0xE55036, Gold = 0xFFB749,
            White = 0xFFF4DF, Skin = 0xD98C63, Blush = 0xB6654E, Hair = 0x241C32, Lock = 0x433046;
        private readonly Transform root, trunk, hips, head;
        internal Transform Root => root;
        internal Vector3 ViewCenter => trunk.TransformPoint(Vector3.up * .23f);
        private readonly MeshRenderer headRenderer;
        private readonly Limb[] limbs = { new Limb(), new Limb() };
        private readonly Shader shader;
        private readonly Dictionary<int, Material> colours = new Dictionary<int, Material>();
        private sealed class Limb
        {
            public Transform thigh, calf, shoe, upper, fore, hand, fingers;
        }

        public AthleteView(Transform parent, Shader litShader)
        {
            shader = litShader;
            root = new GameObject("Athlete 11").transform;
            root.SetParent(parent, false);
            hips = Part("Shorts");
            Form(Navy, R(-.085f,.167f,.11f), R(.02f,.18f,.129f), R(.128f,.148f,.107f));
            Oval(Navy, 0,-.065f,0,.168f,.076f,.119f);
            Form(Ink, R(.084f,.162f,.115f), R(.12f,.154f,.112f));
            trunk = Part("Raglan jersey");
            Form(Coral, R(.10f,.159f,.118f), R(.14f,.177f,.129f), R(.22f,.157f,.113f),
                R(.373f,.192f,.141f), R(.46f,.214f,.134f), R(.516f,.194f,.108f), R(.56f,.081f,.083f));
            Form(Gold, R(.105f,.164f,.122f), R(.119f,.17f,.126f));
            Form(Ink, R(.546f,.114f,.094f), R(.565f,.088f,.084f), R(.574f,.073f,.071f));
            for (int s = -1; s <= 1; s += 2)
            {
                Oval(Navy, s*.179f,.49f,0,.093f,.061f,.103f);
                Oval(Gold, s*.171f,.51f,.066f,.074f,.018f,.029f);
                // Follow the curved chest and back instead of floating a flat decal.
                for (int f = -1; f <= 1; f += 2)
                {
                    Form(White, R(.279f,.014f,.005f), R(.373f,.014f,.005f,.016f*f),
                        R(.441f,.014f,.005f,.011f*f), s*.032f, f*.122f);
                    Oval(White, s*.032f+.01f*f,.429f,.135f*f,.024f,.011f,.006f,-26*f);
                }
            }
            head = Part("Head and neck");
            Form(Skin,R(-.211f,.068f,.063f,-.02f),R(-.045f,.057f,.059f));
            Form(Skin,R(-.12f,.035f,.047f,.051f),R(-.097f,.068f,.085f,.021f),
                R(-.041f,.093f,.106f,.011f),R(.039f,.103f,.112f),R(.116f,.091f,.097f),R(.16f,.041f,.05f));
            Oval(Skin,0,-.032f,.115f,.012f,.016f,.01f);
            Oval(Blush,0,-.067f,.112f,.022f,.003f,.003f);
            Oval(Hair,0,.042f,-.046f,.121f,.14f,.105f);
            Oval(Hair,0,.102f,0,.122f,.092f,.134f);
            for (int s = -1; s <= 1; s+=2)
            {
                Oval(Skin,s*.1f,-.027f,0,.02f,.032f,.018f);
                Oval(White,s*.043f,0,.103f,.023f,.014f,.008f);
                Oval(Hair,s*.041f,.001f,.11f,.01f,.014f,.005f);
                Oval(White,s*.039f,.006f,.115f,.003f,.003f,.002f);
                Oval(Hair,s*.044f,.023f,.106f,.029f,.005f,.005f,s*12);
                Oval(Hair,s*.099f,.043f,.038f,.019f,.064f,.047f);
            }
            for (int i = -3; i <= 3; i++)
                Oval(i%3 == 0 ? Lock : Hair,i*.03f,.106f+.008f*Mathf.Sin(i*3.7f),
                    .107f-i*i*.0058f,.029f,.068f+.01f*Mathf.Cos(i*4),.024f,25-i*5);

            for (int i = 0; i < 2; i++)
            {
                int side = 2*i-1;
                Limb leg = limbs[i];
                // Segment meshes use a unit longitudinal axis, scaled to the joint distance.
                leg.thigh = Part("Thigh");
                Form(Skin,R(.29f,.089f,.102f),R(.71f,.078f,.079f),R(1,.063f,.066f));
                Form(Navy,R(-.08f,.092f,.114f),R(.34f,.105f,.115f),R(.62f,.1f,.103f));
                Form(Coral,R(.55f,.104f,.111f),R(.592f,.103f,.108f));
                Form(Ink,R(.75f,.081f,.081f),R(1.08f,.077f,.079f));
                leg.calf = Part("Calf and knee pad");
                Form(Skin,R(.11f,.064f,.063f),R(.37f,.069f,.072f),R(.8f,.041f,.044f));
                Form(Ink,R(-.1f,.076f,.079f),R(.12f,.074f,.075f),R(.22f,.071f,.073f));
                Oval(Navy,0,0,0,.082f,.18f,.09f);
                Form(White,R(.595f,.059f,.064f),R(.83f,.045f,.052f),R(1.1f,.047f,.05f));
                Form(Coral,R(.615f,.06f,.065f),R(.65f,.059f,.064f));
                Form(Ink,R(.67f,.058f,.063f),R(.692f,.057f,.062f));
                leg.shoe = Part("Court shoe");
                Form(Ink,R(0,.058f,.138f,.053f),R(.016f,.065f,.145f,.053f));
                Form(White,R(.016f,.065f,.145f,.053f),R(.061f,.068f,.139f,.055f),
                    R(.078f,.062f,.132f,.055f),R(.107f,.056f,.088f,.013f),R(.125f,.052f,.064f,0));
                Oval(Coral,0,.068f,-.029f,.066f,.04f,.061f);
                for(int j=0;j<3;j++)
                    Oval(Navy,0,.103f-j*.008f,.065f+j*.019f,.039f,.005f,.009f);
                leg.upper = Part("Sleeve and upper arm");
                Form(Skin,R(.32f,.069f,.071f),R(.64f,.064f,.067f),R(1,.047f,.049f));
                Form(Navy,R(-.13f,.056f,.067f),R(.04f,.098f,.101f),R(.39f,.091f,.092f),R(.51f,.085f,.084f));
                Form(Gold,R(.39f,.093f,.094f),R(.433f,.091f,.091f));
                leg.fore = Part("Forearm");
                Oval(Skin,0,0,0,.05f,.147f,.05f);
                Form(Skin,R(0,.049f,.05f),R(.22f,.057f,.055f),R(.58f,.045f,.044f),R(1,.034f,.034f));
                Form(White,R(.797f,.042f,.041f),R(.922f,.038f,.039f));
                Form(Coral,R(.82f,.043f,.042f),R(.852f,.042f,.042f));
                leg.hand = Part("Hand");
                Oval(Skin,0,0,.043f,.052f,.032f,.074f);
                Oval(Skin,-side*.032f,.022f,.072f,.021f,.022f,.061f,side*12);
                leg.fingers = Part("Fingers");
                for (int f=0;f<4;f++)
                {
                    float z = .044f-.003f*(f-1)*(f-1);
                    float x = side*(f-1.5f)*.022f;
                    Oval(Skin,x,-.006f,z,.0124f,.016f,z+.012f);
                    Oval(Skin,x,-.021f,2*z,.0114f,.022f,.016f);
                }
            }
            Flush();
            headRenderer = head.GetComponent<MeshRenderer>();
            Pose(Vector3.zero, 0, Vector3.zero, true, 0, 0, 0, false);
        }

        public void Pose(Vector3 feet, float yawDegrees, Vector3 velocity, bool grounded,
            float crouch, float receive, float stridePhase, bool firstPerson,
            float lateralPlant = 0, float platformHeight = -1, float platformSide = 0, float extendedKnee = 0)
        {
            root.SetPositionAndRotation(feet, Quaternion.Euler(0, yawDegrees, 0));
            palmOffset[0] = palmOffset[1] = Vector3.zero;
            headRenderer.shadowCastingMode = firstPerson ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
            Vector3 motion = root.InverseTransformDirection(new Vector3(velocity.x, 0, velocity.z));
            float run = Mathf.Clamp01(motion.magnitude / 4.5f);
            float c = Mathf.Clamp01(crouch), r = Mathf.Clamp01(receive);
            float sway = grounded ? run * Mathf.Sin(stridePhase) : 0;
            float fall = grounded ? 0 : Mathf.Clamp01(.45f - velocity.y * .11f);
            float drop = .32f*c;
            Vector3 centre = new Vector3(.024f*sway, .896f-drop-.035f*Mathf.Abs(sway), -.036f-.166f*c);
            hips.localPosition = trunk.localPosition = centre;
            hips.localRotation = Quaternion.Euler(0, -sway*10,0);
            trunk.localRotation = Quaternion.Euler(11+17*c+run*7+r*13, sway*11*(1-r), -sway*3);
            Vector3 neck = centre + trunk.localRotation * new Vector3(0,.533f,0);
            head.localPosition = neck + new Vector3(0,.185f,.058f);
            head.localRotation = Quaternion.Euler(-9*fall+6*r,0,-sway*3);
            for (int i=0;i<2;i++)
            {
                int side = i*2-1;
                Limb limb = limbs[i];
                float stride = side*sway;
                Vector3 hip = centre + hips.localRotation * new Vector3(side*.094f,0,0);
                float lift = grounded ? .165f*run*Mathf.Max(0,side*Mathf.Cos(stridePhase)) : .08f*(1-fall);
                Vector3 foot = new Vector3(side*(.192f+.063f*c-.06f*run),lift,side*.042f);
                if (grounded)
                {
                    // Lateral shuffle: the inside foot closes but never crosses the other shoe.
                    Vector3 travel = motion.normalized * (stride * .31f);
                    foot.x += travel.x * .56f;
                    foot.x = side * Mathf.Max(.092f, side * foot.x);
                    foot.z += travel.z;
                    float outside = Mathf.Max(0, lateralPlant*side);
                    foot.x += side * (.07f * outside + .16f * Mathf.Max(0, -lateralPlant*side));
                    foot.z += .085f * outside;
                }
                else foot.z -= .27f*(1-fall);
                // Blockers extend almost fully at the apex. The hitter keeps a
                // softer trailing leg. Blend back before reaching the floor.
                if (!grounded && extendedKnee > 0)
                {
                    float straight = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.04f,.32f,feet.y))
                        * Mathf.SmoothStep(1,0,Mathf.InverseLerp(1.4f,3.6f,Mathf.Abs(velocity.y)));
                    float angle = extendedKnee - (extendedKnee < 165 ? 4 * side : 0);
                    float length = .854f * Mathf.Sin(.5f * angle * Mathf.Deg2Rad);
                    var vector = foot + Vector3.up*.097f - hip;
                    var extended = hip + vector.normalized * length - Vector3.up*.097f;
                    foot = Vector3.Lerp(foot,extended,straight);
                    lift += straight * .23f;
                }
                Vector3 ankle = foot + Vector3.up*.097f;
                Vector3 axis = ankle-hip;
                Vector3 bend = Vector3.ProjectOnPlane(new Vector3(.22f*side,0,1),axis).normalized;
                Vector3 knee = (hip+ankle)*.5f + bend*Mathf.Sqrt(Mathf.Max(.001f,.427f*.427f-axis.sqrMagnitude*.25f));
                Segment(limb.thigh,hip,knee);
                Segment(limb.calf,knee,ankle);
                limb.shoe.localPosition = foot;
                limb.shoe.localRotation = Quaternion.Euler(lift*58,side*9,0);

                Vector3 shoulder = centre+trunk.localRotation*new Vector3(side*.201f,.483f,0);
                float swing = -stride*.22f;
                Vector3 elbow = shoulder+new Vector3(side*.068f,-.317f,.025f+swing);
                Vector3 wrist = elbow+new Vector3(-side*.078f,-.082f+swing*.59f,.282f+.037f*run);
                if (!grounded)
                {
                    elbow += new Vector3(side*.045f,.21f,.16f)*(1-fall);
                    wrist += new Vector3(side*.04f,.48f,.055f)*(1-fall);
                }
                if (platformHeight > 0)
                {
                    // The joined wrists and both forearms form one sloping plane.
                    // Keep the elbows almost straight even when stepping sideways.
                    var joint = new Vector3(platformSide + side*.04f, platformHeight, .74f);
                    var locked = Vector3.Lerp(shoulder, joint, .51f) + Vector3.down * .012f;
                    elbow = Vector3.Lerp(elbow, locked, r);
                    wrist = Vector3.Lerp(wrist, joint, r);
                }
                else
                {
                    elbow = Vector3.Lerp(elbow,new Vector3(side*.12f,.904f-drop,.415f),r);
                    wrist = Vector3.Lerp(wrist,new Vector3(side*.053f,.93f-drop,.74f),r);
                }
                Segment(limb.upper,shoulder,elbow);
                Segment(limb.fore,elbow,wrist);
                limb.hand.localPosition = wrist;
                limb.hand.localRotation = Quaternion.LookRotation(wrist-elbow) *
                    Quaternion.Euler(0,side*10*r,side*(35-29*r));
                limb.fingers.localPosition = wrist + limb.hand.localRotation * new Vector3(0,0,.081f);
                limb.fingers.localRotation = limb.hand.localRotation * Quaternion.Euler(14+110*r,0,0);
            }
        }

        private readonly Vector3[] palmOffset = new Vector3[2];

        internal void RaiseArms(float left, float right, float forward, float lateral, float overhead,
            float wristFlex = 0)
        {
            for (int i = 0; i < 2; ++i)
            {
                float w = i == 0 ? left : right;
                if (w <= 0) continue;
                var limb = limbs[i];
                int side = i*2-1;
                Vector3 shoulder = trunk.localPosition + trunk.localRotation * new Vector3(side*.201f,.483f,0);
                float close = Mathf.Min(left,right) > .01f ? .09f : 0;
                Vector3 aim = Vector3.ClampMagnitude(new Vector3(lateral - side*close,overhead,forward),.79f);
                Vector3 palm = Vector3.Lerp(limb.hand.localPosition, shoulder + aim, w);
                Vector3 axis = palm - shoulder;
                Vector3 bend = Vector3.ProjectOnPlane(new Vector3(side*.55f,-.7f,-.55f),axis).normalized;
                Vector3 elbow = shoulder + axis*.46f + bend*Mathf.Sqrt(Mathf.Max(.0002f,.39f*.39f-.25f*axis.sqrMagnitude));
                var direction = (palm-elbow).normalized;
                Segment(limb.upper,shoulder,elbow);
                Segment(limb.fore,elbow,palm-direction*.065f);
                limb.hand.localPosition = palm-direction*.065f;
                limb.hand.localRotation = Quaternion.LookRotation(direction,Vector3.back + Vector3.up*.4f)
                    * Quaternion.Euler(-24f*wristFlex, 0, 0);
                limb.fingers.localPosition = limb.hand.localPosition + limb.hand.localRotation * Vector3.forward * .081f;
                limb.fingers.localRotation = limb.hand.localRotation * Quaternion.Euler(8+17f*wristFlex,0,0);
                palmOffset[i] = root.TransformDirection(direction*.065f);
            }
        }

        public void ArmPoints(out Vector3 leftElbow, out Vector3 leftWrist,
            out Vector3 rightElbow, out Vector3 rightWrist)
        {
            leftElbow = limbs[0].fore.position;
            leftWrist = limbs[0].hand.position + palmOffset[0];
            rightElbow = limbs[1].fore.position;
            rightWrist = limbs[1].hand.position + palmOffset[1];
        }

        private static void Segment(Transform bone, Vector3 start, Vector3 end)
        {
            Vector3 delta = end-start;
            bone.localPosition = start;
            bone.localRotation = Quaternion.FromToRotation(Vector3.up,delta);
            bone.localScale = new Vector3(1,delta.magnitude,1);
        }

        // Revolve elliptical profiles into one mesh per articulated segment.
        private Transform current;
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly Dictionary<int,List<int>> indices = new Dictionary<int,List<int>>();
        private Transform Part(string name)
        {
            Flush();
            current = new GameObject(name).transform;
            current.SetParent(root,false);
            return current;
        }

        private void Flush()
        {
            if (!current) return;
            var mats = new List<Material>();
            var mesh = new Mesh { name = current.name };
            mesh.SetVertices(vertices);
            mesh.subMeshCount = indices.Count;
            foreach (var p in indices)
            {
                int rgb = p.Key;
                if(!colours.TryGetValue(rgb,out Material m))
                {
                    m = new Material(shader);
                    Color colour = new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
                    m.SetColor("_BaseColor",colour);
                    m.SetFloat("_Smoothness",.21f);
                    m.EnableKeyword("_EMISSION");
                    m.SetColor("_EmissionColor",colour.linear*.27f);
                    colours.Add(rgb,m);
                }
                mesh.SetTriangles(p.Value,mats.Count);
                mats.Add(m);
            }
            mesh.RecalculateNormals();
            mesh.UploadMeshData(true);
            current.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            current.gameObject.AddComponent<MeshRenderer>().sharedMaterials = mats.ToArray();
            indices.Clear();
            vertices.Clear();
        }

        private static Vector4 R(float y,float w,float d,float z=0) => new Vector4(y,w,d,z);
        private void Form(int colour, params Vector4[] rings) => Form(colour,rings, Vector3.zero,0);
        private void Form(int colour,Vector4 a,Vector4 b,Vector4 c,float x,float z)
            => Form(colour,new[]{a,b,c},new Vector3(x,0,z),0);
        private void Oval(int colour,float x,float y,float z,float w,float h,float d,float tilt=0)
        {
            var rings = new Vector4[11];
            for(int i=0;i<=10;i++)
            {
                float a = i*Mathf.PI/10, k = Mathf.Max(.001f,Mathf.Sin(a));
                rings[i]=R(-h*Mathf.Cos(a),k*w,k*d);
            }
            Form(colour,rings,new Vector3(x,y,z),tilt);
        }

        private void Form(int colour,Vector4[] rings,Vector3 offset,float tilt)
        {
            const int n = 20;
            if(!indices.TryGetValue(colour,out var tris)) indices.Add(colour,tris=new List<int>());
            Quaternion spin=Quaternion.Euler(0,0,tilt);
            int first=vertices.Count;
            for(int i=0;i<rings.Length;i++)
            {
                Vector4 v=rings[i];
                for(int j=0;j<n;j++)
                {
                    float angle = j*(2*Mathf.PI/n);
                    vertices.Add(offset+spin*new Vector3(v.y*Mathf.Cos(angle),v.x,v.w+v.z*Mathf.Sin(angle)));
                    if(i==0) continue;
                    int a=first+(i-1)*n+j,b=first+(i-1)*n+(j+1)%n;
                    tris.Add(a); tris.Add(a+n); tris.Add(b);
                    tris.Add(b); tris.Add(a+n); tris.Add(b+n);
                }
            }
            int top=first+(rings.Length-1)*n;
            for(int j=1;j<n-1;j++)
            {
                tris.Add(first); tris.Add(first+j); tris.Add(first+j+1);
                tris.Add(top); tris.Add(top+j+1); tris.Add(top+j);
            }
        }
    }
}
