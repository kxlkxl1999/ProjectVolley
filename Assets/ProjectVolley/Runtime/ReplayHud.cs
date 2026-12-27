using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectVolley
{
    /// <summary>Replay overlay. The player owns the clock, playback state and camera.</summary>
    internal sealed class ReplayHud
    {
        private readonly Font font;
        private GUIStyle style;
        private readonly GUIContent content = new GUIContent();
        private bool dragging;
        private int lastFrame = -2;

        private static readonly Color Panel = new Color32(10, 27, 44, 239);
        private static readonly Color Track = new Color32(66, 91, 112, 255);
        private static readonly Color Slate = new Color32(186, 207, 219, 255);
        private static readonly Color Mint = new Color32(97, 237, 202, 255);
        private static readonly Color Launch = new Color32(127, 195, 255, 255);
        private static readonly Color Contact = new Color32(255, 200, 84, 255);
        private static readonly Color Landing = new Color32(255, 140, 119, 255);
        private static readonly Color White = Color.white;
        private static float Scale => Mathf.Min(Screen.width / 1280f, Screen.height / 720f);

        // Use the same logical screen coordinates for drawing and for mouse hit testing.
        private static Rect Timeline(float width, float height) =>
            new Rect(48, height - 77, width - 96, 6);

        private static bool Pointer(Rect track, float scale, out float position)
        {
            position = 0;
            if (Mouse.current == null || scale <= 0) return false;
            Vector2 point = Mouse.current.position.ReadValue();
            point.y = Screen.height - point.y;
            point /= scale;
            position = Mathf.InverseLerp(track.xMin, track.xMax, point.x);
            // Enlarge the target beyond the drawn line, including both endpoints.
            return point.x >= track.xMin - 10 && point.x <= track.xMax + 10 &&
                   Mathf.Abs(point.y - track.center.y) <= 17;
        }

        public bool TryScrub(out float normalized)
        {
            normalized = 0;
            var mouse = Mouse.current;
            float scale = Scale;
            if (mouse == null || scale <= 0 || mouse.rightButton.isPressed)
            {
                dragging = false;
                return false;
            }
            // Forget a drag if the replay was closed or a feedback dialog interrupted it.
            if (Time.frameCount - lastFrame > 1) dragging = false;
            lastFrame = Time.frameCount;
            Rect track = Timeline(Screen.width / scale, Screen.height / scale);
            bool over = Pointer(track, scale, out float value);
            var button = mouse.leftButton;
            if (button.wasPressedThisFrame) dragging = over;
            if (!dragging) return false;
            dragging = button.isPressed;
            if (!dragging && !button.wasReleasedThisFrame) return false;
            normalized = value;
            return true;
        }

        private static void Fill(float x, float y, float width, float height, Color colour)
        {
            if (width <= 0) return;
            GUI.color = colour;
            GUI.DrawTexture(new Rect(x, y, width, height), Texture2D.whiteTexture);
            GUI.color = White;
        }

        private void Label(float x, float y, float width, string text, int size, Color colour,
            TextAnchor align = TextAnchor.MiddleLeft)
        {
            style.alignment = align;
            style.fontSize = size;
            style.normal.textColor = colour;
            content.text = text;
            while (style.fontSize > 13 && style.CalcSize(content).x > width)
                style.fontSize--;
            GUI.Label(new Rect(x, y, width, 28), content, style);
        }

        public void Draw(ReplayPlayer replay, string notice)
        {
            float scale = Scale;
            if (scale <= 0) return;
            if (style == null)
                style = new GUIStyle { font = font, clipping = TextClipping.Clip, wordWrap = false };
            var matrix = GUI.matrix;
            var tint = GUI.color;
            float w = Screen.width / scale, h = Screen.height / scale;
            try
            {
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
                Fill(22, 18, 370, 72, Panel);
                Fill(22, 18, 4, 72, Mint);
                Label(42, 25, 330, replay.Title, 19, White);
                string state = replay.Playing ? "播放中" : "已暂停";
                Label(42, 54, 330, $"回放   /   {state}   {replay.Speed:0.###}×     {replay.Result}", 15, Mint);

                Fill(w - 446, 18, 424, 72, Panel);
                bool hands = replay.Mode == "手部特写";
                Label(w - 428, 25, 180, hands ? "手部特写" : $"Tab   {replay.Mode}", 17, Mint);
                Label(w - 254, 25, 214, "按住右键转向     滚轮缩放", 15, White, TextAnchor.MiddleRight);
                Label(w - 428, 54, 108, hands ? "G  退出特写" : "G  手部特写", 15, Mint);
                string travel = hands ? "Tab  切换机位      H  隐藏界面" : replay.Mode == "自由飞行"
                    ? "WASD  移动    Q / E  升降    Shift  加速"
                    : "WASD  自由飞行      H  隐藏界面";
                Label(w - 324, 54, 284, travel, 15, Slate, TextAnchor.MiddleRight);
                if (!string.IsNullOrWhiteSpace(notice))
                {
                    Fill(410, 24, w - 874, 42, Panel);
                    Label(420, 31, w - 894, notice, 16, Mint, TextAnchor.MiddleCenter);
                }
                else if (replay.Contact >= 0 && Mathf.Abs(replay.Time-replay.Contact) < .17f)
                {
                    var r = replay.Report;
                    Fill(410, 24, w - 874, 42, Panel);
                    Label(420,31,w-894,
                        $"{r.bodyPart}触球    {r.incoming.magnitude:0.0} → {r.outgoing.magnitude:0.0} m/s",
                        16,Contact,TextAnchor.MiddleCenter);
                }
                DrawTimeline(replay, w, h, scale);
            }
            finally
            {
                GUI.matrix = matrix;
                GUI.color = tint;
            }
        }

        public ReplayHud(Font font) => this.font = font;

        private void DrawTimeline(ReplayPlayer replay, float w, float h, float scale)
        {
            float duration = Mathf.Max(0, replay.Duration);
            float time = Mathf.Clamp(replay.Time, 0, duration);
            Rect bar = Timeline(w, h);
            float y = bar.center.y;
            float X(float seconds) => Mathf.Lerp(bar.xMin, bar.xMax, Mathf.InverseLerp(0, duration, seconds));
            float head = X(time);
            bool hover = Pointer(bar, scale, out float target);

            Fill(22, h - 133, w - 44, 115, Panel);
            Label(44, y - 51, 218, $"{time:0.000}  /  {duration:0.000} s", 19, White);
            Label(w - 515, y - 50, 270, $"球速 {replay.BallSpeed:0.0} m/s     球高 {replay.Height:0.00} m",
                16, Slate, TextAnchor.MiddleRight);
            Label(w - 227, y - 50, 182, (hover || dragging) ? $"定位至  {target * duration:0.000} s" :
                "左键点击或拖动定位", 15, Mint, TextAnchor.MiddleRight);

            Fill(bar.x, bar.y, bar.width, bar.height, Track);
            Fill(bar.x, bar.y, head - bar.x, bar.height, Mint);
            // Fixed legend slots keep labels apart even when events happen in the same frame.
            void Mark(float labelX, string key, float seconds, Color colour, float offset)
            {
                bool exists = seconds >= 0 && seconds <= duration + .001f;
                string stamp = exists ? $"{seconds:0.000} s" : "—";
                Label(labelX, y - 50, 142, $"{key}  {stamp}", 15, exists ? colour : Slate);
                if (!exists) return;
                float x = X(seconds);
                Fill(x - 1.5f, y - 10, 3, 20, colour);
                Fill(x - 5, y + offset - 2, 10, 4, colour);
            }
            Mark(257, "喂球", replay.Launch, Launch, -10);
            Mark(392, "触球", replay.Contact, Contact, 0);
            Mark(527, "落地", replay.Landing, Landing, 10);
            if (replay.FirstNet>=0) Mark(662, "触网", replay.FirstNet, Mint, 6);
            if (hover && !dragging) Fill(bar.x + bar.width * target - 1, y - 10, 2, 20, Slate);
            Fill(head - 2, y - 13, 4, 26, White);
            Fill(head - 5, y - 16, 10, 4, White);

            string seek = replay.Contact >= 0 ? "C   到触球" : replay.Landing >= 0 ? "C   到落地" : "";
            if (replay.FirstNet>=0) seek+="    J   触网特写";
            Label(44, y + 17, 620, $"空格   {(replay.Playing ? "暂停" : "播放")}      左右键   逐帧      F   变速      Home   重播      {seek}", 16, White);
            Label(w - 570, y + 17, 295, "B   暂停并记录本帧反馈", 15, Mint, TextAnchor.MiddleRight);
            Label(w - 260, y + 17, 215, replay.ArchivedId == null ? "V / Esc   返回训练" : "V / Esc   返回存档", 16, White, TextAnchor.MiddleRight);
        }
    }
}
