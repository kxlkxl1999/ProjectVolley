using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectVolley
{
    // All strands sharing a knot take the same sample, including both edges
    // of each canvas strip. A stationary net doesn't upload any vertices.
    internal sealed class WovenNet
    {
        private const int Columns=97, Rows=13;
        private readonly Vector3[] nodes = new Vector3[Columns*Rows];
        private readonly Vector3[] delta = new Vector3[Columns*Rows];
        private readonly Mesh mesh;
        private readonly int[] source;
        private readonly Vector3[] rest, deformed;
        private bool disturbed;
        private readonly int[] rodStart={-1,-1};
        private readonly float rodScale;

        internal WovenNet(Transform root,Shader shader,bool beach=false)
        {
            rodScale=1/root.localScale.x;
            var positions = new List<Vector3>();
            var keys = new List<int>();
            var tr = new[] { new List<int>(), new List<int>(), new List<int>(),new List<int>() };
            int Node(int x,int y) => y*Columns+x;
            for (int y=0;y<Rows;y++)
            for (int x=0;x<Columns;x++)
                nodes[Node(x,y)] = new Vector3((x-48)*.10f,
                    y==0 ? 1.43f : y==1 ? 1.48f : y==11 ? 2.36f : y==12 ? 2.43f : 1.53f+(y-2)*.1f,0);

            // Four thin faces per strand. Crossings, bindings and antennae
            // share one indexed, double-sided mesh and four unlit materials.
            void Quad(int a,int b,Vector3 p,Vector3 q,int material)
            {
                var list = tr[material];
                int n=positions.Count;
                positions.Add(nodes[a]+p); positions.Add(nodes[b]+p);
                positions.Add(nodes[b]+q); positions.Add(nodes[a]+q);
                keys.Add(a); keys.Add(b); keys.Add(b); keys.Add(a);
                list.Add(n); list.Add(n+1); list.Add(n+2);
                list.Add(n+2); list.Add(n+3); list.Add(n);
            }
            void Band(int a,int b,Vector3 across,float thickness,int material,Vector3 bias=default)
            {
                Vector3 d=Vector3.forward*thickness;
                Quad(a,b,bias-across-d,bias+across-d,material);
                Quad(a,b,bias+across+d,bias-across+d,material);
                Quad(a,b,bias-across-d,bias-across+d,material);
                Quad(a,b,bias+across-d,bias+across+d,material);
            }
            for(int x=0;x<Columns;x++)
            {
                for(int row=1;row<=10;row++)
                    Band(Node(x,row),Node(x,row+1),Vector3.right*.00335f,.00335f,0);
                if (x==3 || x==93)
                {
                    for(int row=0;row<Rows-1;row++)
                        Band(Node(x,row),Node(x,row+1),Vector3.right*.024f,.012f,1);
                    int facets=beach ? 12 : 4;
                    Vector3 Rod(int j)
                    {
                        var radial=Quaternion.Euler(0,360f*j/facets,0)*Vector3.right;
                        if(!beach)return radial*.013f;
                        // The sand court narrows the net by scaling its X.
                        // Keep the antenna circular and match the swept test.
                        radial.x/=root.localScale.x;
                        return radial*BeachMatch.AntennaRadius;
                    }
                    if(beach)rodStart[x<48 ? 0 : 1]=positions.Count;
                    for (int k=0;k<8;k++)
                    {
                        int anchor=Node(x,12);
                        Vector3 basePoint=Vector3.up*(.10f*k);
                        for (int f=0; f<facets; f++)
                        {
                            Vector3 a=Rod(f), b=Rod(f+1);
                            int n=positions.Count;
                            positions.Add(nodes[anchor]+basePoint+a);
                            positions.Add(nodes[anchor]+basePoint+b);
                            positions.Add(nodes[anchor]+basePoint+b+Vector3.up*.10f);
                            positions.Add(nodes[anchor]+basePoint+a+Vector3.up*.10f);
                            for(int j=0;j<4;j++) keys.Add(anchor);
                            var list=tr[k%2==1 ? 2 : 1];
                            list.Add(n); list.Add(n+1); list.Add(n+2);
                            list.Add(n+2); list.Add(n+3); list.Add(n);
                        }
                    }
                }
                if(x==Columns-1) continue;
                for(int row=2;row<=10;row++)
                    Band(Node(x,row),Node(x+1,row),Vector3.up*.00335f,.00335f,0);
                // Anchor each edge of the tape to its own row to keep the
                // bottom cords attached when the upper cable is deflected.
                for(int edge=0;edge<=11;edge+=11)
                {
                    int a=Node(x,edge), b=Node(x+1,edge);
                    Vector3 d=Vector3.forward*(edge==0 ? .009f : .011f);
                    int c=Node(x,edge+1), e=Node(x+1,edge+1);
                    Quad(a,b,-d,d,3); Quad(c,e,-d,d,1);
                    for(int s=-1;s<=1;s+=2)
                    {
                        int n=positions.Count;
                        keys.Add(a);keys.Add(b);keys.Add(e);keys.Add(c);
                        for(int j=0;j<4;j++) positions.Add(nodes[keys[n+j]]+s*d);
                        tr[1].Add(n);tr[1].Add(n+1);tr[1].Add(n+2);
                        tr[1].Add(n+2);tr[1].Add(n+3);tr[1].Add(n);
                    }
                    Band(a,b,Vector3.up*.003f,d.z+.0006f,3,Vector3.up*.008f);
                }
            }
            rest=positions.ToArray();
            source=keys.ToArray();
            deformed=new Vector3[rest.Length];
            mesh = new Mesh { name="Woven net and bindings" };
            mesh.MarkDynamic();
            mesh.vertices=rest;
            mesh.subMeshCount=tr.Length;
            for(int i=0;i<tr.Length;i++) mesh.SetTriangles(tr[i],i,false);
            mesh.bounds=new Bounds(Vector3.up*2.26f,new Vector3(11,3.6f,2));
            var obj=new GameObject(mesh.name);
            obj.transform.SetParent(root,false);
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=obj.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            Material Dye(string name,byte r,byte g,byte b)
            {
                var m=new Material(shader){name=name};
                m.SetColor("_BaseColor",new Color32(r,g,b,255));
                m.SetFloat("_Finish",6);
                m.SetFloat("_Cull",0);
                return m;
            }
            renderer.sharedMaterials=new[] { Dye("Cord",32,41,61), Dye("Binding",255,250,233),
                Dye("Rod",232,49,41), Dye("Seam",178,182,185) };
        }

        internal float MaxTravel { get; private set; }
        private void BendRod(NetState state)
        {
            int start=rodStart[state.rod.wing<0 ? 0 : 1];
            if(start<0) return;
            // Integrate the tangent of each 10 cm stripe to keep its
            // length constant and the base attached to the upper tape.
            var direction=state.rod.rate.normalized;
            var along=new Vector3(direction.x*rodScale,0,direction.y);
            float angle=state.rod.Angle(state.time);
            var offset=Vector3.zero;
            const int stride=12*4;
            for(int k=0;k<8;k++)
            {
                float u=(k+.5f)/8;
                float theta=angle*u*(2-u);
                var next=offset+.1f*(Mathf.Sin(theta)*along+(Mathf.Cos(theta)-1)*Vector3.up);
                for(int j=0;j<stride;j+=4)
                {
                    int n=start+k*stride+j;
                    deformed[n]+=offset;
                    deformed[n+1]+=offset;
                    deformed[n+2]+=next;
                    deformed[n+3]+=next;
                }
                offset=next;
            }
        }

        internal void Present(NetState state)
        {
            bool bend=state.rod.Active(state.time);
            bool active = state.Active || bend;
            if (!active && !disturbed) return;
            disturbed=active;
            MaxTravel=0;
            if (!active) { mesh.vertices=rest; return; }
            for (int i=0; i<nodes.Length; ++i)
            {
                var p=nodes[i];
                delta[i]=state.Offset(p.x,p.y);
                MaxTravel=Mathf.Max(MaxTravel,delta[i].sqrMagnitude);
            }
            MaxTravel=Mathf.Sqrt(MaxTravel);
            for(int i=0; i<rest.Length; ++i)
                deformed[i]=rest[i]+delta[source[i]];
            if(bend) BendRod(state);
            mesh.vertices=deformed;
        }
    }
}
