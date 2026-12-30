using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectVolley
{
    // Display only. Never ask the live solver to speculate, reserve a hit or move a player.
    internal sealed class FlightGuide : IDisposable
    {
        const string Preference = "ProjectVolley.Easy.FlightGuide";
        const int Steps = 480;
        const float Dt = TrainingTrial.Dt;
        readonly VolleyBall ghost = new VolleyBall();
        readonly Vector3[] path = new Vector3[Steps+1];
        // Reserve one extra quad for the disc on the playing surface.
        const int Vertices=2*(Steps+1)+4;
        readonly Vector3[] points = new Vector3[Vertices], tangents = new Vector3[Vertices];
        readonly Vector2[] coords = new Vector2[Vertices];
        readonly int[] indices = new int[(Steps+1)*6];
        readonly GameObject obj;
        readonly MeshRenderer line;
        readonly Mesh mesh;
        readonly Material material;
        readonly bool testing;
        internal bool Enabled {get;private set;}
        internal bool Green => line.enabled && ready;
        internal bool Visible => line.enabled;
        bool ready;
        internal bool Dark => line.enabled && jump;
        private bool jump;
        internal int State => !Visible ? 0 : Dark ? 3 : Green ? 2 : 1;
        internal string Label => !Enabled ? "Y   球路辅助    关" : Dark ?
            "深绿    现在按空格起跳    ·    Y" : Green ?
            "浅绿    站位合适    ·    Y" : "Y   球路辅助    浅绿站位  深绿按空格";

        internal FlightGuide(bool testing)
        {
            this.testing=testing;
            Enabled=testing || PlayerPrefs.GetInt(Preference,1)!=0;
            obj=new GameObject("Easy · predicted flight");
            mesh=new Mesh{name="Ball path"};
            mesh.MarkDynamic();
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            line=obj.AddComponent<MeshRenderer>();
            line.enabled=false;
            line.shadowCastingMode=ShadowCastingMode.Off;
            line.receiveShadows=false;
            material=new Material(Resources.Load<Shader>("Volley/FlightGuide"));
            line.sharedMaterial=material;
            for(int j=0;j<Steps;j++)
            {
                int k=6*j, v=2*j;
                indices[k]=v; indices[k+1]=v+1; indices[k+2]=v+2;
                indices[k+3]=v+1; indices[k+4]=v+3; indices[k+5]=v+2;
            }
        }

        internal void Toggle()
        {
            Enabled=!Enabled;
            if(!Enabled) Hide();
            if(testing) return;
            PlayerPrefs.SetInt(Preference,Enabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        internal void Hide() => line.enabled=false;

        // Stop at the first landing. This is where the ball would go with
        // no further touches. Re-evaluate from the current flight after a hit.
        internal void Show(VolleyBall source, TrainingTrial gym, bool sandReady, bool press=false)
        {
            if(!Enabled || source.Landed || (gym!=null && (!gym.Easy || !gym.Tracking || gym.IsServe ||
                gym.Drill==Drill.Head || gym.Drill==Drill.Chest)))
            {Hide();return;}
            ghost.PreviewFrom(source);
            int count=1;
            path[0]=source.Position;
            ready=sandReady;
            for(int i=1;i<=Steps;i++)
            {
                ghost.Step(Dt);
                if(ghost.Landed)
                {
                    path[count++]=ghost.FirstLanding;
                    break;
                }
                path[count++]=ghost.Position;
                if(!ready && gym!=null && gym.CanReachTouch(ghost.Position,i*Dt)) ready=true;
            }
            for(int i=0;i<count;i++)
            {
                int k=i*2;
                points[k]=points[k+1]=path[i];
                tangents[k]=tangents[k+1]=path[Math.Min(i+1,count-1)]-path[Math.Max(0,i-1)];
                coords[k]=new Vector2(-1,i*Dt);
                coords[k+1]=new Vector2(1,i*Dt);
            }
            int vertices=2*count, triangles=6*(count-1);
            if(ghost.Landed)
            {
                var centre=ghost.FirstLanding;
                centre.y=.014f;
                for(int i=0;i<4;i++)
                {
                    float x=(i&1)*2-1, z=(i>>1)*2-1;
                    points[vertices+i]=centre+new Vector3(x,0,z)*.36f;
                    tangents[vertices+i]=Vector3.up;
                    coords[vertices+i]=new Vector2(x,z-3);
                }
                // The last strip segment would connect to the disc. Leave
                // that segment out, restoring its indices on the next frame.
                Array.Copy(indices,triangles+6,indices,triangles,6);
                vertices+=4;
            }
            mesh.Clear();
            mesh.SetVertices(points,0,vertices);
            mesh.SetNormals(tangents,0,vertices);
            mesh.SetUVs(0,coords,0,vertices);
            mesh.SetTriangles(indices,0,triangles+(ghost.Landed ? 6 : 0),0);
            if(ghost.Landed)for(int i=0;i<6;i++)indices[triangles+i]-=2;
            var ball=source.Position;
            material.SetVector("_GuideBall",new Vector4(ball.x,ball.y,ball.z,VolleyBall.Radius));
            jump=ready && (gym==null ? press : gym.PressForAttack);
            material.SetFloat("_Ready",jump ? 2 : ready ? 1 : 0);
            line.enabled=true;
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(obj);
            UnityEngine.Object.Destroy(mesh);
            UnityEngine.Object.Destroy(material);
        }
    }
}
