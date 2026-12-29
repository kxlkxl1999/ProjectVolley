using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectVolley
{
    /// <summary>Articulated athlete. Local forward is +Z. All dimensions are in metres.</summary>
    public sealed partial class AthleteView
    {
        private const int Ink = 0x18233D, Navy = 0x263859, Coral = 0xE55036, Gold = 0xFFB749,
            White = 0xFFF4DF, Skin = 0xFFC096, Blush = 0xDB795D;
        private readonly Transform root, trunk, hips, head, neckBone;
        internal Transform Root => root;
        internal Vector3 ViewCenter => trunk.TransformPoint(Vector3.up * .23f);
        private readonly SkinnedMeshRenderer headRenderer;
        private readonly MeshRenderer neckRenderer;
        private readonly Limb[] limbs = { new Limb(), new Limb() };
        private readonly Shader shader;
        private readonly Dictionary<int, Material> colours = new Dictionary<int, Material>();
        private sealed class Limb
        {
            public Transform thigh, calf, shoe, shoulder, upper, fore, hand;
            public HandRig grip;
        }

        public AthleteView(Transform parent, Shader litShader)
        {
            shader = Resources.Load<Shader>("Volley/Ink") ?? litShader;
            root = new GameObject("Athlete 11").transform;
            root.SetParent(parent, false);
            hips = Part("Shorts");
            BuildShorts();
            trunk = Part("Raglan jersey");
            BuildJersey();
            neckBone = Part("Neck");
            Form(Skin,R(-.27f,.077f,.077f),R(.12f,.072f,.072f),R(.54f,.059f,.059f),
                R(.87f,.059f,.059f),R(1.31f,.066f,.066f));
            head = Part("Head");
            BuildHead();
            for (int i = 0; i < 2; i++)
            {
                int side = 2*i-1;
                Limb leg = limbs[i];
                leg.thigh = Part("Thigh");
                BuildThigh(side);
                leg.calf = Part("Calf and knee pad");
                BuildCalf(side);
                leg.shoe = Part("Court shoe");
                BuildShoe(side);
                BuildArm(leg, side);
            }
            Flush();
            headRenderer = head.GetComponent<SkinnedMeshRenderer>();
            neckRenderer = neckBone.GetComponent<MeshRenderer>();
            Pose(Vector3.zero, 0, Vector3.zero, true, 0, 0, 0, false);
        }

        // A lateral shuffle advances in court coordinates. The lead shoe
        // opens the stance, then supports the body while the other closes.
        // Pin support until toe-off instead of translating both shoes with
        // the pelvis. Finishing the step blends into the existing wide base.
        private const float ShuffleStride = .98f;
        private static void SideShuffle(int side, float travel, float speed, ref Vector3 foot, ref float lift)
        {
            const float stride = ShuffleStride;
            const float open = .47f;
            float d = Mathf.Abs(travel);
            float axis = Mathf.Sign(travel);
            float t = Mathf.Repeat(d,stride);
            bool leading = axis*side>0;
            float swing = leading ? Mathf.Clamp01(t/open) : Mathf.InverseLerp(open,stride,t);
            float initial = d<stride ? (leading ? .192f : -.192f) : (leading ? .088f : -.128f);
            float end = leading ? stride+.088f : stride-.128f;
            // Short acceleration and braking ramps around a near-uniform
            // swing limit peak shoe speed during the fastest lateral step.
            float move = swing < .20f ? swing*swing/.32f :
                swing > .80f ? 1-(1-swing)*(1-swing)/.32f : (swing-.10f)/.80f;
            float step = Mathf.Lerp(initial,end,move)-t;
            float high = Mathf.Sin(Mathf.PI*move)*(leading ? .112f : .085f);
            float weight = Mathf.SmoothStep(0,1,Mathf.Abs(speed)/1.4f);
            foot = Vector3.Lerp(foot,new Vector3(axis*step,high,side*.042f),weight);
            lift = Mathf.Lerp(lift,high*1.7f,weight);
        }

        internal Vector3 HeadPoint => head.position;

        internal void SetFirstPerson(bool firstPerson)
        {
            headRenderer.shadowCastingMode = firstPerson ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
            neckRenderer.shadowCastingMode = headRenderer.shadowCastingMode;
        }

        private int shuffleStamp = -1;
        private float shuffleLoad, shuffleDepth;

        // Releasing a short side step reverses the acceleration immediately.
        // Spread that change from the knees to the hips, once per physics
        // step. The receiving platform still follows the live contact clock.
        private float ShuffleDepth(float target, int step)
        {
            if (step<0) return target;
            if (step==0 || (step!=shuffleStamp && step!=shuffleStamp+1))
                shuffleDepth = shuffleLoad = target;
            else if (step!=shuffleStamp)
            {
                float follow = 1-Mathf.Exp(-TrainingTrial.Dt/.036f);
                shuffleLoad = Mathf.Lerp(shuffleLoad,target,follow);
                shuffleDepth = Mathf.Lerp(shuffleDepth,shuffleLoad,follow);
            }
            shuffleStamp = step;
            return shuffleDepth;
        }

        public void Pose(Vector3 feet, float yawDegrees, Vector3 velocity, bool grounded,
            float crouch, float receive, float stridePhase, bool firstPerson,
            float lateralPlant = 0, float platformHeight = -1, float platformSide = 0, float extendedKnee = 0,
            float impact = 0, float cushion = 0, float sideReach = 0, float loadForward = 0,
            Vector3 drive = default, float stepRecovery = 0, float blockFlight = -1,
            bool sidePass = false, float sideTravel = 0, int sideStep = -1,
            bool receiveReady = false, float reachShift = 0)
        {
            root.SetPositionAndRotation(feet, Quaternion.Euler(0, yawDegrees, 0));
            palmOffset[0] = palmOffset[1] = Vector3.zero;
            SetFirstPerson(firstPerson);
            Vector3 motion = root.InverseTransformDirection(new Vector3(velocity.x, 0, velocity.z));
            float run = Mathf.Clamp01(motion.magnitude / 4.5f);
            float c = Mathf.Clamp01(crouch), r = Mathf.Clamp01(receive);
            float phase = Mathf.Sin(stridePhase);
            float sway = grounded ? run * phase : 0;
            float sprint = Mathf.SmoothStep(0,1,Mathf.InverseLerp(2.2f,6.2f,motion.magnitude));
            float free = grounded ? (1-r)*(1-loadForward) : 0;
            Vector3 transfer = root.InverseTransformDirection(drive)*free;
            float flank = Mathf.Clamp(platformSide/.25f,-1,1)*Mathf.SmoothStep(0,1,r);
            float brace = lateralPlant*(1-run)*(grounded ? 1 : 0);
            float settle = Mathf.SmoothStep(0,1,(stepRecovery-.46f)/.45f);
            float fall = grounded ? 0 : Mathf.Clamp01(.45f - velocity.y * .11f);
            float drop = .32f*c;
            float running = grounded ? Mathf.SmoothStep(0,1,run*1.3f) : 0;
            float jog = running*(1-r)*(1-c)*(1-loadForward);
            // Round the top of the vertical stride as the hips change sides.
            // Match both the height and the slope of |sin| at the join.
            const float crest = .38f;
            float dip = grounded && Mathf.Abs(phase)<crest ?
                .5f*run*(phase*phase/crest+crest) : Mathf.Abs(sway);
            Vector3 centre = new Vector3(.024f*sway, .896f-drop-.035f*dip, -.036f-.166f*c);
            // A change from propulsion to braking must not kick the pelvis
            // down at zero drive. Retain the full load above the blend.
            float loading = transfer.magnitude;
            float blend = Mathf.Max(0,1-loading/.75f);
            loading *= 1-blend*blend;
            centre += new Vector3(.053f*sideReach+.052f*flank+.037f*transfer.x+reachShift,
                .038f*jog+.028f*sprint*jog*Mathf.Cos(2*stridePhase)-.029f*loading,
                .158f*loadForward+.042f*transfer.z);
            centre.x += brace*(.063f*(1-settle)-.035f*Mathf.Sin(Mathf.PI*settle));
            if (sidePass)
            {
                centre.x += .068f*flank;
                // Stay low across a fast lateral chase. The knees cannot
                // straighten and bend a full squat on every short shuffle.
                // Share the sink and recovery between two equal ramps.
                float speed = Mathf.Abs(motion.x);
                float strideLoad = Mathf.Clamp01(speed/2.78f);
                float edge = Mathf.Min(strideLoad,1-strideLoad);
                float sink = 2*edge*edge;
                if (strideLoad>.5f) sink = 1-sink;
                float opening = Mathf.Sin(Mathf.PI*sideTravel/ShuffleStride);
                // Fade the forward running bounce as the side step takes
                // over. The receiving posture still owns the final reach.
                float shuffle = Mathf.SmoothStep(0,1,(speed-1)/1.7f);
                // The runner's lift changes with the same braking step as
                // the sink. Carry their net height, preserving the transfer
                // into the platform as the receiving weight takes over.
                float rise = .038f*running;
                float depth = ShuffleDepth((.161f+.011f*opening*opening)*sink-rise,grounded ? sideStep : -1);
                centre.y -= (depth+rise-.028f*dip*shuffle)*(1-r);
                // Transfer weight over the planted lead foot. The platform
                // meets the pass in front of the body while the elbows stay
                // open, without lengthening either arm or moving the root.
                centre.z += .082f*Mathf.SmoothStep(0,1,r);
            }
            hips.localPosition = trunk.localPosition = centre;
            hips.localRotation = Quaternion.Euler(4*jog, -sway*12+flank*13+brace*9*(1-settle), flank*7+2*sway);
            // On a wide step the hips turn towards the braking foot, but
            // the shoulders square up to the pass. Excess trunk rotation
            // brings the inside shoulder so far forward its elbow buckles.
            float square=sidePass ? Ramp(Mathf.Abs(platformSide),.07f,.21f)*Ramp(r,.12f,.76f) : 0;
            float turn=flank*(sidePass ? Mathf.Lerp(27,7,square) : 12)+brace*6*(1-settle)*(1-square);
            trunk.localRotation = Quaternion.Euler(11+17*c+run*7+r*6+6*jog*sprint+19*loadForward+13*transfer.z,
                sway*13*(1-r)+sideReach*8+turn,
                -sway*3-17*sideReach+flank*(sidePass ? -10+6*square : 10)-10*transfer.x);
            Vector3 neck = centre + trunk.localRotation * new Vector3(0,.533f,0);
            head.localPosition = neck + new Vector3(0,.185f,.058f);
            head.localRotation = Quaternion.Euler(-9*fall+6*r,0,-sway*3);
            PlaceNeck();
            float reach = Mathf.SmoothStep(0,1,r);
            float shrug = .061f*reach - .013f*impact - .018f*cushion + .016f*Mathf.Abs(flank);
            float protract = .065f*reach - .04f*cushion;
            var target = new Vector3(platformSide, (platformHeight > 0 ? platformHeight : .93f-drop)-.082f*cushion,
                (sidePass ? .822f : .74f)-.145f*cushion);
            // Project the common grip into the intersection of both arms' reach.
            // In particular an early call while running must not grow longer arms.
            if (r > 0)
            {
                for (int n=0; n<4; n++)
                {
                    int side = n%2*2-1;
                    var origin = trunk.localPosition + trunk.localRotation *
                        new Vector3(side*(.201f-.032f*reach),.483f+shrug-.009f*side*sway,protract-.018f*side*sway);
                    var pivot = origin-GripOffset(side,platformSide);
                    target = pivot+Vector3.ClampMagnitude(target-pivot,.661f);
                }
            }
            for (int i=0;i<2;i++)
            {
                int side = i*2-1;
                Limb limb = limbs[i];
                float stride = side*sway;
                Vector3 hip = centre + hips.localRotation * new Vector3(side*.094f,0,0);
                float lift = grounded ? 0 : .08f*(1-fall);
                Vector3 foot = new Vector3(side*(.192f+.063f*c-.06f*run),lift,side*.042f);
                foot.x -= side*.037f*jog;
                if (grounded)
                {
                    // Lateral shuffle: the inside foot closes but never crosses the other shoe.
                    float swingPhase = side*Mathf.Cos(stridePhase);
                    float recover = Mathf.Max(0,swingPhase);
                    // The foot travels back during support. The heel folds
                    // first on toe-off, then the knee drives the shoe forward.
                    float length = Mathf.Lerp(.28f,.51f,sprint);
                    Vector3 travel = motion.normalized*(stride*length);
                    lift = run * recover * (.14f + sprint*(.155f-.09f*stride));
                    foot.y = lift;
                    foot.x += travel.x * .56f;
                    foot.x = side * Mathf.Max(.092f, side * foot.x);
                    foot.z += travel.z - .12f*sprint*recover*motion.normalized.z;
                    foot -= transfer*.066f;
                    if (lateralPlant != 0)
                    {
                        // Load the outside shoe, collect the trailing foot and
                        // only then free the support foot. No simultaneous slide.
                        bool outside = lateralPlant*side > 0;
                        float collect = Mathf.SmoothStep(0,1,(stepRecovery-(outside ? .52f : 0))/.48f);
                        float amount = Mathf.Abs(lateralPlant);
                        float high = (outside ? .056f : .082f)*Mathf.Sin(Mathf.PI*collect)*amount;
                        float x = Mathf.Lerp(outside ? .299f : .365f,.192f,collect);
                        float z = side*.042f+(outside ? .085f*(1-collect) : 0);
                        foot.x = Mathf.Lerp(foot.x,side*x,amount*(1-run));
                        foot.z = Mathf.Lerp(foot.z,z,amount*(1-run));
                        foot.y += high;
                        lift += 3*high;
                    }
                    if (sidePass) SideShuffle(side,sideTravel,motion.x,ref foot,ref lift);
                }
                else if (blockFlight >= 0)
                {
                    // The feet leave from the last plant. Do not switch to a
                    // hitter's trailing heel as soon as grounded turns false.
                    float toe = Mathf.SmoothStep(0,1,blockFlight/.11f)*(1-fall);
                    foot.y = .015f*toe;
                    foot.z -= .081f*toe;
                    lift = .16f*toe;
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
                // The socket turns with the shoe. A lifted trailing heel
                // must carry the end of the shin around the same pivot.
                var shoeTurn = Quaternion.Euler(lift*(58+105*sprint),side*9,0);
                Vector3 ankle = foot + shoeTurn*Vector3.up*.097f;
                Vector3 axis = ankle-hip;
                // Use the same knee plane while opening the stance and
                // collecting the outside shoe. A change of pole used to
                // move the knee sideways even with a stationary foot.
                var kneePole=sidePass ? hips.localRotation*new Vector3(.17f*side,0,1) :
                    new Vector3(.22f*side,0,1);
                Vector3 bend = Vector3.ProjectOnPlane(kneePole,axis).normalized;
                Vector3 knee = (hip+ankle)*.5f + bend*Mathf.Sqrt(Mathf.Max(.001f,.427f*.427f-axis.sqrMagnitude*.25f));
                Segment(limb.thigh,hip,knee);
                Segment(limb.calf,knee,ankle);
                limb.shoe.SetLocalPositionAndRotation(foot,shoeTurn);

                Vector3 shoulder = MoveShoulder(limb,side,shrug-.009f*stride,protract-.018f*stride,.032f*reach);
                float swing = -stride*.22f;
                Vector3 elbow = shoulder+new Vector3(side*.068f,-.317f,.025f+swing);
                Vector3 wrist = elbow+new Vector3(-side*.078f,-.082f+swing*.59f,.282f+.037f*run);
                if (receiveReady)
                {
                    // In the ready stance let the hands hang roughly
                    // shoulder-width apart. A central ball can rebound
                    // past the thumbs unless the player closes the grip.
                    float space=(1-jog)*(1-reach);
                    elbow.x+=side*.014f*space;
                    wrist.x+=side*.045f*space;
                }
                if (jog>0)
                {
                    // Opposite arm and leg advance together. Keep the elbow
                    // bent on the return swing instead of carrying a platform.
                    float pump = -side*Mathf.Sin(stridePhase)*Mathf.Lerp(.52f,1,Mathf.Abs(motion.normalized.z));
                    var upper = Quaternion.Euler(8-43*pump,0,side*8);
                    var fore = Quaternion.Euler(-9-49*pump,-side*14,0);
                    var pumpElbow = shoulder + upper * (Vector3.down*.315f);
                    elbow = Vector3.Lerp(elbow,pumpElbow,jog);
                    wrist = Vector3.Lerp(wrist,pumpElbow+fore*(Vector3.forward*.31f),jog);
                }
                if (!grounded && blockFlight < 0)
                {
                    elbow += new Vector3(side*.045f,.21f,.16f)*(1-fall);
                    wrist += new Vector3(side*.04f,.48f,.055f)*(1-fall);
                }
                // Join the palms before the elbows finish extending. The grip stays
                // together through contact, including with an off-centre pass.
                float join = Mathf.SmoothStep(0, 1, r * 1.34f);
                Vector3 joint = target + GripOffset(side, platformSide);
                if (r > 0)
                {
                    // Close sideways first, then extend the joined hands. A
                    // straight lerp of elbow and wrist would stretch the forearm.
                    float depth = Mathf.Lerp(wrist.z,joint.z,reach);
                    wrist = Vector3.Lerp(wrist,joint,join);
                    wrist.z = depth;
                }
                // Limit the swing on a sprint and in the jump transition too.
                // Use the same shoulder and elbow constraint on both sides of
                // the first/last tick of a platform to avoid a length pop.
                wrist = shoulder+Vector3.ClampMagnitude(wrist-shoulder,.664f);
                elbow = BendArm(shoulder,wrist,elbow,Vector3.down,reach,.012f+.008f*impact);
                PlaceArm(limb, shoulder, elbow, wrist);
                limb.hand.localPosition = wrist;
                var ready = Quaternion.LookRotation(wrist-elbow) * Quaternion.Euler(7+3*stride,0,-side*49);
                limb.hand.localRotation = Quaternion.Slerp(ready, GripRotation(side, platformSide, impact), join);
                limb.grip.Pose(HandShape.Ready, 1, stride);
                if (r > 0) limb.grip.Pose(HandShape.Platform, join, impact);
            }
        }

        // Segment mass estimate shared by the take-off, airborne and landing
        // poses. See Tools/anatomy_review.py for the independent measurement.
        internal Vector3 BodyCentre()
        {
            Vector3 centre = .25f*hips.localPosition + .08f*head.localPosition;
            foreach (var limb in limbs)
            {
                var ankle = limb.calf.localPosition+limb.calf.localRotation*Vector3.up*limb.calf.localScale.y;
                centre += .139f*limb.upper.localPosition + .022f*limb.fore.localPosition +
                    .014f*limb.hand.localPosition + .05f*limb.thigh.localPosition +
                    .0725f*limb.calf.localPosition + .03f*ankle + .0075f*limb.shoe.localPosition;
            }
            return centre;
        }

        private void PlaceNeck()
        {
            var collar = trunk.localPosition + trunk.localRotation*new Vector3(0,.526f,0);
            var skull = head.localPosition + head.localRotation * new Vector3(0,-.068f,-.025f);
            Segment(neckBone,collar,skull);
        }

        internal void LookAround(float yaw, float pitch, float weight)
        {
            var look = Quaternion.Euler(Mathf.Clamp(pitch,-48,32),Mathf.Clamp(yaw,-58,58),0);
            head.localRotation = Quaternion.Slerp(head.localRotation,look,weight);
            PlaceNeck();
        }

        // Anatomical gaze for the visible rig only. The player's camera and the
        // collision proxies remain independent, including during a shoulder roll.
        internal void LookAtBall(Vector3 worldBall, bool saving)
        {
            if (!saving)
            {
                Vector3 d = root.InverseTransformPoint(worldBall) - head.localPosition;
                float ahead = Mathf.Max(.21f,d.z);
                float pitch = -Mathf.Atan2(d.y, Mathf.Sqrt(ahead*ahead+d.x*d.x))*Mathf.Rad2Deg;
                float yaw = Mathf.Atan2(d.x,ahead)*Mathf.Rad2Deg;
                var look = Quaternion.Euler(Mathf.Clamp(pitch*.73f,-48,32),Mathf.Clamp(yaw*.75f,-53,53),0);
                float track = Mathf.SmoothStep(0,1,(d.z+.42f)/.52f);
                head.localRotation = Quaternion.Slerp(head.localRotation,look,track);
            }
            PlaceNeck();
        }

        private readonly Vector3[] palmOffset = new Vector3[2];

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
            var mesh = new Mesh { name = current.name };
            FillMesh(mesh, current.gameObject.AddComponent<MeshRenderer>());
            mesh.UploadMeshData(true);
            current.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            current = null;
        }

        private void FillMesh(Mesh mesh, Renderer renderer)
        {
            var mats = new List<Material>();
            var outline = new List<int>();
            if (vertices.Count > 65534) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.subMeshCount = indices.Count;
            foreach (var p in indices)
            {
                mesh.SetTriangles(p.Value,mats.Count);
                mats.Add(Paint(p.Key));
                if ((p.Key & 0x1000000) == 0) outline.AddRange(p.Value);
            }
            mesh.RecalculateNormals();
            if (outline.Count>0)
            {
                mesh.subMeshCount++;
                mesh.SetTriangles(outline,mats.Count);
                mats.Add(Outline);
            }
            renderer.sharedMaterials = mats.ToArray();
            indices.Clear();
            vertices.Clear();
        }

        private Material line;
        private Material Outline
        {
            get
            {
                if (line) return line;
                line = new Material(shader) { name = "Midnight contour" };
                line.SetFloat("_Cull",(float)CullMode.Front);
                line.SetFloat("_Ink",2.45f);
                return line;
            }
        }

        private Material Paint(int rgb)
        {
            if (!colours.TryGetValue(rgb, out Material m))
            {
                m = new Material(shader);
                Color colour = new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
                m.SetColor("_BaseColor", colour);
                m.SetFloat("_Flat", (rgb & 0x2000000) != 0 ? 1 : rgb == Skin ? .35f : 0);
                colours.Add(rgb,m);
            }
            return m;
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
