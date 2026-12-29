# ProjectVolley

第一人称排球模拟游戏 · Windows 键鼠 · Unity 6.7 LTS

玩家始终控制场上的一名运动员。左键处理当前最自然的动作，右键表达特殊意图，Pro 额外提供鼠标微调。先通过可重复的单机训练，逐个验证接球、进攻和扑救的手感。

## 试打与回放 · 0.10.10

[每轮独立审查清单](Docs/ReviewChecklist.md) · [0.10.9 实机复核](Docs/Review-0.10.9.md) · [0.10.10 试打说明](Docs/Release-0.10.10.md) · [真人比赛参考卡](Docs/BeachFilmReview.md)

完整解压 `ProjectVolley-v0.10.10-Windows-x64.zip` 后双击 `ProjectVolley.exe`。本机最新构建位于 `Builds/v0.10.10/`。本版独立保存训练进度、反馈和回放。旧记录仍由原包读取。

**沙滩排球 2v2**　按 F2 进入比赛，Enter 开赛。你控制蓝队 1 号，另外三名球员由 AI 控制。第一人称按 T 切换触球短跟随和自由视角。Pro 接发时按左键后前推鼠标送力，后拉卸力。沙地脚步随落脚触发。判分后画面继续两秒，保留弹跳、滚动和收势。每球结束后，Enter 下一球，V 整球回放，H 精彩时刻。回放按 C 或 Shift + C 前后定位主触球、擦碰和判分后的反弹，按 G 自由飞行，用 [ 或 ] 翻看本场各球。判分和回放中按 **B** 录音或写字。按 **L → Enter** 从原机位重看，重启后仍可回看已反馈的整球。详见[赛制、操作、回放刻度和已知限制](Docs/Release-0.10.10.md)。

**室内训练**　保留 43 项可试技术。按 V 回看，C 定位触球，G 看手部，Tab 换角度。详见[动作复核](Docs/MotionReview.md)。

**一球多条语音**　按 B，录完点「停止录音」，再点「再录一条」。Ctrl + Enter 一次提交全部。按 L 核对本球各条语音的序号和轨迹。室内同一项、同一轮可改选保留的上一球。沙排请先切到要反馈的那一球。

**其他练习**　试 DEF-009。按住 Shift + W 冲刺，按空格起扑，空中点左键救球。再试跳飘，按 W 或 Shift + W 先助跑再抛球。其他项目及测量值见[0.9.0 调整与复测](Docs/Release-0.9.md)。

**查看角色**　在清单或训练中按 **I**，拖动旋转，滚轮缩放，空格切换全身和面部。再按 I 或 Esc 返回。

**试球网弹性**　在「拦网争球」选择 NET-001 或 NET-002。先放一球，落地后按 **V → J** 看撞网位置，按右方向键逐帧看形变。返回训练按 R，触网后用左键接起回弹球。详见[球网和回放](Docs/Physics.md#球网形变)和[0.7 版动作变化](Docs/Release-0.7.md)。

![11 号球员和校队球馆](Docs/Images/Club-08.png)

[新版球馆全景](Docs/Images/Gym-08.png) · [强击挂网特写](Docs/Images/Net-08.png)

**看垫球手型**　正面垫起一球，按 **V → C → G**，用左右方向键逐帧看双手包握、拇指靠拢、伸肘和触球缓冲。滚轮调距离，按住右键旋转，按 G 返回原机位看肩部前送。再试上手传球、拦网和手背救球，比较手指弯曲和掌面朝向。

左边选分组，中间选项目，右边看场景、操作和观察重点。按 Enter 试打，用 R 重发，比较不同站位和出手时机。B 记录本球，M 查看本轮进度，P / N 依次试打，自动跳过未开放项目。

**想看清刚才那一下，触球或落地后按 V，再按 C。** 画面会停在触球帧，漏接时停在首次落地。按左右方向键逐帧看，Tab 切机位，按住右键拖动观察。B 给正在看的球留意见，V 或 Esc 返回刚才的训练。回放期间训练暂停。

**保存一球**　按 B 记录反馈，同时在本机保存球路、按键和人物姿态。重新启动后按 L 进入本版反馈存档。Enter 打开逐帧回放，T 按当时的参数重新喂球。详见[存档与数据读取](Docs/Feedback.md)。

[动作标注台](Video/Review/README.md)按可试打项目收集候选。双击 `Video/Review/打开标注台.cmd`，挑选标准动作并记录细节。原来的 [18 组资料](Video/README.md)保留。视频文件留在本地项目目录，仓库保存索引、量化数据与处理代码。

[垫球触球帧](Docs/Images/Receive-shoulder.png) · [垫球手部特写](Docs/Images/Receive-grip.png) · [双手传球](Docs/Images/Set-hands.png) · [拦网](Docs/Images/Block-hands.png)

## 技术清单

[全部 56 项的离线清单](Docs/技术清单.html) · [操作速查](Docs/试玩说明.txt) · [逐轮反馈](Docs/Feedback.md)

| 分组 | 可试打 / 总数 | 已开放项目 |
| --- | --- | --- |
| 一传接发 | 12 / 12 | 正面垫球、左跨步接球、右跨步接球、左移接球、右移接球、上手接发、左手救球、右手救球、接球时机、一传调向、轻球送力、重球卸力 |
| 扑救防守 | 7 / 12 | 网前短吊、前扑、鱼跃、左侧扑翻滚、右侧扑翻滚、贴地救球、极限扑空 |
| 进攻线路 | 7 / 9 | 起跳扣球、轻吊球、扣小斜线、扣大斜线、扣直线、被迫处理球、后排进攻 |
| 拦网争球 | 4 / 6 | 原地拦网、移动拦网、强击挂网、白带回弹 |
| 二传组织 | 6 / 8 | 双手传高球、平快传球、跳传、下手调整传、单手挑传、二次吊球 |
| 发球 | 5 / 5 | 下手发球、上手发球、原地飘球、跳飘球、大力跳发 |
| 身体碰球 | 2 / 4 | 胸部碰球、头部碰球 |

当前共 43 项单球原型。需要双方同时触球、队友跑位、连续触球或特殊救球的 13 项保留说明，清单内标注待开发。所有动作都需要实测校准。目前不计分，不消耗体力。

![贴地救球的手型](Docs/Images/Pancake.png)

[第一人称垫球](Docs/Images/Receive-pov.png) · [攻手挥臂](Docs/Images/Spike-hand.png) · [双手传球](Docs/Images/SetHigh-pov.png) · [拦网](Docs/Images/Block-pov.png)

## 打开工程

1. 在 Unity Hub 中打开仓库根目录。编辑器版本由 [ProjectVersion.txt](ProjectSettings/ProjectVersion.txt) 锁定为 `6000.7.1f1`，使用 Universal 3D 和 Input System。标准项目不需要绑定 Unity Cloud。
2. 双击 `Assets/Scenes/TrainingLab.unity`。在菜单中运行 **Project Volley → Verify training project** 检查场景、重力、120 Hz 固定步长和参考球路。
3. 打开 [TrainingLab](Assets/Scenes/TrainingLab.unity) 按 Play。球馆、球员与排球在运行时生成。在 Inspector 选择 [TrainingAthlete](Assets/ProjectVolley/TrainingAthlete.asset) 可调移动与起跳参数。

## 设计和测试文档

| 从哪里开始 | 主要内容 |
| --- | --- |
| [游戏设计](Docs/GameDesign.md) | 角色、模式、单机范围与体验目标 |
| [操作设计](Docs/Controls.md) | 情境键位、选人、二次进攻、镜头切换与微调窗口 |
| [动作系统](Docs/ActionSystem.md) | 动作候选、身体状态、可达条件、失败和恢复 |
| [物理设计](Docs/Physics.md) | 运动员参数、跳跃、排球飞行、碰撞、一传分布 |
| [训练场](Docs/TrainingLab.md) | 43 项可试原型、完整验收计划与复测方法 |
| [本球反馈](Docs/Feedback.md) | 文字、录音、数据关联与本地保存位置 |
| [路线图](Docs/Roadmap.md) | 准备、试球、动作校准到比赛的阶段与验收 |
| [决策记录](Docs/Decisions.md) | 确认的玩法、暂定项和修改理由 |
| [开发环境](Docs/Development.md) | 本机工具、检查命令、Windows 构建与版本管理 |

## 第一次反馈

举例，“第 5 球，我向前助跑后松空格，落地滑得比预期远。”想看完整落点，先等球落地，再按 V 找到要反馈的画面。回放中按 B 会关联所看的球次、回放时刻和镜头。游戏不上传反馈，也不会自行改参数。可以积累几颗球之后再一起复查。
