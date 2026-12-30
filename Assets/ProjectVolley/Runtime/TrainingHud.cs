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

        public void Draw(TrainingTrial trial, string camera, bool auto, bool slow, string notice, ReplayPlayer replay, FlightGuide guide)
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
            Text(42, 24, 255, $"第 {r.round} 轮    /    {r.drill}    ·     #{r.number:00}", 14, Mint);
            Text(41, 53, 145, r.title, 19, White);
            Text(187, 54, 116, trial.Refeeding ? "存档来球" : camera, 15, Slate);
            Block(w - 284, 20, 262, 74, Dark);
            Text(w-266, 24, 240, $"Q   {r.mode}      G   {(auto ? "连续" : "单球")}      {(slow ? "0.25×" : "1.0×")}", 15, Mint);
            string motion = p.Charging ? "屈膝" : p.Pushing ? "蹬地" : !p.Grounded ? "腾空" : p.Active ? "并臂" :
                p.Speed > 3.3f ? "冲刺" : p.Speed > 0.1f ? "移动" : "站立";
            Text(w-266, 54, 245, $"{motion}    {p.Speed:F1} m/s    跳高 {100 * p.LastRise:0} cm", 15, White);

            if (trial.Easy && !trial.IsServe && trial.Drill!=Drill.Head && trial.Drill!=Drill.Chest)
            {
                Block(w-284,96,262,30,Dark);
                Text(w-266,96,238,guide.Label,14,guide.Green ? Mint : White);
            }
            string hint = "";
            if (notice.Length > 0) hint = notice;
            else if (trial.NetTest && r.landed) hint = (r.contacted ? r.result : "触网落地")+"    V 回放  ·  J 触网特写";
            else if (trial.IsNet && r.landed) hint = trial.NetHint();
            else if (!r.contacted && !r.landed) hint = trial.Guidance();
            else if (r.landed && !r.contacted && (trial.IsDive || trial.IsNet || trial.IsServe))
                hint = $"未击中  ·  {r.action}  ·  R 重试";
            else if (r.landed && r.passed && (trial.IsNet || trial.IsServe))
                hint = $"{r.result}   ·   落点距网 {Mathf.Abs(r.landingCenter.z):F2} m";
            else if (r.passed && r.landed && r.measuredAtSetter)
                hint = $"{r.result}   ·   最高 {r.passApex:F2} m   ·   距网 {Mathf.Abs(r.setterCrossing.z):F2} m";
            else if (r.contacted) hint = r.passed ? $"{r.result}    ·    触球高度 {r.contactPoint.y:F2} m" : r.result;
            else if (r.landed) hint = r.presses == 0 ? "未接到    ·    试试在触球前按左键" :
                r.clickTime < r.predictedTime - PlayerMotor.ReceiveHold(trial.Easy) ? "出手偏早    ·    再晚一点" :
                r.clickTime > r.predictedTime ? "出手偏晚    ·    提早并臂" : "没碰到球    ·    试试调整脚步";
            if (hint.Length > 0 && !Help)
            {
                Block(mid-216,23,432,41,Dark);
                Text(mid-210,28,420,hint,16,r.passed || notice.Length>0 ? Mint : Yellow,true);
            }

            if (trial.IsSet && !trial.SetterLocked && !r.contacted && !r.landed && !Help)
                Block(mid-2,h*.5f-2,4,4,White);

            // Leave the forearms and wrists visible in the middle of the frame.
            Block(22,h-85,399,64,Dark);
            Text(40,h-83,374,"M  技术清单     P  上一项     N  下一项     I  球员",15,White);
            Text(40,h-54,374,"WASD   移动     R   重发     E   原位     Q   难度",14,Slate);
            Block(w-436,h-85,414,64,Dark);
            string replayKey = replay.IsCurrent(r) ? "V   回放本球" : replay.Available ? "V   回放上一球" : "V   回放";
            Text(w-418,h-83,118,replayKey,15,replay.Available ? Yellow : Slate);
            Text(w-295,h-83,105,"F   慢放",15,White);
            Text(w-418,h-54,228,"Tab 视角   L 存档   H 帮助   Esc 退出",14,Slate);
            Block(w-187,h-73,148,40,Mint);
            Text(w-187,h-68,148,"B    本球反馈",17,Dark,true);

            if (Help)
            {
                Block(mid - 305, h/2 - 149, 610, 298, Dark);
                Block(mid - 305, h/2 - 149, 610, 3, Mint);
                float x = mid - 276, y = h / 2 - 124;
                Text(x,y,558,$"{r.drill}   /   {r.title}        H  收起",22,Mint);
                Text(x,y+40,560,trial.Item.Feed,17,White);
                Text(x,y+74,560,trial.IsAttack && trial.Easy ?
                    "Shift + W 助跑，点按空格起跳。空中左键扣球、右键轻吊。" :
                    trial.IsAttack ? "Shift + W 助跑，末步按空格起跳。空中左扣右吊。" :
                    trial.Item.Controls,16,White);
                Text(x,y+108,560,trial.Item.Focus,16,Yellow);
                Text(x,y+146,560,trial.IsSet ? "1 / 2 / 3 / 4 / 6 选位置，7 二次进攻。锁定前右键点地或滚轮切换。" :
                    trial.IsServe ? "跳发可原地或助跑。左键抛球锁定步速，空格起跳，空中左键发球。" :
                    trial.IsAttack && trial.Easy ? "Y 开关辅助线。白线看走位，绿线可微调到位。点按空格，末步辅助起跳。" :
                    trial.IsAttack ? "按下空格后先下沉再蹬地。助跑速度影响高度，长按只跳一次。" :
                    trial.IsDive ? "鱼跃先按空格起扑，空中点左键。极低远球用手背，侧扑用 A 或 D。" :
                    "Shift 助跑，按空格起跳，长按只跳一次。Q 切模式，Pro 在触球前微调。",15,Slate);
                Text(x,y+180,560,"M 返回清单，P / N 换项目。R 重置，E 保持站位，G 连续。",15,Slate);
                Text(x,y+217,560,"V 回放，C 定位触球。B 保存反馈与轨迹，L 查看本机存档。",15,Mint);
            }
            GUI.matrix = matrix;
        }
    }
}
