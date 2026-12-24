# ProjectVolley

第一人称排球模拟游戏 · Windows 键鼠 · Unity 6.7 LTS

玩家始终控制场上的一名运动员。左键处理当前最自然的动作，右键表达特殊意图，Pro 额外提供鼠标微调。先通过可重复的单机训练，逐个验证接球、进攻和扑救的手感。

## 现在可以看什么

**DEF-001 · 正面短吊球** 是第一个空场校准场景。打开 [TrainingLab](Assets/Scenes/TrainingLab.unity) 后按 Play，或启动本地构建的 `Builds/Windows/ProjectVolley.exe`。球馆和排球在运行时生成，编辑状态只保留镜头、灯光和场景配置。

![DEF-001 在接球位置看到的来球](Docs/Images/DEF-001.png)

[查看侧面机位](Docs/Images/DEF-001-side.png)

| 操作 | 预览功能 |
| --- | --- |
| R | 从同一初态再次喂球 |
| Tab | 切换接球人视角和侧面视角 |
| F | 在正常速度与四分之一速之间切换 |
| Esc | 退出独立运行的 Windows 预览 |

球员站位距网 5 米。球从对面离网 1 米、高 3 米处出发，无干预时 0.80 秒后落在身前 2.50 米。预览使用无空气作用的解析轨迹，到达地板即停止。重点观察飞行时间、网高和落点。暂未开放人物移动、身体碰撞、主动击球和扑救。

## 打开工程

1. 在 Unity Hub 中打开仓库根目录。编辑器版本由 [ProjectVersion.txt](ProjectSettings/ProjectVersion.txt) 锁定为 `6000.7.1f1`，使用 Universal 3D 和 Input System。标准项目不需要绑定 Unity Cloud。
2. 双击 `Assets/Scenes/TrainingLab.unity`。在菜单中运行 **Project Volley → Verify training project** 检查场景、重力、120 Hz 固定步长和参考球路。
3. 在 Inspector 选择 [TrainingAthlete](Assets/ProjectVolley/TrainingAthlete.asset) 可调统一运动员参数。当前预览使用身高设置视点，其他身体参数用于后续动作测试。训练首版不消耗体力。

## 设计和测试文档

| 从哪里开始 | 主要内容 |
| --- | --- |
| [游戏设计](Docs/GameDesign.md) | 角色、模式、单机范围与体验目标 |
| [操作设计](Docs/Controls.md) | 情境键位、选人、二次进攻、镜头切换与微调窗口 |
| [动作系统](Docs/ActionSystem.md) | 动作候选、身体状态、可达条件、失败和恢复 |
| [物理设计](Docs/Physics.md) | 运动员参数、跳跃、排球飞行、碰撞、一传分布 |
| [训练场](Docs/TrainingLab.md) | 27 个测试情境、反馈格式与复测方法 |
| [路线图](Docs/Roadmap.md) | 准备、试球、动作校准到比赛的阶段与验收 |
| [决策记录](Docs/Decisions.md) | 确认的玩法、暂定项和修改理由 |
| [开发环境](Docs/Development.md) | 本机工具、检查命令、Windows 构建与版本管理 |

## 第一次反馈

请先看一次真实速度的球路，再切侧视重播。可以直接记录“DEF-001，球太近，正常跨一步就能接，建议把落点再往网前挪半米”。先确认来球，后续再拿同一场景校准人物动作。
