using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectVolley
{
    /// <summary>Visual geometry only. Court centre is the origin, with the net on Z = 0.</summary>
    public static partial class CourtView
    {
        public static void Create(Transform root, Shader shader)
        {
            var court = new TransformBuilder(root, shader);
            Floor(court);
            Net(court);
            Hall(court);
            court.Build();
        }

        private static void Floor(TransformBuilder court)
        {
            var surround = court.Paint("Lagoon surround", 0x24A49F, 3);
            var white = court.Paint("Painted lines", 0xFFFCED, 6);
            var maple = new[]
            {
                court.Paint("Maple", 0xFFB667, 1), court.Paint("Honey", 0xFFC071, 1),
                court.Paint("Amber", 0xF9AF60, 1)
            };
            surround.Deck(0, -0.003f, 0, 23, 32);
            // Staggered boards with slight colour variations; no shared random state.
            for (int i = 0; i < 50; i++)
            {
                float z = -9;
                for (int j = 0; z < 9; j++)
                {
                    float end = Mathf.Min(9, z + (j == 0 ? 0.6f + i * 1.13f % 2.6f : 3.2f));
                    maple[((i * 137 + j * 61 + i * j * 13) % 101) % 3].Deck(
                        -4.41f + i * 0.18f, 0, (z + end) / 2, 0.18f, end - z);
                    z = end;
                }
            }

            white.Deck(0, 0.002f, 0, 8.9f, 0.05f);
            for (int side = -1; side <= 1; side += 2)
            {
                white.Deck(side * 4.475f, 0.002f, 0, 0.05f, 18);
                white.Deck(0, 0.002f, side * 8.975f, 8.9f, 0.05f);
                white.Deck(0, 0.002f, side * 2.975f, 8.9f, 0.05f);
                for (int edge = -1; edge <= 1; edge += 2)
                    white.Deck(edge * 4.475f, 0.002f, side * 9.275f, 0.05f, 0.15f);
            }
        }

        // One mesh and material per finish. No primitive colliders or per-strand objects.
        private sealed class TransformBuilder
        {
            private readonly Transform root;
            private readonly Shader shader;
            private readonly List<Batch> batches = new List<Batch>();

            public TransformBuilder(Transform root, Shader shader)
            {
                this.root = root;
                this.shader = shader;
            }

            public Batch Paint(string name, int rgb, int finish = 0, float light = 1)
            {
                var material = new Material(shader) { name = name, enableInstancing = true };
                Color color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
                material.SetColor("_BaseColor", color);
                material.SetFloat("_Finish",finish);
                material.SetFloat("_Light",light);
                var batch = new Batch(material);
                batches.Add(batch);
                return batch;
            }

            public void Build()
            {
                foreach (Batch batch in batches) batch.Build(root);
            }
        }

        private sealed class Batch
        {
            private readonly Material material;
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<int> triangles = new List<int>();

            public Batch(Material material) => this.material = material;

            public void Deck(float x, float y, float z, float width, float depth)
            {
                Face(new Vector3(x, y, z), Vector3.forward * (depth / 2), Vector3.right * (width / 2));
            }

            public void Box(float x, float y, float z, float w, float h, float d)
            {
                Vector3 p = new Vector3(x, y, z);
                Vector3 a = Vector3.right * (w / 2), b = Vector3.up * (h / 2), c = Vector3.forward * (d / 2);
                Face(p + a, b, c);
                Face(p - a, c, b);
                Face(p + b, c, a);
                Face(p - b, a, c);
                Face(p + c, a, b);
                Face(p - c, b, a);
            }

            public void Beam(Vector3 start,Vector3 end,float width,float depth)
            {
                var d=(end-start)*.5f;
                var p=(start+end)*.5f;
                var a=Vector3.Cross(d.normalized,Mathf.Abs(d.normalized.z)>.95f ? Vector3.up : Vector3.forward).normalized;
                var b=Vector3.Cross(d.normalized,a)*(.5f*depth);
                a*=.5f*width;
                Face(p+a,b,d); Face(p-a,d,b);
                Face(p+b,d,a); Face(p-b,a,d);
                Face(p+d,a,b); Face(p-d,b,a);
            }

            public void Tube(float x,float bottom,float y,float r,int sides=16)
            {
                float height=y-bottom;
                for (int j=0;j<sides;j++)
                {
                    float a=j*(Mathf.PI*2/sides), b=(j+1)*(Mathf.PI*2/sides);
                    var p=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a))*r;
                    var q=new Vector3(Mathf.Cos(b),0,Mathf.Sin(b))*r;
                    Face(new Vector3(x,bottom+height*.5f,0)+(p+q)*.5f,Vector3.up*height*.5f,(q-p)*.5f);
                }
                Box(x,y,0,r*1.53f,.01f,r*1.53f);
            }

            private void Face(Vector3 p, Vector3 a, Vector3 b)
            {
                int i = vertices.Count;
                vertices.Add(p - a - b);
                vertices.Add(p + a - b);
                vertices.Add(p + a + b);
                vertices.Add(p - a + b);
                triangles.Add(i);
                triangles.Add(i + 1);
                triangles.Add(i + 2);
                triangles.Add(i);
                triangles.Add(i + 2);
                triangles.Add(i + 3);
            }

            public void Build(Transform root)
            {
                var mesh = new Mesh { name = material.name };
                if (vertices.Count>65534) mesh.indexFormat=IndexFormat.UInt32;
                mesh.SetVertices(vertices);
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateNormals();
                mesh.UploadMeshData(true);
                var part = new GameObject(material.name);
                part.transform.SetParent(root, false);
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = part.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
        }
    }
}
