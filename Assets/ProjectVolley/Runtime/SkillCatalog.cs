using System;

namespace ProjectVolley
{
    internal sealed class SkillItem
    {
        public readonly string Id, Group, Title, Feed, Controls, Focus;
        public readonly Drill Task;
        public bool Playable => Task != Drill.Pending;

        public SkillItem(Drill task, string id, string group, string title, string feed, string controls, string focus)
        {
            Task = task;
            Id = id;
            Group = group;
            Title = title;
            Feed = feed;
            Controls = controls;
            Focus = focus;
        }
    }

    internal static class SkillCatalog
    {
        public static readonly SkillItem[] All = {
            new SkillItem(Drill.Front, "REC-001", "一传接发", "正面垫球",
                "正面中速球，六号位站定就能够到。", "球到身前点左键；第二次试试不按。", "观察前臂触球高度和垫起的弧线。"),
            new SkillItem(Drill.StepLeft, "REC-005-L", "一传接发", "左跨步接球",
                "左侧来球，需跨出一步并降低重心。", "轻按 A 跨一步，松开刹车，点左键。", "能否一步到位？身体停得住吗？"),
            new SkillItem(Drill.StepRight, "REC-005-R", "一传接发", "右跨步接球",
                "同样的球，落在右手一侧。", "轻按 D 跨一步，再并臂接球。", "比较左右两侧步幅和刹车距离。"),
            new SkillItem(Drill.Left, "REC-003-L", "一传接发", "左移接球",
                "来球偏左 1.65 米，需移动补位。", "A 横移约半秒，提前松开，再点左键。", "移动中的一传是否容易向左飞？"),
            new SkillItem(Drill.Right, "REC-003-R", "一传接发", "右移接球",
                "来球偏右 1.65 米。", "D 横移后制动，左键垫球。", "比较停稳与移动触球的出球差异。"),
            new SkillItem(Drill.High, "REC-006", "一传接发", "上手接发",
                "同一路线的高球，球在额前下落。", "站定，等球接近头顶点左键。", "观察额前触球和指腕缓冲。"),
            new SkillItem(Drill.ReachLeft, "REC-007-L", "一传接发", "左手救球",
                "快速重扣直奔左侧，双臂不易够到。", "先不移动点左键，再向左补一步。", "单手握拳、虎口朝上，触球位置合适吗？"),
            new SkillItem(Drill.ReachRight, "REC-007-R", "一传接发", "右手救球",
                "快速重扣直奔右侧，从身体旁经过。", "先站定点左键，再向右补一步。", "对比单手触球的方向与稳定性。"),
            new SkillItem(Drill.Timing, "REC-002", "一传接发", "接球时机",
                "固定正面来球，尽量不移动。", "同一球分别早按、正好按、晚按左键。", "并臂有效时间是否符合反应习惯？"),
            new SkillItem(Drill.Steer, "REC-004", "一传接发", "一传调向",
                "固定正面来球，比较横向目标。", "Q 切 Pro，接近时左右滑鼠标并点左键。", "先点后滑与先滑后点能否打出同一条线？"),
            new SkillItem(Drill.Push, "REC-008", "一传接发", "轻球送力",
                "较轻的正面来球。", "Pro 下临近触球时鼠标前推，左键接球。", "送力能否把球送到二传区域？"),
            new SkillItem(Drill.Brake, "REC-009", "一传接发", "重球卸力",
                "较快的平冲来球，反应时间更短。", "Pro 下点左键，触球前轻拉鼠标。", "卸力会不会导致一传太短或太低？"),
            new SkillItem(Drill.Short, "DEF-001", "扑救防守", "网前短吊",
                "从离网 3.6 米处出发，网前短吊。", "出球后按 W 上一步，点左键接球。", "记录提前移动后能否只用正常垫球救起。"),
            new SkillItem(Drill.Lunge, "DEF-008", "扑救防守", "前扑",
                "正前方短球，落点在一步之外。", "先站定，出球后 Shift + W + 左键。", "观察双臂合拢、前臂垫球和着地缓冲。"),
            new SkillItem(Drill.Dive, "DEF-009", "扑救防守", "鱼跃",
                "再向前送远一点，留出腾身距离。", "Shift + W 冲刺，按空格向前起扑，空中点左键。", "观察起扑能否先于击球，以及腾身、滑行和镜头。"),
            new SkillItem(Drill.RollLeft, "DEF-002-L", "扑救防守", "左侧扑翻滚",
                "低球落在左侧约 2.6 米处。", "先按 Shift + A 向左跨步，再点左键。", "左手能否够到？侧翻时镜头是否舒适？"),
            new SkillItem(Drill.RollRight, "DEF-002-R", "扑救防守", "右侧扑翻滚",
                "侧向距离相同，方向换到右边。", "先按 Shift + D 向右跨步，再点左键。", "比较两侧肩背着地和斜滚后的站位。"),
            new SkillItem(Drill.Pancake, "DEF-005", "扑救防守", "贴地救球",
                "极短球，手背必须抢在地板前触球。", "先按 Shift + W 迈出一步，再点左键贴地救球。", "Pancake 的触球位置和时机是否可信？"),
            new SkillItem(Drill.OutOfReach, "DEF-010", "扑救防守", "极限扑空",
                "向网前放得更远，检验极限距离。", "Shift + W，空格起扑后点左键，再试提前移动。", "够不到本身也是有效结果，留意有无吸球。"),
            new SkillItem(Drill.Pending, "DEF-003", "扑救防守", "脚边急救",
                "重扣砸脚边或极近意外反弹。", "左键，手来不及时才尝试用脚。", "比较普通低球与脚下急球。"),
            new SkillItem(Drill.Pending, "DEF-004", "扑救防守", "网带滚落",
                "拦网折射或球擦网带下落。", "向网前补位后点左键。", "何时应该用脚或低手？"),
            new SkillItem(Drill.Pending, "DEF-006", "扑救防守", "身后反捞",
                "高球越过肩膀落向身后。", "转身或伸臂捞球。", "比较转身追球与勉强反捞。"),
            new SkillItem(Drill.Pending, "DEF-007", "扑救防守", "绕柱追球",
                "球从标志杆外飞向场外。", "绕过网柱追球，尝试合法救回。", "核对场外空间与回球路径。"),
            new SkillItem(Drill.Pending, "DEF-011", "扑救防守", "倒地再救",
                "队友触球后球回到倒地球员身边。", "倒地时点左键伸手。", "可达范围和起身衔接。"),
            new SkillItem(Drill.Spike, "ATK-001", "进攻线路", "起跳扣球",
                "四号位向场内收，迎着高球助跑。", "Shift + W 助跑，按空格起跳，Easy 辅助末步，Pro 自己择时。空中左键扣球。", "末步下沉、引臂、击球和随挥是否连贯？"),
            new SkillItem(Drill.Tip, "ATK-004", "进攻线路", "轻吊球",
                "相同进攻机会，试着轻放过网。", "按空格起跳，Easy 辅助末步，Pro 自己择时。空中点右键。", "比较同一球左键重扣和右键轻放。"),
            new SkillItem(Drill.Small, "ATK-005", "进攻线路", "扣小斜线",
                "边线附近的进攻球，预置向内切角。", "空中点左键，Pro 可左右调线。", "能否打出短落点和大角度？"),
            new SkillItem(Drill.Cross, "ATK-006", "进攻线路", "扣大斜线",
                "朝对面远角起跳的进攻机会。", "按空格起跳，Easy 辅助末步，Pro 自己择时。空中点左键，观察斜线落点。", "能否越过球网落向后场？"),
            new SkillItem(Drill.Line, "ATK-007", "进攻线路", "扣直线",
                "从边线朝正前方的进攻机会。", "身体朝直线，起跳后点左键。", "不微调时能否沿边线打出去？"),
            new SkillItem(Drill.Forced, "ATK-002", "进攻线路", "被迫处理球",
                "二传球稍远，可能只能勉强触到。", "同一球先点左键，再试右键。", "远到什么程度就不该发力重扣？"),
            new SkillItem(Drill.BackAttack, "ATK-003", "进攻线路", "后排进攻",
                "后三进攻，空放时球落在离网约 3 米处。", "Shift + W 助跑，三米线后按空格起跳。Easy 辅助末步，Pro 自己择时。左键扣球。", "起跳点与球的距离如何影响深浅？"),
            new SkillItem(Drill.Pending, "ATK-008", "进攻线路", "打手出界",
                "对面拦网慢半拍或高度不足。", "正常扣球，擦手产生偏转。", "不设专用键，观察擦手与出界。"),
            new SkillItem(Drill.Pending, "ATK-009", "进攻线路", "快攻配合",
                "队友组织近体快、短平快或背快。", "根据战术改变助跑节奏。", "看攻手与二传起跳的配合。"),
            new SkillItem(Drill.Block, "BLK-001", "拦网争球", "原地拦网",
                "对面正向进攻，站在网口封堵。", "可先按住左键架臂，按空格起跳，松左键收手。", "对比提早、正好、晚跳时的封网高度。"),
            new SkillItem(Drill.MoveBlock, "BLK-003", "拦网争球", "移动拦网",
                "进攻点向右侧移动。", "按住左键架臂，D 横移制动，按空格起跳。", "手和球相差多少？Pro 左右滑动调手。"),
            new SkillItem(Drill.NetDrive, "NET-001", "拦网争球", "强击挂网",
                "身后的重球撞向己方网面中部。", "先放一球，落地后按 V、J。再试左键救反弹。", "看网面下陷、球离网的时机和向两侧传开的波动。"),
            new SkillItem(Drill.TapeDrop, "NET-002", "拦网争球", "白带回弹",
                "较轻的球打在上沿白带，弹回己方。", "F 慢放，触网后点左键。回放中按 J 看触网。", "比较白带与网面受力、回弹距离和余振的差别。"),
            new SkillItem(Drill.Pending, "BLK-002", "拦网争球", "探头与争球",
                "来球停在网口或越过网带。", "根据位置抢球、处理球或拦网。", "球权和双方手部接触判定。"),
            new SkillItem(Drill.Pending, "BLK-004", "拦网争球", "双人并拦",
                "队友一同封堵边线。", "横移并拢后起跳封堵。", "两人间是否留有非预期间隙？"),
            new SkillItem(Drill.SetHigh, "SET-001", "二传组织", "双手传高球",
                "一传落向额前，默认传到四号位。", "选目标，锁球后点左键传高球。", "比较不同位置的弧线和攻手准备时间。"),
            new SkillItem(Drill.SetQuick, "SET-006", "二传组织", "平快传球",
                "同样到位的一传，尝试加快节奏。", "锁球后点右键传平快球。", "观察球速与高度是否能明确区分。"),
            new SkillItem(Drill.JumpSet, "SET-007", "二传组织", "跳传",
                "高一传，争取在更高位置出球。", "按空格小跳，空中左键高球或右键快球。", "起跳是否提高传球点？"),
            new SkillItem(Drill.LowSet, "SET-002", "二传组织", "下手调整传",
                "一传又低又远，向前追约四米。", "球一飞出就按 Shift + W 冲刺，到身前时点左键垫高。", "不到位时能否合理放弃快球？"),
            new SkillItem(Drill.OneSet, "SET-008", "二传组织", "单手挑传",
                "贴网球即将越网。", "按空格小跳，左键单手挑高、右键挑快。", "单手处理与双手传球的区别。"),
            new SkillItem(Drill.Dump, "SET-004", "二传组织", "二次吊球",
                "二传有直接进攻机会。", "预选 7，站立或小跳后点左键送过网。", "比较直接吊过网和组织传球。"),
            new SkillItem(Drill.Pending, "SET-009", "二传组织", "极限救传",
                "一传严重偏离，无法正常组织。", "勉强追到后点左键救向最近队友。", "是否应交由更近队友处理？"),
            new SkillItem(Drill.Pending, "SET-005", "二传组织", "队友接管",
                "二传完成第一下防守。", "常规交给自由人，远处交给附近队友。", "观察队友跑位和接应选择。"),
            new SkillItem(Drill.UnderServe, "SRV-001", "发球", "下手发球",
                "站定，球从身前抛到头部高度。", "左键抛球，再点左键下手击球。", "观察直臂前摆和发球方向。"),
            new SkillItem(Drill.OverServe, "SRV-002", "发球", "上手发球",
                "底线后站定，向正前方抛球。", "左键抛球，等球下降，再点左键挥臂。", "出手时机与过网高度是否自然？"),
            new SkillItem(Drill.FloatServe, "SRV-003", "发球", "原地飘球",
                "同样起点，尝试低旋转出球。", "左键抛球，再点左键击球。", "观察击球停腕和过网后的飘移。"),
            new SkillItem(Drill.JumpFloat, "SRV-004", "发球", "跳飘球",
                "底线后约 3.5 米起步，向前上方抛球。", "左键抛球，空格起跳，空中左键。也可原地等球落到额前，再点左键。", "比较跳飘和原地飘球的过网高度。"),
            new SkillItem(Drill.JumpPower, "SRV-005", "发球", "大力跳发",
                "底线后约 3.5 米起步，向前上方抛球。", "原地或助跑中左键抛球锁定步速，空格起跳，空中左键。", "观察引臂、上旋和过网后的下坠。"),
            new SkillItem(Drill.Chest, "COL-002", "身体碰球", "胸部碰球",
                "近身球直冲躯干。", "先不点左键，再试并臂接球。", "来不及反应时，身体反弹是否可信？"),
            new SkillItem(Drill.Head, "COL-003", "身体碰球", "头部碰球",
                "来球朝面部飞来。", "先不动，再试提前点左键。", "比较被动触球和主动举手的差别。"),
            new SkillItem(Drill.Pending, "COL-004", "身体碰球", "背腿碰球",
                "球击中背部、小腿或脚。", "不主动击球，比较不同身体部位的反弹。", "反弹速度、角度和触球音效。"),
            new SkillItem(Drill.Pending, "COL-001", "身体碰球", "碰撞后救球",
                "与队友交叉追球。", "先让路，再比较高速冲撞。", "失衡是否会影响后续触球？"),
        };

        public static int Index(Drill task) => Array.FindIndex(All, x => x.Task == task && x.Playable);
        public static SkillItem Find(Drill task) => All[Index(task)];
        public static int Next(int index, int direction)
        {
            for (int i = 0; i < All.Length; ++i)
            {
                index = (index + direction + All.Length) % All.Length;
                if (All[index].Playable) return index;
            }
            return 0;
        }
    }
}
