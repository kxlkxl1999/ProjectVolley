using UnityEngine;

namespace ProjectVolley
{
    internal sealed class TrainingHud
    {
        private readonly Font font;
        private GUIStyle style;
        private static readonly Color Dark = new Color32(10, 27, 44, 231);
        private static readonly Color Mint = new Color32(97, 237, 202, 255);
        private static readonly Color Yellow = new Color32(255, 200, 84, 255);
        private static readonly Color Slate = new Color32(186, 207, 219, 255);
        private static readonly Color White = Color.white;
        public bool Help;
        public TrainingHud(Font font) => this.font = font;

        private static void Block(float x, float y, float w, float h, Color c)
        {
            GUI.color = c;
            GUI.DrawTexture(new Rect(x, y, w, h), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        private void Text(float x, float y, float w, string value, int size, Color color, bool centre = false)
        {
            style.fontSize = size;
            style.alignment = centre ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
            style.normal.textColor = color;
            GUI.Label(new Rect(x, y, w, 30), value, style);
        }

        public void Draw(TrainingTrial trial, string camera, bool auto, bool slow, string notice)
        {
            if (style == null) style = new GUIStyle { font = font, clipping = TextClipping.Clip };
            float scale = Mathf.Min(Screen.width / 1220f, Screen.height / 708f);
            if (scale <= 0) return;
            float w = Screen.width / scale, h = Screen.height / scale;
            var matrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            var p = trial.Player;
            var r = trial.Report;
            float mid = w / 2;
            Block(22, 20, 290, 74, Dark);
            Block(22, 20, 4, 74, Mint);
            Text(42, 24, 255, $"训练场     /     {r.drill}     ·     #{r.number:00}", 14, Mint);
            Text(41, 53, 132, r.title, 21, White);
            Text(168, 54, 141, camera, 15, Slate);
            Block(w - 284, 20, 262, 74, Dark);
            Text(w-266, 24, 240, $"Q   {r.mode}      G   {(auto ? "连续" : "单球")}      {(slow ? "0.25×" : "1.0×")}", 15, Mint);
            string motion = p.Charging ? "屈膝" : !p.Grounded ? "腾空" : p.Active ? "并臂" :
                p.Speed > 3.3f ? "冲刺" : p.Speed > 0.1f ? "移动" : "站立";
            Text(w-266, 54, 245, $"{motion}    {p.Speed:F1} m/s    跳高 {100 * p.LastRise:0} cm", 15, White);

            if (p.Charging)
            {
                Block(mid-82,h-138,164,7,Dark);
                Block(mid-82,h-138,164*p.Charge,7,Yellow);
            }
            string hint = "";
            if (notice.Length > 0) hint = notice;
            else if (trial.Clock < 0) hint = $"准备发球     {Mathf.CeilToInt(-trial.Clock)}";
            else if (trial.Tracking && trial.Easy) hint = trial.Remaining < 0.43f && trial.Remaining > 0
                ? "左键   垫球" : "看球，靠近时点左键";
            else if (r.passed && r.landed && r.measuredAtSetter)
                hint = $"{r.result}   ·   最高 {r.passApex:F2} m   ·   距网 {Mathf.Abs(r.setterCrossing.z):F2} m";
            else if (r.contacted) hint = r.passed ? $"{r.result}    ·    触球高度 {r.contactPoint.y:F2} m" : r.result;
            else if (r.landed) hint = r.presses == 0 ? "未接到    ·    试试在触球前按左键" :
                r.clickTime < r.predictedTime - (trial.Easy ? 0.72f : 0.26f) ? "出手偏早    ·    再晚一点" :
                r.clickTime > r.predictedTime ? "出手偏晚    ·    提早并臂" : "没碰到球    ·    试试调整脚步";
            if (hint.Length > 0 && !Help)
            {
                Block(mid-166,23,332,41,Dark);
                Text(mid-160,28,320,hint,16,r.passed || notice.Length>0 ? Mint : Yellow,true);
            }

            // Leave the forearms and wrists visible in the middle of the frame.
            Block(22,h-85,399,64,Dark);
            Text(40,h-83,374,"WASD   移动     Shift   助跑     空格   松开起跳",15,White);
            Text(40,h-54,374,"左键   垫球      1–4   换球      R   重发      E   原地喂球",14,Slate);
            Block(w-436,h-85,414,64,Dark);
            Text(w-418,h-83,228,"Tab   换视角       F   慢放",15,White);
            Text(w-418,h-54,228,"H   训练说明       Esc   退出",14,Slate);
            Block(w-187,h-73,148,40,Mint);
            Text(w-187,h-68,148,"B    本球反馈",17,Dark,true);

            if (Help)
            {
                Block(mid - 305, h/2 - 149, 610, 298, Dark);
                Block(mid - 305, h/2 - 149, 610, 3, Mint);
                float x = mid - 276, y = h / 2 - 124;
                Text(x,y,540,"接球训练    /    H  收起",22,Mint);
                Text(x,y+46,560,"1   正面垫球        2   网前短吊        3   左移        4   右移",17,White);
                Text(x,y+83,562,"鼠标观察，来球自动跟踪。接近前点一下左键，双臂会短暂并拢。",16,White);
                Text(x,y+116,562,"按住空格蓄力，松开起跳。助跑后可跳得更高，空中保留惯性。",16,White);
                Text(x,y+149,562,"Pro 在触球前左右微调线路，前推送力、后拉卸力。",16,White);
                Text(x,y+182,562,"R 重置站位重发，E 保留站位重发。B 暂停并记录文字或语音。",16,White);
                Text(x,y+222,562,"本阶段练习移动和双臂垫球。无限体力，暂不包含扑救和扣球。",15,Yellow);
            }
            GUI.matrix = matrix;
        }
    }
}
