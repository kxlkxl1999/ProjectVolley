using System.Collections.Generic;
using UnityEngine;

namespace ProjectVolley
{
    internal enum HandShape { Ready, Platform, Set, Block, Spike, Tip, Reach, Floor, Toss, Windup, Dig, Float, OverServe, Run }

    public sealed partial class AthleteView
    {
        // Right palm down in bind pose: +Z along the fingers, +Y towards the nails.
        // Keep bones unscaled and separate from the stretched forearm mesh.
        private sealed partial class HandRig
        {
            private readonly int side;
            private readonly Transform[] bones = new Transform[16];
            internal Transform Palm => bones[0];
            internal float Wrap { get; private set; }

            // Action changes can happen with both wrists still joined.
            // Carry the finger joints along with the two forearms.
            private readonly Quaternion[] entryGrip=new Quaternion[16];
            private Vector3 entryThumb;
            private float entryWrap;

            internal void CaptureGrip()
            {
                entryWrap=Wrap;
                entryThumb=bones[1].localPosition;
                for(int j=1;j<16;j++) entryGrip[j]=bones[j].localRotation;
            }

            internal void LeaveGrip(float weight)
            {
                if(entryWrap<=.01f || weight>=1) return;
                float unwind=side<0 ? Mathf.SmoothStep(0,1,(weight-.08f)/.85f) : weight;
                Wrap=Mathf.Lerp(entryWrap,Wrap,unwind);
                bones[1].localPosition=Vector3.Lerp(entryThumb,bones[1].localPosition,unwind);
                for(int j=1;j<16;j++)
                    bones[j].localRotation=Quaternion.Slerp(entryGrip[j],bones[j].localRotation,unwind);
            }

            // After wrist roll, make a little room at the base of the
            // thumbs. Use the two real phalange chains, not a fixed hand
            // width. The forearms and palm centres stay where the athlete
            // placed them. A close platform can still meet pad to pad.
            internal static void AlignThumbs(HandRig left,HandRig right)
            {
                Vector3 wrists=right.Palm.position-left.Palm.position;
                if(wrists.sqrMagnitude>.235f*.235f)return;
                var a=left.bones[1];var b=right.bones[1];
                var gap=b.position-a.position;
                if(gap.sqrMagnitude>.165f*.165f)return;
                var am=left.bones[2].position;var bm=right.bones[2].position;
                var ai=left.bones[3];var bi=right.bones[3];
                var at=ai.position+ai.forward*.021f;var bt=bi.position+bi.forward*.021f;
                var along=at-a.position+bt-b.position;
                if(along.sqrMagnitude<.076f*.076f)return;
                var across=Vector3.ProjectOnPlane(gap,along);
                if(across.sqrMagnitude<.00008f)return;
                var normal=across.normalized;
                // Distance along the common direction determines which
                // section of the other thumb the pad is actually beside.
                float angle=0;
                void Pad(Vector3 p,Vector3 q,float width)
                {
                    var d=q-p;
                    float offset=Vector3.Dot(d,normal);
                    float lateral=Mathf.Max(0,d.sqrMagnitude-offset*offset);
                    float reach=(p-a.position).magnitude+(q-b.position).magnitude;
                    float outside=Mathf.Max(0,Mathf.Sqrt(Mathf.Max(0,width*width-.35f*lateral))-offset);
                    float near=1-Mathf.SmoothStep(0,1,(d.magnitude-.029f)/.028f);
                    angle=Mathf.Max(angle,near*outside/Mathf.Max(.04f,reach));
                }
                Pad(am,bm,.025f);
                Pad(ai.position,bi.position,.023f);
                Pad(at,bt,.020f);
                if(angle<=.00001f)return;
                angle=Mathf.Min(13,angle*Mathf.Rad2Deg);
                a.rotation=Quaternion.AngleAxis(angle,Vector3.Cross(at-a.position,-normal))*a.rotation;
                b.rotation=Quaternion.AngleAxis(angle,Vector3.Cross(bt-b.position, normal))*b.rotation;
            }
            // While cupping the fist, carry the outer thumb above the
            // inner index knuckle instead of closing it through the fold.
            internal static void CoverFist(HandRig left,HandRig right)
            {
                if(left.Wrap<=.12f || right.Wrap<=.12f ||
                    (left.Palm.position-right.Palm.position).sqrMagnitude>.165f*.165f)return;
                var pivot=right.bones[1];var nail=right.bones[3];
                var first=left.bones[5].position;
                var last=left.bones[6].position;
                var fingertip=last+left.bones[6].forward*.016f;
                var away=right.Palm.TransformDirection(new Vector3(-.86f,.51f,0));
                float arc=0;
                void Check(Vector3 p,Vector3 a,Vector3 b,float width)
                {
                    var edge=b-a;
                    var q=a+edge*Mathf.Clamp01(Vector3.Dot(p-a,edge)/Mathf.Max(.000001f,edge.sqrMagnitude));
                    var d=p-q;
                    float axial=Vector3.Dot(d,away);
                    float distance=d.magnitude;
                    if(distance>width+.004f)return;
                    float target=Mathf.Sqrt(Mathf.Max(0,width*width-d.sqrMagnitude+axial*axial));
                    float weight=Mathf.SmoothStep(1,0,(distance-width+.001f)/.005f);
                    arc=Mathf.Max(arc,weight*(target-axial)/Mathf.Max(.045f,(p-pivot.position).magnitude));
                }
                for(int i=-2;i<=2;i++)
                {
                    var tip=nail.position+(i>0 ? nail.forward : right.bones[2].forward)*(.009f*i);
                    Check(tip,first,last,.021f);
                    Check(tip,last,fingertip,.0198f);
                }
                if(arc>0)
                    pivot.rotation=Quaternion.AngleAxis(Mathf.Min(11,arc*Mathf.Rad2Deg),
                        Vector3.Cross(nail.position-pivot.position,away))*pivot.rotation;
            }

            private static readonly string[] Names = { "thumb", "index", "middle", "ring", "little" };
            private static readonly float[] Fan = { 0, -13, -3, 8, 22 };

            internal HandRig(AthleteView model, int sign)
            {
                side = sign;
                string prefix = side < 0 ? "Left " : "Right ";
                bones[0] = new GameObject(prefix+"hand").transform;
                Palm.SetParent(model.root, false);
                var skin = new HandMesh();
                skin.Palm(side);
                // Local offsets, segment lengths and radii in millimetres.
                AddDigit(0, -28, -6, 26, 40, 31, 25, 13);
                AddDigit(1, -31, 1, 91, 37, 23, 20, 10.6f);
                AddDigit(2, -10, 3, 94, 41, 25, 21, 10.9f);
                AddDigit(3, 11, 2, 91, 38, 24, 20, 10.3f);
                AddDigit(4, 30, -1, 84, 31, 18, 17, 9);
                skin.Bind(model, bones);

                void AddDigit(int d, float x, float y, float z, float a, float b, float c, float width)
                {
                    int start = 1 + d*3;
                    Vector3 origin = new Vector3(side*x, y, z);
                    for (int j=0; j<3; j++)
                    {
                        Transform bone = new GameObject(prefix+Names[d]+" "+(j+1)).transform;
                        bone.SetParent(j == 0 ? Palm : bones[start+j-1], false);
                        bone.localPosition = (j == 0 ? origin : Vector3.forward * (j == 1 ? a : b)) * .001f;
                        bones[start+j] = bone;
                    }
                    skin.Digit(start, origin, a, b, c, width);
                }
            }

            // A pose layers over the current frame's ready pose, never over last frame.
            // The near hand closes into a fist. The other cups the fingers from outside.
            internal void Pose(HandShape shape, float weight, float pulse = 0)
            {
                float bend = 14, curl = 23, tip = 12, spread = .36f, bias = 4;
                float open = 37, opposition = 51, press = 17, thumbTip = 12;
                switch (shape)
                {
                    case HandShape.Run:
                        // A loose curl through the swing. Leave the index
                        // finger softer and the thumb clear of the palm.
                        bend=26-4*pulse; curl=40-5*pulse; tip=20-3*pulse;
                        bias=3; spread=.17f; open=26; opposition=54; press=20; thumbTip=17;
                        break;
                    case HandShape.Dig:
                        bend = 60; curl = 89; tip = 58; bias = 1;
                        // Close the fingers against the palm with the thumb
                        // lying against the outside of the index knuckle.
                        spread = .02f; open = 31; opposition = 75; press = 17; thumbTip = 25;
                        break;
                    case HandShape.Float:
                        bend = -2; curl = 3; tip = 2; bias = 0;
                        spread = .42f; open = 48; opposition = 27; press = 1; thumbTip = 2;
                        break;
                    case HandShape.Platform:
                        bool inside = side < 0;
                        // Let the inside fist close first. The outer fingers
                        // still need room to pass around the raised knuckles
                        // when the wrists meet, and unfold first on release.
                        float wrap=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.84f,1,weight));
                        bend = (inside ? 28 : 12+4*wrap) + 2*pulse;
                        curl = inside ? 100 : 49+3*wrap;
                        tip = inside ? 78 : 37+2*wrap;
                        bias = .5f; spread = .03f; open = 20;
                        opposition = 75; press = 5; thumbTip = 6;
                        break;
                    case HandShape.Set:
                        bend = 7 + 14*pulse; curl = 13 + 20*pulse; tip = 9 + 8*pulse;
                        bias = 2; spread = .92f; open = 50; opposition = 59;
                        press = 10+13*pulse; thumbTip = 7+6*pulse;
                        break;
                    case HandShape.Block:
                        bend = -5+5*pulse; curl = 5; tip = 4; bias = 1;
                        spread = 1.21f; open = 56; opposition = 37; press = 5; thumbTip = 2;
                        break;
                    case HandShape.OverServe:
                    case HandShape.Spike:
                        bend = -6+26*pulse; curl = 6+14*pulse; tip = 4+10*pulse;
                        // Strike with the broad palm. The thumb stays in its
                        // plane until the wrist rolls over on follow-through.
                        // On the standing serve keep the outer fingers level
                        // with the index until the wrist starts to turn.
                        bias = shape == HandShape.OverServe ? pulse : 1;
                        spread = .8f-.34f*pulse; open = 47-13*pulse;
                        opposition = 24+22*pulse; press = 2+8*pulse; thumbTip = 2+8*pulse;
                        break;
                    case HandShape.Tip:
                        bend = 1; curl = 6; tip = 5; spread = .37f;
                        bias = 1; open = 27; opposition = 62; press = 20;
                        break;
                    case HandShape.Reach:
                        bend = 2; curl = 9; tip = 6; bias = 1; spread = .69f; open = 45;
                        break;
                    case HandShape.Floor:
                        bend = 1+30*pulse; curl = 2+36*pulse; tip = 1+25*pulse; bias = .5f;
                        spread = .56f-.4f*pulse; open = 36; opposition = 30; press = 5; thumbTip = 1;
                        break;
                    case HandShape.Toss:
                        // The palm rises and turns under the ball. Relax the
                        // curled phalanges and let the thumb abduct so the ball
                        // can roll off the pads without crossing a fingertip.
                        bend = 9-22*pulse; curl = 15-8*pulse; tip = 10-7*pulse;
                        bias = 2; spread = .8f+.15f*pulse; open = 46+8*pulse;
                        opposition = 51-13*pulse; press = 17-11*pulse; thumbTip = 12-9*pulse;
                        break;
                    case HandShape.Windup:
                        bend = -8; curl = 12; tip = 8; bias = 2; spread = .72f; open = 41;
                        break;
                    default:
                        bend -= 4*pulse; curl -= 6*pulse;
                        break;
                }
                // CMC abduction and opposition, then MCP and thumb IP flexion.
                bool clasp = shape == HandShape.Platform;
                Wrap=Mathf.Lerp(Wrap,clasp ? 1 : 0,weight);
                float across = clasp ? 18 : shape == HandShape.Float ? -3 :
                    shape == HandShape.Spike || shape == HandShape.OverServe ? -6+20*pulse :
                    shape == HandShape.Toss ? 16-16*pulse : shape == HandShape.Dig ? 13 : 16;
                // Offset the thumbs against the stagger of the two cupped
                // palms, so their pads meet side by side above the fist.
                Vector3 cmc = new Vector3(-side*.028f,-.006f,.026f-(clasp ? side*.006f : 0));
                bones[1].localPosition = Vector3.Lerp(bones[1].localPosition,cmc,weight);
                Turn(1, Quaternion.Euler(across, -side*open, side*opposition));
                Turn(2, Quaternion.Euler(press, side*open*(clasp ? 1 : .39f), 0));
                Turn(3, Quaternion.Euler(thumbTip, 0, 0));
                for (int d=1; d<=4; d++)
                {
                    int j = 1+d*3;
                    float rest = bias*(d-1);
                    float tuck = shape == HandShape.Tip && d >= 3 ? 27*(d-2) : 0;
                    Turn(j, Quaternion.Euler(bend+rest+tuck*.59f, side*Fan[d]*spread, side*(2.5f-d)*3));
                    Turn(j+1, Quaternion.Euler(curl+rest+tuck, 0, 0));
                    Turn(j+2, Quaternion.Euler(tip+rest*.52f+tuck*.65f, 0, 0));
                }
                void Turn(int bone, Quaternion rotation)
                {
                    var joint = bones[bone];
                    joint.localRotation = weight >= 1 ? rotation : Quaternion.Slerp(joint.localRotation, rotation, weight);
                }
            }
        }

        // Construct one skinned surface per hand. Blended rings keep the knuckles
        // continuous as the phalanges curl. The nail follows only the distal bone.
        private sealed class HandMesh
        {
            private const int Sides = 16;
            private readonly List<Vector3> points = new List<Vector3>();
            private readonly List<BoneWeight> weights = new List<BoneWeight>();
            private readonly List<int> flesh = new List<int>(), nails = new List<int>();

            private void Ring(Vector3 centre, float width, float depth, int bone, int neighbour = 0,
                float blend = 0, bool start = false, bool nail = false)
            {
                List<int> triangles = nail ? nails : flesh;
                int row = points.Count;
                for (int j=0; j<Sides; j++)
                {
                    float angle = j*2*Mathf.PI/Sides;
                    var p = centre + new Vector3(width*Mathf.Cos(angle),depth*Mathf.Sin(angle),0);
                    points.Add(p*.001f);
                    weights.Add(new BoneWeight { boneIndex0=bone, weight0=1-blend,
                        boneIndex1=neighbour, weight1=blend });
                    if (start) continue;
                    int a = row-Sides+j, b = row-Sides+(j+1)%Sides;
                    triangles.Add(a); triangles.Add(b); triangles.Add(a+Sides);
                    triangles.Add(b); triangles.Add(b+Sides); triangles.Add(a+Sides);
                }
            }

            private int knuckles, handed;
            private const int Span = Sides/2, Width = 4*Span;

            internal void Palm(int side)
            {
                handed = side;
                Slice(-18,1,1);
                Slice(-9,27,21);
                Slice(2,30,23);
                Slice(12,33,22,2);
                Slice(25,37,21,6);
                Slice(38,41,18,9);
                Slice(51,43,16,8);
                Slice(63,43,15,5);
                knuckles = points.Count;
                Slice(73,42,13,2);

                // Sculpt the thenar pads into the palm itself. Each half of
                // the section has four spans, one for each finger root.
                void Slice(float z, float width, float depth, float pad = 0)
                {
                    int row = points.Count;
                    for (int j=0; j<2*Width; ++j)
                    {
                        float u = 2*Mathf.Abs(1-j/(float)Width)-1;
                        float across = u*side;
                        float edge = Mathf.Sqrt(Mathf.Max(0,1-u*u*u*u));
                        float belly = Mathf.Exp(-10*(across+.57f)*(across+.57f))
                            + .60f*Mathf.Exp(-14*(across-.64f)*(across-.64f));
                        float arc = j < Width ? depth : -(depth+pad*belly);
                        float sweep = Mathf.Max(0,across)*Mathf.Max(0,z-51)*.24f;
                        var p = new Vector3(width*u-side*pad*.29f, edge*arc,z-sweep);
                        points.Add(p*.001f);
                        weights.Add(new BoneWeight { weight0=1 });
                        if (row == 0) continue;
                        int a = row-2*Width+j, b = row-2*Width+(j+1)%(2*Width);
                        Quad(a,b,a+2*Width,b+2*Width);
                    }
                }
            }

            private void Quad(int a, int b, int c, int d)
            {
                flesh.Add(a); flesh.Add(b); flesh.Add(c);
                flesh.Add(b); flesh.Add(d); flesh.Add(c);
            }

            // Continue the back and palm into each digit and close the webs
            // between adjacent roots. The web stays put when the fingers fan.
            private void FingerBase(int digit, float r)
            {
                int start = (handed > 0 ? 4-digit : digit-1)*Span;
                int row = points.Count;
                int Dorsal(int u) => knuckles+u;
                int Volar(int u) => knuckles+(2*Width-u)%(2*Width);
                for (int j=0; j<Sides; ++j)
                {
                    int k = Mathf.Min(j,Sides-j);
                    int u = start+k;
                    float x = 41.5f*(1-2f*u/Width);
                    float curve = Mathf.Max(0, x*handed/41.5f);
                    float z = 86-10*curve*curve;
                    float y = (j < Span ? 1 : -1)*Mathf.Pow(Mathf.Max(0,Mathf.Sin(k*Mathf.PI/Span)),.62f);
                    points.Add(new Vector3(x,1+r*1.12f*y,z)*.001f);
                    weights.Add(new BoneWeight { weight0=1 });
                    int a = j < Span ? Dorsal(u) : Volar(u);
                    int b = j < Span ? Dorsal(u+1) : Volar(u-1);
                    Quad(a,b,row+j,row+(j+1)%Sides);
                }
                if (start > 0)
                {
                    flesh.Add(Volar(start)); flesh.Add(Dorsal(start)); flesh.Add(row);
                }
                int stop = start+Span;
                if (stop < Width)
                {
                    flesh.Add(Dorsal(stop)); flesh.Add(Volar(stop)); flesh.Add(row+Span);
                }
            }

            internal void Digit(int first, Vector3 origin, float a, float b, float c, float r)
            {
                int mid = first+1, end = first+2;
                float joint = a+b, total = joint+c;
                if (first == 1)
                {
                    Ring(origin-Vector3.forward*15, r*.25f,r*.25f,0,start:true);
                    Section(-7,1.09f,0,first,.12f);
                }
                else FingerBase((first-1)/3,r);
                Section(0,1.06f,0,first,.46f);
                Section(7,1.02f,first,0,.08f);
                Section(a*.57f,.91f,first);
                Section(a-6,.92f,first,mid,.05f);
                Section(a-2.7f,.955f,first,mid,.27f);
                Section(a,.985f,first,mid,.5f);
                Section(a+2.7f,.947f,mid,first,.27f);
                Section(a+6,.90f,mid,first,.05f);
                Section(a+.57f*b,.81f,mid);
                Section(joint-5,.80f,mid,end,.06f);
                Section(joint,.86f,mid,end,.5f);
                Section(joint+5,.80f,end,mid,.05f);
                Section(total-7,.775f,end);
                Section(total-3,.64f,end);
                Section(total-1,.41f,end);
                Section(total,.01f,end);
                for (int j=0; j<=8; j++)
                {
                    float a0 = j*Mathf.PI/8, k = Mathf.Max(.001f,Mathf.Sin(a0));
                    Vector3 p = origin + new Vector3(0, r*(.657f+.06f*Mathf.Cos(a0)),
                        total-c*(.445f+.29f*Mathf.Cos(a0)));
                    Ring(p,r*.56f*k,1.35f*k,end,start:j==0,nail:true);
                }

                void Section(float z, float size, int bone, int other = 0, float blend = 0)
                {
                    Ring(origin+Vector3.forward*z, r*size, r*size*.9f, bone, other, blend);
                }
            }

            internal void Bind(AthleteView model, Transform[] bones)
            {
                var mesh = new Mesh { name = bones[0].name };
                var bind = new Matrix4x4[bones.Length];
                for (int i=0; i<bones.Length; ++i)
                    bind[i] = bones[i].worldToLocalMatrix * bones[0].localToWorldMatrix;
                mesh.SetVertices(points);
                mesh.subMeshCount = 2;
                mesh.SetTriangles(flesh, 0);
                mesh.SetTriangles(nails, 1);
                mesh.bindposes = bind;
                mesh.boneWeights = weights.ToArray();
                mesh.RecalculateNormals();
                mesh.subMeshCount = 3;
                mesh.SetTriangles(flesh,2);
                var renderer = bones[0].gameObject.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.bones = bones;
                renderer.rootBone = bones[0];
                renderer.quality = SkinQuality.Bone2;
                renderer.localBounds = new Bounds(Vector3.forward*.07f, Vector3.one*.43f);
                renderer.sharedMaterials = new[] { model.Paint(Skin), model.Paint(0xFFB097), model.Outline };
            }
        }
    }
}
