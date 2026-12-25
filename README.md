# ProjectVolley

第一人称排球模拟游戏 · Windows 键鼠 · Unity 6.7 LTS

玩家始终控制场上的一名运动员。左键处理当前最自然的动作，右键表达特殊意图，Pro 额外提供鼠标微调。先通过可重复的单机训练，逐个验证接球、进攻和扑救的手感。

## 训练场 0.2.0

解压 Windows x64 试玩包后双击 `ProjectVolley.exe`。本地构建位于 `Builds/Phase1`。默认单球、Easy、第一人称、无限体力。先站在原地，等球飞近，点一下左键并臂。**想再练同一球就按 R，想记下这次的手感就先按 B。**

![第一人称正面接球](Docs/Images/Reception.png)

[背后看跑动和并臂](Docs/Images/Shoulder.png) · [侧面看触球点](Docs/Images/Pass-side.png) · [助跑起跳](Docs/Images/Jump.png)

| 操作 | 当前功能 |
| --- | --- |
| WASD、Shift | 移动、向前加速助跑 |
| 空格 | 按住下沉，松开起跳。短按小跳，长按大跳 |
| 鼠标、左键 | 自由观察，来球时跟踪。点左键垫球，长按不延长接球时机 |
| 1 / 2 / 3 / 4 | 正面 / 网前短吊 / 向左 / 向右 |
| R 或手柄 R2、E | R 还原站位重发。E 从当前站位继续练同一球 |
| Tab、F | 第一人称、背后跟随、侧面观察。F 切换四分之一速 |
| Q、G、H | 切换 Easy / Pro、连续喂球、训练说明 |
| B | 暂停并保存本球的文字或录音反馈，按 Ctrl + Enter 提交到本机 |
| Esc | 取消当前反馈，在场上则退出程序 |

Easy 有小范围补步和较宽的并臂时间窗。Pro 可以在来球末段左右微调一传方向、前推送力、后拉卸力。每次重发固定球路和随机种子，适合反复比较脚步、触球位置与出球结果。当前只处理一次人体触球，主动动作是双臂垫球。扑救、扣球、队友与正式比赛见后续计划。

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
| [训练场](Docs/TrainingLab.md) | 27 个测试情境、反馈格式与复测方法 |
| [本球反馈](Docs/Feedback.md) | 文字、录音、数据关联与本地保存位置 |
| [路线图](Docs/Roadmap.md) | 准备、试球、动作校准到比赛的阶段与验收 |
| [决策记录](Docs/Decisions.md) | 确认的玩法、暂定项和修改理由 |
| [开发环境](Docs/Development.md) | 本机工具、检查命令、Windows 构建与版本管理 |

## 第一次反馈

举例，“第 5 球，我向前助跑后松空格，落地滑得比预期远。”按 B 时会冻结这一球的数据，完整落点要等球落地后再记录。游戏不上传反馈，也不会自行改参数。可以积累几颗球之后再一起复查。
