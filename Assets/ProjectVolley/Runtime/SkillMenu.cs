using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectVolley
{
    /// <summary>Pause, cursor ownership, scene changes and persistence belong to the host.</summary>
    internal sealed class SkillMenu
    {
        private const int PageSize = 9, GroupRows = 9;
        private const int None = -1, Close = -2, NextRound = -3;
        private static readonly Color Panel = new Color32(10, 27, 44, 255);
        private static readonly Color Side = new Color32(16, 37, 56, 255);
        private static readonly Color Tile = new Color32(29, 55, 73, 255);
        private static readonly Color On = new Color32(21, 74, 81, 255);
        private static readonly Color Mint = new Color32(97, 237, 202, 255);
        private static readonly Color Slate = new Color32(186, 207, 219, 255);
        private static readonly Color Quiet = new Color32(153, 176, 193, 255);
        private static readonly Color Gold = new Color32(255, 200, 84, 255);
        private static readonly Color White = Color.white;
        private static readonly Rect Back = new Rect(1116, 44, 116, 40);
        private static readonly Rect Start = new Rect(828, 565, 388, 52);
        private static readonly Rect Advance = new Rect(1066, 647, 166, 40);
        private static readonly Rect Outfit = new Rect(898,647,151,40);
        internal const int Inspect = -4;
        internal const int Sand = -5, Home = -6;
        internal bool FromModes;
        private static readonly Rect Beach = new Rect(850, 41, 247, 46);
        private static readonly Rect Prev = new Rect(576, 577, 90, 38);
        private static readonly Rect Next = new Rect(676, 577, 90, 38);
        private static readonly Rect Cancel = new Rect(404, 407, 206, 46);
        private static readonly Rect Confirm = new Rect(624, 407, 252, 46);
        private static Rect GroupRect(int row) => new Rect(44, 156 + 50 * row, 198, 46);
        private static Rect ItemRect(int row) => new Rect(274, 150 + 46 * row, 492, 44);
        private static float Scale => Mathf.Min(Screen.width / 1280f, Screen.height / 720f);
        private static Vector2 Origin => new Vector2((Screen.width - 1280 * Scale) / 2,
            (Screen.height - 720 * Scale) / 2);

        private sealed class Section
        {
            public string Name;
            public int First, Size, Row;
            public int Page => Row / PageSize;
            public int Pages => (Size + PageSize - 1) / PageSize;
        }

        private readonly Font font;
        private readonly List<Section> groups = new List<Section>();
        private int group, groupTop, openedFrame;
        private bool confirming;
        private Vector2 pointer, down;
        private GUIStyle style;
        private readonly GUIContent measure = new GUIContent();
        private Section Current => groups[group];
        private int Selected => Current.First + Current.Row;
        private SkillItem Item => SkillCatalog.All[Selected];

        public SkillMenu(Font font)
        {
            this.font = font;
            Section section = null;
            for (int i = 0; i < SkillCatalog.All.Length; i++)
            {
                string name = SkillCatalog.All[i].Group;
                if (section == null || section.Name != name)
                {
                    section = new Section { Name = name, First = i };
                    groups.Add(section);
                }
                section.Size++;
            }
        }

        public void Open(int index)
        {
            index = Mathf.Clamp(index, 0, SkillCatalog.All.Length - 1);
            for (int i = 0; i < groups.Count; i++)
            {
                if (index >= groups[i].First + groups[i].Size) continue;
                SelectGroup(i);
                Current.Row = index - Current.First;
                break;
            }
            openedFrame = Time.frameCount;
            confirming = false;
            pointer = down = Vector2.negativeInfinity;
        }

        private void SelectGroup(int index)
        {
            group = (index + groups.Count) % groups.Count;
            groupTop = Mathf.Clamp(groupTop, Mathf.Max(0, group - GroupRows + 1), group);
        }

        private void MoveRow(int offset)
        {
            Current.Row = Mathf.Clamp(Current.Row + offset, 0, Current.Size - 1);
        }

        private void Page(int delta)
        {
            int page = Current.Page + delta;
            if (page >= 0 && page < Current.Pages) Current.Row = page * PageSize;
        }

        // A press and its release must both be inside the same control.
        public int Tick(SkillProgress progress, bool simulation = false)
        {
            if ((!Application.isFocused && !simulation) || Scale <= 0)
            {
                confirming = false;
                down = pointer = Vector2.negativeInfinity;
                return None;
            }
            if (Time.frameCount == openedFrame) return None;
            var key = Keyboard.current;
            var mouse = Mouse.current;
            bool released = false;
            if (mouse != null)
            {
                pointer = mouse.position.ReadValue();
                pointer.y = Screen.height - pointer.y;
                pointer = (pointer - Origin) / Scale;
                if (mouse.leftButton.wasPressedThisFrame) down = pointer;
                released = mouse.leftButton.wasReleasedThisFrame;
            }
            Vector2 press = down;
            if (released) down = Vector2.negativeInfinity;
            bool Click(Rect area) => released && area.Contains(press) && area.Contains(pointer);
            bool back = key != null && (key.escapeKey.wasPressedThisFrame || key.mKey.wasPressedThisFrame);
            if (confirming)
            {
                if (back || Click(Cancel)) confirming = false;
                else if (Click(Confirm))
                {
                    confirming = false;
                    return NextRound;
                }
                return None;
            }
            if(key?.homeKey.wasPressedThisFrame==true)return Home;
            if (back || Click(Back)) return FromModes ? Home : Close;
            if (Click(Beach) || key?.f2Key.wasPressedThisFrame==true) return Sand;
            if (Click(Outfit) || key?.iKey.wasPressedThisFrame==true) return Inspect;
            if (Click(Advance)) { confirming = true; return None; }
            if (Click(Start) && Item.Playable) return Selected;
            if (Click(Prev)) Page(-1);
            if (Click(Next)) Page(1);
            for (int i = 0; i < GroupRows && groupTop + i < groups.Count; i++)
                if (Click(GroupRect(i))) { SelectGroup(groupTop + i); return None; }
            int first = Current.Page * PageSize;
            for (int i = 0; i < PageSize && first + i < Current.Size; i++)
                if (Click(ItemRect(i))) { Current.Row = first + i; return None; }

            if (mouse != null && !mouse.leftButton.isPressed)
            {
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > .001f)
                {
                    int direction = scroll < 0 ? 1 : -1;
                    if (pointer.x < 260) SelectGroup(group + direction);
                    else MoveRow(direction);
                }
            }
            if (key == null) return None;
            if (key.leftArrowKey.wasPressedThisFrame) SelectGroup(group - 1);
            if (key.rightArrowKey.wasPressedThisFrame) SelectGroup(group + 1);
            if (key.upArrowKey.wasPressedThisFrame) MoveRow(-1);
            if (key.downArrowKey.wasPressedThisFrame) MoveRow(1);
            if (key.pageUpKey.wasPressedThisFrame) Page(-1);
            if (key.pageDownKey.wasPressedThisFrame) Page(1);
            if (key.homeKey.wasPressedThisFrame) Current.Row = 0;
            if (key.endKey.wasPressedThisFrame) Current.Row = Current.Size - 1;
            if ((key.enterKey.wasPressedThisFrame || key.numpadEnterKey.wasPressedThisFrame)
                && Item.Playable) return Selected;
            return None;
        }

        private static void Fill(Rect rect, Color colour)
        {
            GUI.color = colour;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = White;
        }

        private void Label(Rect rect, string text, int size, Color colour,
            TextAnchor alignment = TextAnchor.MiddleLeft, bool wrap = false)
        {
            style.normal.textColor = colour;
            style.alignment = alignment;
            style.wordWrap = wrap;
            style.fontSize = size;
            measure.text = text;
            while (style.fontSize > 13 && (wrap
                ? style.CalcHeight(measure, rect.width) > rect.height
                : style.CalcSize(measure).x > rect.width)) style.fontSize--;
            GUI.Label(rect, measure, style);
        }

        private void Button(Rect area, string text, Color fill, Color ink, bool enabled = true)
        {
            bool hot = enabled && area.Contains(pointer);
            Fill(area, !enabled ? Side : hot ? Color.Lerp(fill, White, .15f) : fill);
            Label(area, text, 16, enabled ? ink : Quiet, TextAnchor.MiddleCenter);
        }

        public void Draw(SkillProgress progress)
        {
            if (Scale <= 0 || Event.current.type != EventType.Repaint) return;
            if (style == null) style = new GUIStyle { font = font, clipping = TextClipping.Clip };
            var matrix = GUI.matrix;
            var tint = GUI.color;
            try
            {
                GUI.matrix = Matrix4x4.identity;
                Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0, .02f, .05f, .72f));
                GUI.matrix = Matrix4x4.TRS(Origin, Quaternion.identity, new Vector3(Scale, Scale, 1));
                Fill(new Rect(24, 20, 1232, 680), Panel);
                Fill(new Rect(24, 20, 1232, 4), Mint);
                DrawHeader(progress);
                DrawList(progress);
                DrawDetails(progress);
                Fill(new Rect(44, 635, 1188, 1), Tile);
                Label(new Rect(48, 648, 842, 38),
                    "← →  分组     ↑ ↓ / 滚轮  选择     PgUp / PgDn  翻页     Enter  试打     L  存档     M / Esc  返回", 15, Slate);
                Button(Outfit, "查看球员    I", Tile, Mint);
                Button(Advance, "开始下一轮", Tile, Gold);
                if (confirming) DrawConfirmation(progress);
            }
            finally { GUI.matrix = matrix; GUI.color = tint; }
        }

        private void DrawHeader(SkillProgress progress)
        {
            int playable = 0, tried = 0, comments = 0;
            foreach (var item in SkillCatalog.All)
            {
                if (item.Playable)
                {
                    playable++;
                    if (progress.Tested(item.Id)) tried++;
                }
                comments += progress.Count(item.Id);
            }
            Label(new Rect(46, 33, 157, 60), "技术清单", 30, White);
            Label(new Rect(211, 42, 205, 42), $"v{Application.version}    /    第 {progress.Round} 轮", 17, Mint);
            Label(new Rect(435, 38, 353, 32), $"共 {SkillCatalog.All.Length} 项    ·    可试打 {playable} 项    ·    已试打 {tried} 项", 16, White);
            Fill(new Rect(435, 76, 330, 4), Tile);
            if (tried > 0) Fill(new Rect(435, 76, 330f * tried / playable, 4), Mint);
            Label(new Rect(747, 44, 92, 40), progress.WriteFailed ? "保存失败" :
                $"反馈 {comments}", 14, progress.WriteFailed ? Gold : Slate, TextAnchor.MiddleRight);
            Button(Beach, "沙滩排球    2 v 2     F2", Gold, Panel);
            Button(Back, FromModes ? "模式选择" : "返回训练", Tile, White);
        }

        private void DrawList(SkillProgress progress)
        {
            Fill(new Rect(34, 104, 218, 523), Side);
            Label(new Rect(58, 110, 132, 39), "技术分组", 16, Slate);
            Label(new Rect(175, 110, 51, 39), "项目数", 14, Quiet, TextAnchor.MiddleRight);
            for (int i = 0; i < GroupRows && groupTop + i < groups.Count; i++)
            {
                var g = groups[groupTop + i];
                Rect rect = GroupRect(i);
                bool active = groupTop + i == group;
                if (active || rect.Contains(pointer)) Fill(rect, active ? On : Tile);
                if (active) Fill(new Rect(rect.x, rect.y, 3, rect.height), Mint);
                Label(new Rect(58, rect.y, 138, rect.height), g.Name, 17, active ? Mint : White);
                Label(new Rect(198, rect.y, 28, rect.height), g.Size.ToString(), 15,
                    active ? Mint : Quiet, TextAnchor.MiddleRight);
            }
            Label(new Rect(286, 110, 90, 34), "编号", 14, Quiet);
            Label(new Rect(388, 110, 170, 34), "训练项目", 14, Quiet);
            Label(new Rect(585, 110, 68, 34), "开放状态", 14, Quiet);
            Label(new Rect(665, 110, 88, 34), "本轮记录", 14, Quiet, TextAnchor.MiddleRight);
            int first = Current.Page * PageSize;
            for (int i = 0; i < PageSize && first + i < Current.Size; i++)
            {
                var entry = SkillCatalog.All[Current.First + first + i];
                Rect r = ItemRect(i);
                bool active = Current.Row == first + i;
                if (active || r.Contains(pointer)) Fill(r, active ? On : Tile);
                else Fill(new Rect(r.x, r.yMax, r.width, 1), Side);
                if (active) Fill(new Rect(r.x, r.y, 3, r.height), Mint);
                int count = progress.Count(entry.Id);
                bool tried = progress.Tested(entry.Id);
                string status = count > 0 ? $"反馈 {count} 条" : tried ? "已试打" : entry.Playable ? "未试打" : "—";
                Label(new Rect(286, r.y, 96, r.height), entry.Id, 14, active ? Mint : Slate);
                Label(new Rect(388, r.y, 186, r.height), entry.Title, 17, entry.Playable || active ? White : Slate);
                Label(new Rect(585, r.y, 68, r.height), entry.Playable ? "可试打" : "未开放", 15, entry.Playable ? Mint : Quiet);
                Label(new Rect(662, r.y, 91, r.height), status, 15, count > 0 ? Gold : tried ? White : Quiet,
                    TextAnchor.MiddleRight);
            }
            Label(new Rect(286, 577, 274, 38),
                $"第 {Current.Page + 1} / {Current.Pages} 页     ·     组内 {Current.Row + 1} / {Current.Size}", 15, Slate);
            Button(Prev, "上一页", Tile, White, Current.Page > 0);
            Button(Next, "下一页", Tile, White, Current.Page + 1 < Current.Pages);
        }

        private void DrawDetails(SkillProgress progress)
        {
            var item = Item;
            Fill(new Rect(798, 104, 448, 523), Side);
            Label(new Rect(828, 116, 388, 29), item.Group + "    /    " + item.Id, 15, Mint);
            Label(new Rect(828, 148, 388, 42), item.Title, 25, White);
            Fill(new Rect(828, 201, 388, 1), Tile);
            void Detail(int y, string key, string value)
            {
                Label(new Rect(828, y, 388, 23), key, 14, Mint);
                Label(new Rect(828, y + 26, 388, 65), value, 17, White, TextAnchor.UpperLeft, true);
            }
            Detail(210, "来球", item.Feed);
            Detail(305, "操作", item.Controls);
            Detail(400, "观察重点", item.Focus);
            Fill(new Rect(828, 500, 388, 1), Tile);
            Label(new Rect(828, 511, 188, 36), $"本轮反馈   {progress.Count(item.Id)} 条", 16, Gold);
            Label(new Rect(1024, 511, 192, 36), $"本版往轮   {progress.Previous(item.Id)} 条", 16,
                Slate, TextAnchor.MiddleRight);
            bool resume = progress.Tested(item.Id) || progress.Count(item.Id) > 0;
            string action = resume ? "继续试打" : "开始试打";
            if (item.Playable) Button(Start, action + "     Enter", Mint, Panel);
            else
            {
                Fill(Start, Tile);
                Label(Start, "暂未开放试打", 17, Slate, TextAnchor.MiddleCenter);
            }
        }

        private void DrawConfirmation(SkillProgress progress)
        {
            Fill(new Rect(0, 0, 1280, 720), new Color(0, .02f, .05f, .81f));
            Fill(new Rect(372, 236, 536, 248), Panel);
            Fill(new Rect(372, 236, 536, 4), Gold);
            Label(new Rect(404, 262, 472, 44), $"开始第 {progress.Round + 1} 轮训练？", 25, White);
            Label(new Rect(404, 315, 472, 71),
                $"第 {progress.Round} 轮的反馈会保留在此前累计中。新一轮会重新计算试打进度和本轮反馈数。", 17, Slate,
                TextAnchor.UpperLeft, true);
            Button(Cancel, "取消     Esc", Tile, White);
            Button(Confirm, "确认开始下一轮", Gold, Panel);
        }
    }
}
