using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace ProjectVolley
{
    public sealed class FeedbackDialog : IDisposable
    {
        public static string DirectoryPath => Path.Combine(ReleaseInfo.Root, "Feedback");
        internal readonly string folder;
        // The ID, note header and track must always move together. The
        // editor text and uncommitted voice clips belong to the draft.
        internal readonly struct Target
        {
            internal readonly string Id, Title, Summary, Telemetry, Prompt;
            internal readonly Action<Stream> Write;

            internal Target(string id,string title,string summary,string telemetry,string prompt,Action<Stream> write)
            {
                Id=id; Title=title; Summary=summary; Telemetry=telemetry; Prompt=prompt; Write=write;
            }
        }
        private Target selected, other;
        internal string TargetId => selected.Id;
        public FeedbackDialog() : this(DirectoryPath) { }
        internal FeedbackDialog(string saveFolder) => folder = saveFolder;
        public static void Verify(string tempDirectory) => FeedbackStore.Verify(tempDirectory);
        public bool IsOpen { get; private set; }
        public string Notice => Time.realtimeSinceStartup < noticeUntil ? notice : "";

        const int Limit = 1200, MaxSeconds = 60;
        string text, composing, error, notice;
        int caret, lastCompositionFrame, channels, frequency, frames;
        bool selectAll, imeWasOn;
        float noticeUntil, startedAt;
        Keyboard keyboard;
        AudioClip clip;
        readonly List<FeedbackStore.Voice> pending = new List<FeedbackStore.Voice>();
        int savedVoices;
        static readonly Rect VoiceButton = new Rect(28, 284, 125, 40);
        static readonly Rect TargetButton = new Rect(408, 18, 212, 36);
        static readonly Rect RemoveVoiceButton = new Rect(502, 284, 118, 40);
        static readonly Rect FolderButton = new Rect(28, 400, 148, 44);
        static readonly Rect CancelButton = new Rect(326, 400, 128, 44);
        static readonly Rect SaveButton = new Rect(466, 400, 154, 44);
        static float Scale => Mathf.Min(Screen.width / 688f, Screen.height / 510f, 1.45f);
        static Vector2 Origin => new Vector2((Screen.width - 648 * Scale) / 2, (Screen.height - 470 * Scale) / 2);
        static Vector2 Pointer
        {
            get
            {
                if (Mouse.current == null) return Vector2.negativeInfinity;
                var point = Mouse.current.position.ReadValue();
                point.y = Screen.height - point.y;
                return (point - Origin) / Mathf.Max(.001f, Scale);
            }
        }
        Vector2 pressedAt;
        readonly Color panel = new Color32(12, 30, 47, 255), surface = new Color32(29, 55, 73, 255),
            aqua = new Color32(90, 230, 198, 255), orange = new Color32(255, 186, 96, 255),
            soft = new Color32(181, 204, 219, 255);

        public void Open(string trialId, string summary, string telemetryJson, string prompt = "", Action<Stream> onSave = null)
            => Open(new Target(trialId,"本球",summary,telemetryJson,prompt,onSave));

        private void CountVoices()
        {
            try { savedVoices = FeedbackStore.VoiceCount(folder, selected.Id); }
            catch (Exception) { savedVoices = -1; }
        }

        internal bool SwitchTarget()
        {
            if (!IsOpen || other.Id==null || clip!=null) return false;
            (selected,other)=(other,selected);
            CountVoices();
            return true;
        }

        internal void Open(Target current, Target prior=default)
        {
            if (IsOpen) return;
            selected=current;
            other=prior;
            text = composing = error = "";
            CountVoices();
            caret = 0;
            pressedAt = Vector2.negativeInfinity;
            selectAll = false;
            lastCompositionFrame = -1;
            noticeUntil = 0f;
            IsOpen = true;
            keyboard = Keyboard.current;
            if (keyboard != null)
            {
                imeWasOn = keyboard.imeSelected.isPressed;
                keyboard.onTextInput += InputCharacter;
                keyboard.onIMECompositionChange += Compose;
                keyboard.SetIMEEnabled(true);
            }
            Application.focusChanged += OnFocus;
        }

        void OnFocus(bool focused)
        {
            pressedAt = Vector2.negativeInfinity;
            if (!focused && clip != null) StopRecording(true);
            if (focused) keyboard?.SetIMEEnabled(true);
        }

        void Compose(IMECompositionString value)
        {
            composing = value.ToString();
            lastCompositionFrame = Time.frameCount;
        }

        void Insert(string content)
        {
            if (selectAll) { text = ""; caret = 0; selectAll = false; }
            int length = Math.Min(content.Length, Limit - text.Length);
            if (length <= 0) return;
            text = text.Insert(caret, content.Substring(0, length));
            caret += length;
        }

        void InputCharacter(char ch)
        {
            if (!IsOpen || keyboard.ctrlKey.isPressed || char.IsControl(ch)) return;
            Insert(ch.ToString());
        }

        public void Tick()
        {
            if (!IsOpen) return;
            if (clip != null)
            {
                try
                {
                    frames = Mathf.Max(frames, Microphone.GetPosition(null));
                    float elapsed = Time.realtimeSinceStartup - startedAt;
                    if (frames >= MaxSeconds * frequency || elapsed > MaxSeconds + 1 ||
                        (elapsed > 2f && (frames == 0 || !Microphone.IsRecording(null)))) StopRecording(true);
                }
                catch (Exception) { StopRecording(false); error = "录音设备不可用，仍可保存文字。"; }
            }
            // Use the same Input System as gameplay, including on Windows players
            // built with the legacy input backend disabled.
            var mouse = Mouse.current;
            if (mouse != null && Application.isFocused)
            {
                if (mouse.leftButton.wasPressedThisFrame) pressedAt = Pointer;
                if (mouse.leftButton.wasReleasedThisFrame)
                {
                    var release = Pointer;
                    bool Click(Rect b) => b.Contains(pressedAt) && b.Contains(release);
                    if (Click(CancelButton)) { Dispose(); return; }
                    if (Click(SaveButton)) { Save(); return; }
                    if (Click(TargetButton) && SwitchTarget()) return;
                    if (Click(VoiceButton))
                    {
                        if (clip != null) StopRecording(true);
                        else StartRecording();
                    }
                    if (clip == null && pending.Count > 0 && Click(RemoveVoiceButton))
                    {
                        pending.RemoveAt(pending.Count - 1);
                        error = "";
                    }
                    if (Click(FolderButton))
                    {
                        try
                        {
                            Directory.CreateDirectory(folder);
                            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                                { FileName = folder, UseShellExecute = true })?.Dispose();
                        }
                        catch (Exception) { error = "无法打开本地反馈目录。"; }
                    }
                    pressedAt = Vector2.negativeInfinity;
                }
            }
            var k = keyboard;
            if (k == null || composing.Length > 0 || lastCompositionFrame == Time.frameCount) return;
            if (k.escapeKey.wasPressedThisFrame) { Dispose(); return; }
            if (k.ctrlKey.isPressed)
            {
                if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)
                { Save(); return; }
                if (k.aKey.wasPressedThisFrame) selectAll = true;
                if (k.cKey.wasPressedThisFrame && selectAll) GUIUtility.systemCopyBuffer = text;
                if (k.vKey.wasPressedThisFrame) Insert((GUIUtility.systemCopyBuffer ?? "").Replace("\r\n", "\n"));
                return;
            }
            if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) Insert("\n");
            if (k.leftArrowKey.wasPressedThisFrame) { caret = Math.Max(0, caret - 1); selectAll = false; }
            if (k.rightArrowKey.wasPressedThisFrame) { caret = Math.Min(text.Length, caret + 1); selectAll = false; }
            if (k.backspaceKey.wasPressedThisFrame || k.deleteKey.wasPressedThisFrame)
            {
                if (selectAll) Insert("");
                else if (k.backspaceKey.wasPressedThisFrame && caret > 0) text = text.Remove(--caret, 1);
                else if (k.deleteKey.wasPressedThisFrame && caret < text.Length) text = text.Remove(caret, 1);
            }
        }

        void StartRecording()
        {
            error = "";
            try
            {
                if (Microphone.devices.Length == 0) { error = "未检测到麦克风，仍可保存文字。"; return; }
                frames = 0;
                startedAt = Time.realtimeSinceStartup;
                clip = Microphone.Start(null, false, MaxSeconds + 2, 24000);
                if (clip == null) throw new InvalidOperationException();
                channels = clip.channels;
                frequency = clip.frequency;
            }
            catch (Exception)
            {
                StopRecording(false);
                error = "录音启动失败，请检查麦克风权限，或直接填写文字。";
            }
        }

        void StopRecording(bool retain)
        {
            if (clip == null) return;
            try
            {
                try { frames = Math.Max(frames, Microphone.GetPosition(null)); }
                finally { Microphone.End(null); }
                if (!retain) return;
                frames = Mathf.Min(frames, frequency * MaxSeconds);
                if (frames <= 0) { error = "没有录到声音，请检查设备或填写文字。"; return; }
                var data = new float[frames * channels];
                if (clip.GetData(data, 0)) AddVoice(new FeedbackStore.Voice(data, channels, frequency));
                else error = "录音读取失败，仍可保存文字。";
            }
            catch (Exception) { error = "录音中断，仍可保存文字。"; }
            finally { UnityEngine.Object.Destroy(clip); clip = null; }
        }

        internal void AddVoice(FeedbackStore.Voice voice) => pending.Add(voice);

        void Save()
        {
            if (clip != null)
            {
                StopRecording(true);
                if (!string.IsNullOrEmpty(error)) return;
            }
            if (composing.Length != 0) { error = "请先完成输入法选词。"; return; }
            int count = pending.Count;
            if (string.IsNullOrWhiteSpace(text) && count == 0) { error = "请填写文字或添加一段录音。"; return; }
            try
            {
                FeedbackStore.SavePending(folder, selected.Id, selected.Summary, selected.Telemetry,
                    ref text, pending, selected.Write);
                notice = selected.Title+(count == 0 ? "  ·  已存反馈与轨迹  ·  L 查看" : $"  ·  已存 {count} 条语音与轨迹  ·  L 查看");
                noticeUntil = Time.realtimeSinceStartup + 3;
                Dispose();
            }
            catch (Exception)
            {
                int committed = count - pending.Count;
                if (committed>0) other=default;
                if (savedVoices >= 0) savedVoices += committed;
                caret = Math.Min(caret, text.Length);
                error = committed == 0 ? "保存失败，请检查本地目录权限和可用空间后重试。" :
                    $"已保存 {committed} 条，剩余 {pending.Count} 条未保存。请检查磁盘空间后重试。";
            }
        }

        public void Dispose()
        {
            if (!IsOpen) return;
            IsOpen = false;
            selected=other=default;
            Application.focusChanged -= OnFocus;
            StopRecording(false);
            pending.Clear();
            text = composing = "";
            if (keyboard != null)
            {
                keyboard.onTextInput -= InputCharacter;
                keyboard.onIMECompositionChange -= Compose;
                if (keyboard.added) keyboard.SetIMEEnabled(imeWasOn);
                keyboard = null;
            }
        }

        static void Box(Rect rect, Color color)
        {
            var old = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = old;
        }

        public void Draw(Font font)
        {
            if (!IsOpen) return;
            float scale = Scale;
            if (scale <= 0) return;
            var origin = Origin;
            var matrix = GUI.matrix;
            var tint = GUI.color;
            GUI.color = Color.white;
            Box(new Rect(0, 0, Screen.width, Screen.height), new Color(0, .025f, .06f, .73f));
            GUI.matrix = Matrix4x4.TRS(origin, Quaternion.identity, new Vector3(scale, scale, 1));
            GUIStyle Style(int size, Color color, TextAnchor alignment = TextAnchor.MiddleLeft)
            {
                var style = new GUIStyle { font = font, fontSize = size, alignment = alignment, clipping = TextClipping.Clip };
                style.normal.textColor = color;
                return style;
            }
            void Button(Rect r, string label, Color fill, Color ink)
            {
                Box(r, r.Contains(Pointer) ? Color.Lerp(fill, Color.white, .14f) : fill);
                GUI.Label(r, label, Style(15, ink, TextAnchor.MiddleCenter));
            }
            try
            {
                Box(new Rect(0, 0, 648, 470), panel);
                Box(new Rect(0, 0, 648, 4), aqua);
                GUI.Label(new Rect(28, 16, 374, 38), "反馈  ·  "+selected.Title, Style(22, Color.white));
                if (other.Id!=null && clip==null)
                    Button(TargetButton, "改为"+other.Title, surface, aqua);
                else GUI.Label(new Rect(380, 23, 240, 30), "画面暂停    /    仅保存在本机", Style(14, aqua, TextAnchor.MiddleRight));
                var wrap = Style(15, soft); wrap.wordWrap = true;
                GUI.Label(new Rect(28, 58, 592, 46), selected.Summary, wrap);
                GUI.Label(new Rect(28, 110, 400, 25), "文字反馈", Style(16, Color.white));
                GUI.Label(new Rect(400, 110, 220, 25), $"{text.Length} / {Limit}", Style(14, soft, TextAnchor.MiddleRight));

                // Keyboard.onTextInput supplies committed Unicode, including Windows IME.
                Box(new Rect(28, 140, 592, 127), selectAll ? surface : new Color32(6, 19, 33, 255));
                Box(new Rect(28, 140, 3, 127), aqua);
                var field = new Rect(42, 152, 564, 103);
                var style = Style(17, Color.white, TextAnchor.UpperLeft);
                style.wordWrap = true;
                var content = new GUIContent(text.Insert(caret, composing));
                float height = Mathf.Max(field.height, style.CalcHeight(content, field.width) + 24);
                var doc = new Rect(0, 0, field.width, height);
                var cursor = style.GetCursorPixelPosition(doc, content, caret + composing.Length);
                doc.y = -Mathf.Max(0, cursor.y + 24 - field.height);
                cursor.y += doc.y;
                if (Event.current.type == EventType.MouseDown && field.Contains(Event.current.mousePosition))
                {
                    caret = Mathf.Clamp(style.GetCursorStringIndex(doc, content, Event.current.mousePosition - field.position), 0, text.Length);
                    selectAll = false;
                    Event.current.Use();
                }
                GUI.BeginGroup(field);
                if (content.text.Length == 0)
                    GUI.Label(doc, selected.Prompt + "\n\n可以写下实际做出的动作，以及你觉得更自然的做法。", Style(16, soft, TextAnchor.UpperLeft));
                else GUI.Label(doc, content, style);
                if (Time.realtimeSinceStartup % 1 < .62f) Box(new Rect(cursor.x, cursor.y, 2, 21), aqua);
                GUI.EndGroup();
                if (Event.current.type == EventType.Repaint)
                    keyboard?.SetIMECursorPosition(origin + (field.position + cursor + new Vector2(0, 24)) * scale);

                if (clip != null)
                {
                    Button(VoiceButton, "停止录音", orange, panel);
                    GUI.Label(new Rect(168, 284, 450, 40), $"●  正在录第 {pending.Count + 1} 条    {frames / (float)frequency:0.0} / 60 秒", Style(16, orange));
                }
                else if (pending.Count > 0)
                {
                    Button(VoiceButton, "再录一条", surface, aqua);
                    GUI.Label(new Rect(168, 284, 326, 40),
                        $"待保存 {pending.Count} 条    ·    末条 {pending[pending.Count - 1].Seconds:0.0} 秒", Style(15, aqua));
                    Button(RemoveVoiceButton, "移除末条", surface, orange);
                }
                else
                {
                    Button(VoiceButton, "开始录音", surface, aqua);
                    GUI.Label(new Rect(168, 284, 450, 40), "本球可录多条    ·    每条最长 60 秒", Style(15, soft));
                }
                string tally = savedVoices > 0 ? $"本球已存 {savedVoices} 条语音。 " : "";
                string hint = pending.Count > 1 ? "每条单独保存并附带轨迹，文字随首条保存。" : "保存时附带轨迹。取消会丢弃未保存的内容。";
                GUI.Label(new Rect(28, 334, 592, 36), string.IsNullOrEmpty(error) ?
                    tally + hint : error, Style(15, string.IsNullOrEmpty(error) ? soft : orange));
                Box(new Rect(28, 382, 592, 1), surface);
                Button(FolderButton, "查看本地目录", surface, soft);
                Button(CancelButton, "取消    Esc", surface, Color.white);
                Button(SaveButton, "保存反馈  Ctrl+Enter", aqua, panel);
            }
            finally { GUI.matrix = matrix; GUI.color = tint; }
        }
    }
}
