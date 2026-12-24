using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectVolley
{
    // No drag, spin, contact response or input assistance. This fixture is the reference
    // for the dynamic simulation, and stops at first ground contact.
    public sealed class FeedPreview : MonoBehaviour
    {
        public AthleteProfile athlete;
        public Shader courtShader;
        public Camera view;
        public const float Radius = 0.105f;
        public const double FlightTime = 0.8;

        private Transform ball;
        private Material skin;
        private Texture2D panels;
        private Font hud;
        private bool sideView;
        private bool slow;
        private double elapsed = -1.2;
        private int repetition = 1;

        public static Vector3 Sample(double seconds)
        {
            double t = Math.Min(FlightTime, Math.Max(0d, seconds));
            return new Vector3(0f, (float)CalibrationMath.Position(3, 0.30525, -9.81, t),
                (float)CalibrationMath.Position(1, -4.375, 0, t));
        }

        private void Awake()
        {
            CourtView.Create(transform, courtShader);
            hud = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei" }, 16);
            SetCamera();
            var obj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            obj.name = "DEF-001 • Reference ball";
            obj.GetComponent<Collider>().enabled = false;
            ball = obj.transform;
            ball.SetParent(transform, false);
            ball.localScale = Vector3.one * (2f * Radius);
            ball.position = Sample(0);
            ball.rotation = Quaternion.Euler(14, 45, -32);
            panels = MakePanels();
            skin = new Material(courtShader);
            skin.SetTexture("_BaseMap", panels);
            skin.SetFloat("_Smoothness", 0.26f);
            obj.GetComponent<Renderer>().sharedMaterial = skin;
            Debug.Log("DEF-001 ready. Ground contact at t=0.800 s, world z=-2.50 m.");
        }

        private void SetCamera()
        {
            view.transform.position = sideView
                ? new Vector3(8.6f, 2.1f, -3.3f)
                : new Vector3(0f, athlete.height - 0.20f, -5f);
            view.transform.LookAt(sideView ? new Vector3(0f, 1.5f, -1.25f) : new Vector3(0f, 1f, 0f));
            view.fieldOfView = sideView ? 36f : 65f;
            view.nearClipPlane = 0.05f;
        }

        internal void Replay()
        {
            elapsed = -0.35;
            repetition++;
            ball.position = Sample(0);
        }

        internal void SwitchCamera()
        {
            sideView = !sideView;
            SetCamera();
        }

        private void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.rKey.wasPressedThisFrame) Replay();
                if (keyboard.tabKey.wasPressedThisFrame) SwitchCamera();
                if (keyboard.fKey.wasPressedThisFrame) slow = !slow;
                if (keyboard.escapeKey.wasPressedThisFrame && !Application.isEditor) Application.Quit();
            }
            if (elapsed >= FlightTime) return;
            elapsed = Math.Min(FlightTime, elapsed + Time.deltaTime * (elapsed < 0 || !slow ? 1d : 0.25));
            ball.position = Sample(elapsed);
            if (elapsed >= FlightTime)
                Debug.Log($"DEF-001 #{repetition} · t={elapsed:F3} · centre={ball.position:F3}");
        }

        private static Texture2D MakePanels()
        {
            const int w = 256, h = 128;
            var map = new Texture2D(w, h, TextureFormat.RGBA32, true);
            var pixels = new Color32[w * h];
            Color32[] palette = {new Color32(255,203,35,255), new Color32(25,70,171,255),
                                 new Color32(255,251,237,255)};
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float v = (y + 0.5f) / h;
                float u = (x + 0.5f) / w;
                float panel = 6f * u + 0.84f * Mathf.Sin(v * Mathf.PI);
                pixels[y * w + x] = panel % 1f < 0.025f
                    ? new Color32(19,53,97,255) : palette[Mathf.FloorToInt(panel) % palette.Length];
            }
            map.SetPixels32(pixels);
            map.Apply(true, true);
            return map;
        }

        private void OnGUI()
        {
            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1200f, Screen.height / 675f), 0.6f, 2f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            float h = Screen.height / scale;
            float w = Screen.width / scale;
            var style = new GUIStyle(GUI.skin.label) {font = hud, fontSize = 15, alignment = TextAnchor.MiddleLeft};
            style.normal.textColor = Color.white;
            var phase = elapsed < 0 ? "准备" : elapsed >= FlightTime ? "已落地" : "飞行中";
            GUI.color = new Color(0.04f, 0.105f, 0.18f, 0.91f);
            GUI.DrawTexture(new Rect(20, 20, 250, 67), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(20, h - 57, Mathf.Min(446, w - 40), 37), Texture2D.whiteTexture);
            GUI.color = new Color(0.99f, 0.80f, 0.24f);
            GUI.DrawTexture(new Rect(20, 20, 4, 67), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(37, 28, 230, 22), $"DEF-001    /    短吊球 · {phase}", style);
            GUI.Label(new Rect(37, 54, 230, 22),
                $"#{repetition:00}     {Math.Max(elapsed, 0):F3} s     {(slow ? "0.25x" : "1.00x")}", style);
            GUI.Label(new Rect(36, h-52, 430, 27), "R   重新喂球        Tab   切换视角        F   慢放        Esc   退出", style);
        }

        private void OnDestroy()
        {
            if (skin != null) Destroy(skin);
            if (panels != null) Destroy(panels);
            if (hud != null) Destroy(hud);
        }
    }
}
