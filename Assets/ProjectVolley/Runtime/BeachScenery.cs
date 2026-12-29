using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectVolley
{
    // The beach is a single removable set. It uses the existing camera and sun
    // without changing the training scene's light, skybox or physics.
    internal sealed class BeachScenery : System.IDisposable
    {
        private const float NetScale = 8f / 9f;
        private static readonly Vector3 Up = Vector3.up;
        private static readonly Vector3 East = Vector3.right;
        private readonly Transform scenery;
        private readonly WovenNet cloth;
        private readonly Material water;
        private static readonly int Ring=Shader.PropertyToID("_Ring");
        private static readonly int FloatAt=Shader.PropertyToID("_FloatAt");

        internal BeachScenery(Transform root)
        {
            scenery = new GameObject("Pelican cove").transform;
            scenery.SetParent(root,false);
            var shader = Resources.Load<Shader>("Volley/BeachScenery");
            var sky = new Paint();
            for (int j=0;j<4;j++)
            {
                var a=Radial(j*90+45)*219;
                var b=Radial(j*90+135)*219;
                sky.Quad(a-Up,b-Up,b+Up*150,a+Up*150,0xffffff);
            }
            sky.Deck(Up*150,156,156,0xffffff);
            sky.Build(scenery,shader,"Trade winds",1);

            var sand = new Paint();
            sand.Deck(Vector3.zero,156,156,0xffffff);
            water=sand.Build(scenery,shader,"Sea and playing surface",2);

            // Preserve the 2.43 m cable height. The 9 m antenna spacing
            // becomes 8 m; the mesh beyond the antenna ends at x = 4.267.
            var net=new GameObject("Beach net").transform;
            net.SetParent(scenery,false);
            net.localScale=new Vector3(NetScale,1,1);
            cloth=new WovenNet(net,Resources.Load<Shader>("Volley/Gym"),beach:true);
            var props = new Paint();
            Posts(props);
            Beach(props);
            props.Build(scenery,shader,"Beach furniture and palms",0);

            var distant = new Paint();
            Island(distant,41,4,12,6,2);
            Island(distant,39,-5,5,2,6);
            Island(distant,-49,36,14,11,1);
            Island(distant,-39,39,7,5,6);
            Island(distant,-57,23,10,3,8);
            Island(distant,33,59,16,10,7);
            Island(distant,20,53,10,4,3);
            Island(distant,-30,-49,11,8,5);
            Island(distant,-23,-44,7,3,7);
            Island(distant,11,-72,21,7,4);
            Island(distant,-83,-10,22,13,9);
            Island(distant,-66,-5,12,5,3);
            Boat(distant,-9,35,0xff845f);
            Boat(distant,12,-31,0xf0a51c);
            Boat(distant,-29,9,0xf2573e);
            distant.Build(scenery,shader,"Islands and sails",0,false);
        }

        internal void Present(NetState state,Vector3 ball,Vector4 splash)
        {
            if(splash.w>0)
            {
                splash.z=Mathf.Max(state.time-splash.z,0);
                water.SetVector(FloatAt,new Vector4(ball.x,ball.z,ball.y,0));
            }
            water.SetVector(Ring,splash);
            // Project world-space impact centres onto the undeformed mesh.
            // NetState is passed by value; no part of the physics state changes.
            state.recent.point.x /= NetScale;
            state.previous.point.x /= NetScale;
            cloth.Present(state);
        }

        public void Dispose()
        {
            if (!scenery) return;
            // Every mesh and material in this subtree was made at runtime.
            foreach (var part in scenery.GetComponentsInChildren<MeshFilter>(true))
                UnityEngine.Object.Destroy(part.sharedMesh);
            foreach (var part in scenery.GetComponentsInChildren<MeshRenderer>(true))
                foreach (var m in part.sharedMaterials)
                    UnityEngine.Object.Destroy(m);
            UnityEngine.Object.Destroy(scenery.gameObject);
        }

        private static Vector3 Radial(float degrees)
        {
            float a=degrees*Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
        }

        private static void Posts(Paint p)
        {
            for (int s=-1;s<=1;s+=2)
            {
                var feet=East*(s*4.8f);
                void Pad(float y,float end,float radius,int color) =>
                    p.Pole(feet+y*Up,feet+end*Up,radius,radius,color,16);
                Pad(0,2.08f,.141f,0x1664ac);
                Pad(0,.09f,.144f,0x173c6a);
                Pad(1.78f,1.82f,.145f,0xfdfce6);
                Pad(1.85f,2.09f,.145f,0xff8e29);
                Pad(2.09f,2.55f,.048f,0x233c61);
                Pad(2.51f,2.56f,.049f,0xff9850);
                for (int i=0;i<4;i++)
                {
                    float y=1.46f+.31f*i;
                    p.Pole(feet+Up*y,East*(s*4.8f*NetScale)+Up*y,.007f,.007f,0x243858);
                }
            }
        }

        private static void Beach(Paint p)
        {
            // Leave all sideline and baseline run-offs, as well as the sightline
            // of the side observation camera, free of tall objects.
            Palm(p, -9.7f, 12.7f, 6.9f,1);
            Palm(p,-11.3f,  8.3f, 4.8f,3);
            Palm(p, 10.6f, 10.1f, 5.8f,2);
            Palm(p,  8.8f,-13.2f, 6.4f,7);
            Palm(p, 11.7f, -8.8f, 5.0f,6);
            Palm(p,-10.6f,-10.3f, 5.9f,4);
            Parasol(p, 9.1f, 7.9f,0xfa6648);
            Parasol(p, 6.3f,14.9f,0x1b9ec9);
            Parasol(p,-8.9f, 8.7f,0xff9828);
            Parasol(p,-9.3f,-7.5f,0x37b9ae);
            Parasol(p,-6.1f,-14.8f,0xf56058);
            Parasol(p, 8.9f,-9.6f,0xffa423);
        }

        private static void Parasol(Paint p,float x,float z,int color)
        {
            var basePoint=new Vector3(x,0,z);
            var top=basePoint+2.54f*Up;
            p.Pole(basePoint,top+Up*.06f,.034f,.029f,0xc88653);
            for (int j=0;j<12;j++)
            {
                var a=Radial(j*30);
                var b=Radial(j*30+30);
                var rim=top+a*1.54f-Up*.53f;
                var next=top+b*1.54f-Up*.53f;
                var seam=top+a*.65f-Up*.14f;
                var edge=top+b*.65f-Up*.14f;
                int ink=j%2==0 ? color : 0xfffdea;
                p.Tri(top,edge,seam,ink);
                p.Quad(seam,edge,next,rim,ink);
                p.Quad(rim,next,next-Up*.106f,rim-Up*.106f,ink);
                p.Tri(rim-Up*.106f,next-Up*.106f,(rim+next)*.5f-Up*.18f,ink);
            }
            // Two woven mats in the shade, with broad matching end stripes.
            for (int s=-1;s<=1;s+=2)
            {
                var c=basePoint+East*s*.71f;
                p.Deck(c+Up*.012f,.34f,1.12f,0xfff6df);
                p.Deck(c+Up*.016f,.34f,.76f,s==1 ? color : 0x249fbb);
            }
        }

        private static void Palm(Paint p,float x,float z,float height,int seed)
        {
            var start=new Vector3(x,-.08f,z);
            var bend=Radial(119*seed)*(.22f*height);
            var trunk=start;
            for (int j=1;j<=13;j++)
            {
                float u=j/13f;
                var node=start+Up*(height*u)+bend*u*(2-u);
                float radius=Mathf.Lerp(.19f,.083f,u);
                p.Pole(trunk,node,radius+.033f,radius,j%3==0 ? 0xbd7951 : 0xab6a4a,8);
                trunk=node;
            }
            // Midribs form a continuous arch. Broad pinnae taper and split
            // towards the tips, leaving gaps for sunlight to reach the sand.
            for (int j=0;j<13;j++)
            {
                float reach=height*(.35f+.021f*(j%5));
                var along=Radial(35*seed+j*137.5f);
                var outwards=Vector3.Cross(Up,along);
                var axis=trunk-Up*(.032f*j);
                int pigment=j<3 ? 0x92ce36 : j<7 ? 0x52b934 : 0x188760;
                Vector3 At(float u) => axis+reach*(along*u+Up*(u*(1.08f-u*(.65f+.105f*j))));
                for (int n=0;n<11;n++)
                {
                    float u=n/11f;
                    var a=At(u);
                    var b=At(u+1/11f);
                    float width=(.039f+.127f*Mathf.Sin(u*3.14f))*reach;
                    var drag=along*(width*.49f)-Up*(width*.41f);
                    var right=outwards*width;
                    p.Quad(a,b,b+drag+right*.7f,a+drag+right,pigment);
                    p.Quad(b,a,a+drag-right,b+drag-right*.79f,j<5 ? 0x6bbf26 : 0x239442);
                }
            }
        }

        private static void Island(Paint p,float x,float z,float width,float height,int seed)
        {
            const int n=27;
            var centre=new Vector3(x,-.11f,z);
            var summit=centre+Up*height+East*(width*.14f);
            // Stagger three contours so the small distant islands read as
            // ridges above a low rocky shoreline, including on the reverse side.
            Vector3 Contour(int k,float scale,float lift)
            {
                float angle=k*(360f/n);
                float a=angle*Mathf.Deg2Rad;
                float r=.91f+.11f*Mathf.Cos(4*a+seed)+.067f*Mathf.Sin(9*a-seed);
                var j=Radial(angle);
                j.z*=.63f;
                float y=lift*(.89f+.16f*Mathf.Sin(a*3+seed)+.11f*Mathf.Cos(a*7-seed));
                return centre+j*(r*scale*width)+Up*(y*height)+East*(lift*width*.13f);
            }
            for (int i=0;i<n;i++)
            {
                var a=Contour(i,.87f,.18f);
                var b=Contour(i+1,.87f,.18f);
                var c=Contour(i,.61f,.6f);
                var d=Contour(i+1,.61f,.6f);
                var e=Contour(i,.29f,.94f);
                var f=Contour(i+1,.29f,.94f);
                p.Quad(Contour(i+1,1,0),Contour(i,1,0),a,b,0x4d788a);
                p.Tri(b,a,c,0x227c74);
                p.Tri(c,d,b,i%3==0 ? 0x479456 : 0x378574);
                p.Quad(d,c,e,f,i%4==0 ? 0x3b8758 : 0x44965a);
                p.Tri(f,e,summit,0x6bb253);
            }
        }

        private static void Boat(Paint p,float x,float z,int stripe)
        {
            var hull=new Vector3(x,.10f,z);
            var mast=hull+Up*4.54f;
            var beam=Vector3.Cross(Up,hull).normalized;
            p.Pole(hull+beam*2.18f,hull-beam*2.18f,.24f,.14f,0x315d7a);
            p.Pole(hull,mast,.035f,.025f,0xc59169);
            var tack=hull+Up*.47f;
            var clew=tack+beam*2.04f;
            p.Tri(clew,tack,mast,0xffffef);
            p.Tri(tack-beam*.12f,tack-beam*1.7f,mast-Up*.55f-beam*.12f,stripe);
        }

        // Batched geometry without primitive colliders or per-prop materials.
        private sealed class Paint
        {
            private readonly List<Vector3> vertices=new List<Vector3>();
            private readonly List<Color32> pigment=new List<Color32>();
            private readonly List<int> indices=new List<int>();

            private void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,int rgb,bool quad)
            {
                int n=vertices.Count;
                Color color=new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
                Color32 tint=color.linear;
                vertices.Add(a); vertices.Add(b); vertices.Add(c);
                pigment.Add(tint); pigment.Add(tint); pigment.Add(tint);
                indices.Add(n); indices.Add(n+1); indices.Add(n+2);
                if (!quad) return;
                vertices.Add(d); pigment.Add(tint);
                indices.Add(n+2); indices.Add(n+3); indices.Add(n);
            }
            internal void Tri(Vector3 a,Vector3 b,Vector3 c,int rgb) => Face(a,b,c,c,rgb,false);
            internal void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,int rgb) => Face(a,b,c,d,rgb,true);

            internal void Deck(Vector3 c,float x,float z,int rgb)
            {
                var a=East*x;
                var b=Vector3.forward*z;
                Quad(c-a-b,c-a+b,c+a+b,c+a-b,rgb);
            }

            internal void Pole(Vector3 start,Vector3 end,float r1,float r2,int color,int n=8)
            {
                var axis=(end-start).normalized;
                var u=Vector3.Cross(axis,Mathf.Abs(axis.y)>.92f ? East : Up).normalized;
                var v=Vector3.Cross(axis,u);
                var a=u;
                for (int i=1;i<=n;i++)
                {
                    float theta=Mathf.PI*2*i/n;
                    var b=u*Mathf.Cos(theta)+v*Mathf.Sin(theta);
                    Quad(start+a*r1,start+b*r1,end+b*r2,end+a*r2,color);
                    Tri(end,end+a*r2,end+b*r2,color);
                    a=b;
                }
            }

            internal Material Build(Transform root,Shader shader,string name,int surface,bool cast=true)
            {
                var mesh=new Mesh { name=name };
                if (vertices.Count>65534) mesh.indexFormat=IndexFormat.UInt32;
                mesh.SetVertices(vertices);
                mesh.SetColors(pigment);
                mesh.SetTriangles(indices,0);
                mesh.RecalculateNormals();
                mesh.UploadMeshData(true);
                var part=new GameObject(name);
                part.transform.SetParent(root,false);
                var material=new Material(shader){name=name};
                material.SetFloat("_Surface",surface);
                if (surface==1) material.renderQueue=2499;
                part.AddComponent<MeshFilter>().sharedMesh=mesh;
                var renderer=part.AddComponent<MeshRenderer>();
                renderer.sharedMaterial=material;
                renderer.shadowCastingMode=cast && surface==0 ? ShadowCastingMode.TwoSided : ShadowCastingMode.Off;
                return material;
            }
        }
    }
}
