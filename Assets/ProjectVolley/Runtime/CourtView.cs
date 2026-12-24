using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectVolley
{
    /// <summary>Visual geometry only. Court centre is the origin, with the net on Z = 0.</summary>
    public static class CourtView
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
            var surround = court.Paint("Turquoise surround", 0x259993);
            var white = court.Paint("Painted lines", 0xFFF9E9);
            var maple = new[]
            {
                court.Paint("Maple", 0xE59A52), court.Paint("Honey", 0xEBA55C),
                court.Paint("Amber", 0xE8A057)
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

        private static void Net(TransformBuilder court)
        {
            var cord = court.Paint("Net cords", 0x203039);
            var tape = court.Paint("Canvas tape", 0xFCFAEF);
            var pad = court.Paint("Post padding", 0x176582);
            var red = court.Paint("Antenna stripes", 0xE94137);
            for (int i = -48; i <= 48; i++)
                cord.Box(i * 0.1f, 1.93f, 0, 0.008f, 0.92f, 0.008f);
            for (int i = -4; i <= 4; i++)
                cord.Box(0, 1.93f + i * 0.1f, 0, 9.6f, 0.008f, 0.008f);
            tape.Box(0, 2.395f, 0, 9.6f, 0.07f, 0.022f);
            tape.Box(0, 1.455f, 0, 9.6f, 0.05f, 0.018f);
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 5.2f;
                pad.Box(x, 1.05f, 0, 0.27f, 2.1f, 0.27f);
                tape.Box(x, 1.96f, 0, 0.274f, 0.055f, 0.274f);
                cord.Box(x, 2.33f, 0, 0.09f, 0.46f, 0.09f);
                cord.Box(side * 5, 2.4f, 0, 0.4f, 0.016f, 0.016f);
                cord.Box(side * 5, 1.46f, 0, 0.4f, 0.012f, 0.012f);
                tape.Box(side * 4.5f, 1.93f, 0, 0.05f, 0.96f, 0.024f);
                for (int i = 0; i < 8; i++)
                    (i % 2 == 0 ? tape : red).Box(side * 4.5f, 2.48f + i * 0.1f, 0, 0.022f, 0.1f, 0.022f);
            }
        }

        private static void Hall(TransformBuilder court)
        {
            var wall = court.Paint("Plaster", 0xA9BEC1);
            var steel = court.Paint("Steel", 0x365264);
            var panel = court.Paint("Wall pads", 0x296467);
            var end = court.Paint("End walls", 0x486A78);
            var wood = court.Paint("Cedar", 0xB4764F);
            var glass = court.Paint("Clerestory", 0xACDFE6, 0.7f);
            var trim = court.Paint("Window frames", 0xE1E3D9);
            var roof = court.Paint("Roof", 0x67828B);
            roof.Box(0, 10.1f, 0, 23.4f, 0.2f, 32.4f);
            for (int bay = -4; bay <= 4; bay++)
                steel.Box(0, 9.69f, bay * 4, 23, 0.62f, 0.2f);

            for (int side = -1; side <= 1; side += 2)
            {
                // Keep the end wall behind the ball matte and uninterrupted at eye level.
                end.Box(0, 5, side * 16.1f, 23.4f, 10.2f, 0.2f);
                panel.Box(0, 1.04f, side * 15.9f, 23, 2.16f, 0.2f);
                wood.Box(0, 2.17f, side * 15.87f, 23, 0.1f, 0.26f);
                for (int i = -2; i <= 2; i++)
                    if (i != 0) steel.Box(i * 4.6f, 6, side * 15.91f, 0.2f, 7.55f, 0.18f);
                for (int wing = -1; wing <= 1; wing += 2)
                {
                    float x = wing * 7;
                    steel.Box(x, 1.48f, side * 15.72f, 2.6f, 3, 0.24f);
                    for (int leaf = -1; leaf <= 1; leaf += 2)
                    {
                        wood.Box(x + leaf * 0.61f, 1.4f, side * 15.55f, 1.18f, 2.82f, 0.12f);
                        glass.Box(x + leaf * 0.61f, 2.1f, side * 15.47f, 0.73f, 0.64f, 0.06f);
                    }
                }

                wall.Box(side * 11.6f, 5, 0, 0.2f, 10.2f, 32);
                panel.Box(side * 11.38f, 1.04f, 0, 0.24f, 2.16f, 32);
                wood.Box(side * 11.35f, 2.17f, 0, 0.3f, 0.1f, 32);
                for (int bay = -4; bay < 4; bay++)
                {
                    float z = bay * 4 + 2;
                    steel.Box(side * 11.4f, 5.92f, z - 2, 0.2f, 7.4f, 0.24f);
                    trim.Box(side * 11.44f, 6.75f, z, 0.12f, 3.5f, 3.52f);
                    for (int pane = -1; pane <= 1; pane++)
                        glass.Box(side * 11.35f, 6.75f, z + pane * 1.12f, 0.08f, 3.25f, 1.03f);
                    trim.Box(side * 11.29f, 7.46f, z, 0.08f, 0.08f, 3.45f);
                    wood.Box(side * 11.26f, 4.98f, z, 0.42f, 0.12f, 3.58f);
                }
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

            public Batch Paint(string name, int rgb, float glow = 0.24f)
            {
                var material = new Material(shader) { name = name, enableInstancing = true };
                Color color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
                material.SetColor("_BaseColor", color);
                material.SetFloat("_Smoothness", 0.16f);
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color.linear * glow);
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
