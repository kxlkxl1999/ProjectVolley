using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectVolley
{
    internal sealed partial class TrainingTrial
    {
        // Legacy notes did not include the input stream. Recreate only the feed,
        // using the original v0.3 air settings and the current contact solver.
        internal void UseRecordedFeed(TrialReport source, bool reset)
        {
            bool air = source.recordedLaunch ? source.feedDrag : !IsDive && Drill != Drill.Short;
            var r = Report;
            r.randomSeed = source.randomSeed;
            r.feedOrigin = source.feedOrigin;
            r.feedVelocity = source.feedVelocity;
            r.predictedTime = source.predictedTime;
            r.adjustmentStart = source.adjustmentStart;
            r.feedDrag = air;
            Refeeding = true;
            if (reset)
            {
                r.trialStart = Player.Feet = source.trialStart;
                if (source.recordedLaunch) Player.Yaw = source.initialYaw;
                else if (IsAttack) Player.Yaw = Drill == Drill.Small ? 51 : Drill == Drill.Cross ? 32 :
                    Drill == Drill.Line ? 0 : Drill == Drill.BackAttack ? -4 : 13;
            }
            r.initialYaw = Player.Yaw;
            bodyYaw = Player.Yaw;
            if (IsServe) { HoldServiceBall(); UpdateView(); return; }
            Ball.Launch(r.feedOrigin,r.feedVelocity,Vector3.zero,air);
            var preview = new VolleyBall();
            preview.Launch(r.feedOrigin,r.feedVelocity,Vector3.zero,air);
            preview.Step(Mathf.Clamp(r.predictedTime - (IsDive ? (source.recordedLaunch ? .13f : .146f) : 0f),0,6));
            if (IsNet) netFeedPoint = preview.Position;
            else
            {
                var passTarget = preview.Position;
                stance = new Vector3(passTarget.x,0,passTarget.z-.67f);
                if (Drill == Drill.High || Drill == Drill.Head || Drill == Drill.Chest)
                    stance = PlayerMotor.Start;
            }
            UpdateView();
        }
    }

    internal sealed class ArchiveMenu
    {
        [Serializable] internal sealed class Note
        {
            [Serializable] internal sealed class Detail { public ReplayPlayer.Observation replay = null; }
            public TrialReport telemetry = null;
            [NonSerialized] internal ReplayPlayer.Observation view;
            public string trialId = "", savedUtc = "", text = "", audioFile = "", trajectoryFile = "";
            [NonSerialized] internal string path, stamp;
            [NonSerialized] internal int voiceNumber, voiceCount;
            internal bool Playable => path != null;
            internal bool Beach => telemetry?.drill==BeachReport.Drill;
            internal string Label => string.IsNullOrEmpty(text) ? "语音反馈" : text.Replace('\n',' ').Replace('\r',' ');
        }

        [Serializable] private sealed class ViewNote { public Note.Detail telemetry = null; }

        private const int Page = 8;
        private readonly List<Note> notes = new List<Note>();
        private int index, top;
        private string message;
        internal bool Visible { get; private set; }
        internal IEnumerable<Note> Records => notes;
        internal Note Selected => notes.Count == 0 ? null : notes[index];
        internal void Close() => Visible = false;

        private bool beachOnly;
        internal void Refresh(string folder)
        {
            var old=Selected?.path;
            Open(folder,beachOnly);
            index=Mathf.Max(0,notes.FindIndex(v=>v.path==old));
            top=Mathf.Max(0,index-Page+1);
        }
        internal void Open(string folder,bool onlySand=false)
        {
            beachOnly=onlySand;
            Visible = true;
            notes.Clear();
            message = "";
            index = top = 0;
            try
            {
                if (!Directory.Exists(folder)) return;
                foreach (var file in Directory.EnumerateFiles(folder,"*.json"))
                {
                    try
                    {
                        if (new FileInfo(file).Length > 1024*1024) continue;
                        string raw = File.ReadAllText(file);
                        var note = JsonUtility.FromJson<Note>(raw);
                        if (string.IsNullOrEmpty(note?.telemetry?.drill) || (beachOnly && !note.Beach)) continue;
                        var path = Path.ChangeExtension(file,"jsonl.gz");
                        if (Path.GetFileName(path) == note.trajectoryFile && File.Exists(path))
                            note.path = path;
                        if (note.Playable && !note.Beach) note.view = JsonUtility.FromJson<ViewNote>(raw)?.telemetry?.replay;
                        note.stamp = DateTime.TryParse(note.savedUtc,out var date)
                            ? date.ToLocalTime().ToString("MM/dd  HH:mm:ss") : "旧版";
                        notes.Add(note);
                    }
                    catch (Exception) { message = "已跳过无法识别的记录"; }
                }
                notes.Sort((a,b) => string.CompareOrdinal(b.savedUtc,a.savedUtc));
                // A ball can have several notes recorded at different replay
                // frames. Number them oldest first, independently of text notes.
                var counts = new Dictionary<string,int>();
                for (int i = notes.Count - 1; i >= 0; i--)
                {
                    var note = notes[i];
                    if (string.IsNullOrEmpty(note.audioFile) || string.IsNullOrEmpty(note.trialId)) continue;
                    counts.TryGetValue(note.trialId, out int prior);
                    note.voiceNumber = counts[note.trialId] = prior + 1;
                }
                foreach (var note in notes)
                    if (note.voiceNumber > 0) note.voiceCount = counts[note.trialId];
            }
            catch (Exception) { message = "暂时无法读取本机反馈文件夹"; }
        }

        private static float Scale => Mathf.Min(Screen.width/1280f,Screen.height/720f);
        private static Vector2 Origin => new Vector2((Screen.width-1280*Scale)/2,(Screen.height-720*Scale)/2);
        private static Vector2 Point()
        {
            if (Mouse.current == null) return new Vector2(-1,-1);
            Vector2 pos = Mouse.current.position.ReadValue();
            pos.y = Screen.height-pos.y;
            return (pos-Origin)/Scale;
        }
        private static Rect Row(int i) => new Rect(90,157+49*i,1100,46);
        private static readonly Rect Play = new Rect(958,590,232,49);
        private static readonly Rect Back = new Rect(1025,71,165,42);

        internal void Tick(FeedPreview lab)
        {
            var k = Keyboard.current;
            var m = Mouse.current;
            var pt = Point();
            bool click = m?.leftButton.wasPressedThisFrame == true;
            if (k?.escapeKey.wasPressedThisFrame == true || k?.lKey.wasPressedThisFrame == true ||
                (click && Back.Contains(pt))) { lab.CloseArchive(); return; }
            if (notes.Count == 0) return;
            int delta = k?.downArrowKey.wasPressedThisFrame == true ? 1 :
                k?.upArrowKey.wasPressedThisFrame == true ? -1 :
                k?.pageDownKey.wasPressedThisFrame == true ? Page :
                k?.pageUpKey.wasPressedThisFrame == true ? -Page : 0;
            float wheel = m?.scroll.ReadValue().y ?? 0;
            if (wheel != 0) delta = wheel > 0 ? -1 : 1;
            if (delta != 0 || click) message = "";
            index = Mathf.Clamp(index+delta,0,notes.Count-1);
            if (click)
                for (int i=0; i<Page && i+top<notes.Count; i++)
                    if (Row(i).Contains(pt)) index = i+top;
            top = Mathf.Clamp(top,Mathf.Max(0,index-Page+1),index);
            bool retry = k?.tKey.wasPressedThisFrame == true;
            if (!retry && k?.enterKey.wasPressedThisFrame != true && !(click && Play.Contains(pt))) return;
            try
            {
                if(Selected.Beach && (retry || !Selected.Playable))
                    message=Selected.Playable ? "沙排按 Enter 回到反馈时刻" : "这条沙排反馈缺少整球轨迹，原记录已保留。";
                else if (retry || !Selected.Playable)
                {
                    if (!lab.Retry(Selected.telemetry)) message = "本版本无法重发这条来球";
                }
                else lab.PlaySaved(Selected);
            }
            catch (Exception) { message = Selected.Beach ? "沙排轨迹损坏或版本不符，原记录未改动。" :
                "无法载入这份轨迹，请按 T 重试来球。原记录未改动。"; }
        }

        internal void Draw(Font font)
        {
            var old = GUI.matrix;
            var color = GUI.color;
            GUI.matrix = Matrix4x4.TRS(Origin,Quaternion.identity,new Vector3(Scale,Scale,1));
            var white = new Color32(237,245,252,255);
            var dark = new Color32(10,27,44,255);
            var tile = new Color32(21,46,64,255);
            var slate = new Color32(158,184,202,255);
            var mint = new Color32(78,225,193,255);
            var gold = new Color32(252,195,90,255);
            var style = new GUIStyle { font = font, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
            void Fill(Rect rect, Color c)
            {
                GUI.color = c;
                GUI.DrawTexture(rect,Texture2D.whiteTexture);
                GUI.color = Color.white;
            }
            void Text(float x,float y,float w,string text,int size,Color c)
            {
                style.normal.textColor = c;
                style.fontSize = size;
                GUI.Label(new Rect(x,y,w,42),text,style);
            }
            Fill(new Rect(58,48,1164,624),dark);
            Text(90,68,415,$"本版反馈    v{Application.version}",29,white);
            Text(256,72,590,$"本机   /   {notes.Count} 条      {(notes.Count>0 ? $"已选 {index+1}" : "")}",16,mint);
            Fill(Back,tile);
            Text(1056,71,132,"Esc   返回",17,white);
            Text(106,113,165,"保存时间",15,slate);
            Text(288,113,150,"轮次 / 球次",15,slate);
            Text(448,113,288,"技术项目",15,slate);
            Text(750,113,232,"结果",15,slate);
            Text(1000,113,185,"复现方式 / 本球语音",15,slate);
            for (int i=0;i<Page && i+top<notes.Count;i++)
            {
                Note n = notes[i+top];
                var t = n.telemetry;
                Rect row = Row(i);
                bool selected = i+top == index;
                Fill(row,selected ? new Color32(26,77,88,255) : tile);
                if (selected) Fill(new Rect(row.x,row.y,4,row.height),mint);
                float y = row.y+2;
                Text(106,y,165,n.stamp,16,slate);
                Text(288,y,150,$"{t.round} {(n.Beach?"局":"轮")}  /  {t.number} 球",16,white);
                Text(448,y,288,n.Beach ? t.title : $"{t.drill}    {t.title}",17,white);
                Text(750,y,232,t.result,16,slate);
                string method = n.Playable ? "逐帧轨迹" : string.IsNullOrEmpty(n.trajectoryFile) ?
                    "旧版 · 仅参数" : "轨迹缺失";
                if (n.voiceNumber > 0) method += $"   语音 {n.voiceNumber}/{n.voiceCount}";
                Text(1000,y,185,method,16,n.Playable ? mint : gold);
            }
            if (Selected != null)
            {
                Text(92,552,850,$"v{Selected.telemetry.build}    {Selected.telemetry.mode}    /    {Selected.Label}",17,white);
                Fill(Play,mint);
                Text(985,593,204,Selected.Beach ? (Selected.Playable ? "Enter    回到反馈时刻" : "缺少轨迹") :
                    Selected.Playable ? "Enter    打开回放" : "Enter    重试来球",18,dark);
            }
            else Text(430,324,540,"还没有反馈。在训练或回放里按 B 保存第一条。",19,white);
            Text(92,598,840,string.IsNullOrEmpty(message)
                ? (Selected?.Beach==true ? "↑ ↓ / 滚轮  选择     PgUp / PgDn  翻页     回放中可再按 B 记录新意见" :
                   "↑ ↓ / 滚轮  选择     PgUp / PgDn  翻页     T  按记录的来球参数重新试打") : message,16,
                string.IsNullOrEmpty(message) ? slate : gold);
            GUI.matrix = old;
            GUI.color = color;
        }
    }
}
