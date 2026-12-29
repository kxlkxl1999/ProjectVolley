# 动作复核 · 0.10.8

同一组按键和来球，在原版和候选版各跑一次。先看正常速度，再同步看两个机位的慢放。记录每个问题的球次、物理帧、镜头、身体部位、当时的支撑点和预期的下一步。实现和复核分开，复核时先看成片，再查数据和代码。

## 发球后跑回场

用独立测试目录保存输出。沿用下文的自动复测参数，在专项命令中用 `-auditReturn -auditPro -auditMotion SRV-005:0:188:235:2,SRV-004:0:188:235:2,SRV-001:0:92:235:2` 代替整套脚本选项。只对球号 0 的发球示例开启回场输入。出球 0.23 秒后前跑，0.96 至 1.59 秒间冲刺，2.1 秒后松开方向。对比双手和双鞋局部前后位置之差的相关性，检查足底滑动、重心、停步后的手高。脚本单列，不能当成玩家的原始跑动。

存档可能从持球移动的中途开始。首行已经是执行第一次记录输入后的状态，重放时接回该行的脚下位置、速度、朝向和步相，再执行第二行。截断前的完整步态历史不能从这一行还原。

## 现场复查

| 项目 | 先看画面 | 再查运动数据 |
| --- | --- | --- |
| DEF-002-L / R 侧扑翻滚 | 球能看清，头避开滚动轴，侧髋和肩背依次承重。手离地转身再撑起。 | 看两肩、手掌和头部的离地高度，找贴地高速平移。按扑出方向投影估算重心，检查滚动中途有没有突然倒退。 |
| DEF-009 鱼跃、DEF-005 手背救球 | 蹬地后再抬脚。手接球后身体继续向前，接触地板后滑行减速，收膝再起身。 | 看触球前后重心速度、手和球的距离。地板提供支撑前，检查有没有突然刹住下落。 |
| ATK-001 扣球、SRV-004 跳飘 | 手掌迎球，扣球顺势挥过肩高到腹前。飘球的腕部保持稳定。 | 分开看掌速、球速和重心。检查击球前有没有停手等球，接触后有没有无故急转或停住。 |
| BLK-001 连续拦网 | 起跳时蹬伸，按住后伸手，落地再缓冲。第二跳不按左键时维持预备手势。 | 查离地前后两次脚底、腕、肘的单步位移。避免重复沿用上一跳的收手状态。 |
| REC-005-L / R、SET-001、SRV-001 | 跨步回位时两脚先后提起。二传伸膝和送肩要赶在球离手前。下手发球用稳定的腕部迎球。 | 比较球离手前后的肘角和掌速，观察双脚是否平贴地面一起移动。 |

## 用原始输入复拍

先设置 `VOLLEY_TEST_NOTES` 指向本地已有的反馈目录。下面演示左侧翻滚第 21 球。另一份档案需要使用对应的编号和帧范围。输出到新的临时目录，原反馈不导入新版。

```powershell
$player = Join-Path $PWD 'Builds/v0.10.8/ProjectVolley.exe'
$out = Join-Path $env:TEMP ('volley-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $out | Out-Null
$cuts = 'DEF-002-L:21:264:126:2,DEF-002-L:21:264:126:2:mirror'
$options = "-volleyCheck -rigPreview `"$out`" -auditMotion $cuts -auditAngles -auditCourt -screen-width 1152 -screen-height 648 -screen-fullscreen 0 -logFile `"$out/player.log`""
$run = Start-Process -FilePath $player -ArgumentList $options -PassThru -Wait -WindowStyle Hidden
if ($run.ExitCode) { throw "检查失败，请看 $out/player.log" }
python Tools/motion_review.py --check-flight "$out/motion/joints.csv"
```

片段格式为 `练习编号:球次:起始物理帧:画面数:采样间隔`。用英文逗号串接多个片段。间隔 2 时，每秒渲染 60 帧。主视角在 `motion`，第二视角在 `motion/other`。侧垫和侧扑可加 `-auditCourt`，额外输出固定低机位 `motion/floor` 和固定俯视图 `motion/overhead`。在片段末尾追加 `:mirror` 时，用原记录的左右相反输入重新运行另一侧练习。它是合成复核，不会写入玩家档案。把 `-auditAngles` 换为 `-auditOnly` 可跳过片段渲染。独立程序的其他自动检查仍会运行。

## 怎样读报告

- `joints.csv` 每秒记录 120 次。坐标为世界坐标，单位米，Y 向上。tick 为原片物理帧，frame 为该采样对应或紧随其后的画面编号。contact 从首次触球起保持为 1。球和球员速度单位为米每秒。两个机位来自同一帧。
- `--physics` 列出支撑阶段、掌速、球速、运动方向和待看帧号。单步突变量是前后两次位移向量之差的长度。它可以指出突变发生在哪里，起跳或落地时的大值要结合受力判断。
- `--check-flight` 额外核对连续竖直跳跃的控制器轨迹。逐帧速度变化减去重力增量后，残差大于 0.005 米每秒时检查失败。这个容差考虑坐标精度。扑救单独按蹬地、触地、滑行和起身检查。
- 画面重心用身体分段质量粗估，头部 8%、躯干 50%、两臂合计 10%、两腿合计 32%。沿行进方向取 50 毫秒平均速度。不同动作的姿态求解与测量工具独立，重心偏差只提示复看位置。关节中心与皮肤表面有距离，仍要核实两幅画面。
- 阶段标签来自游戏状态。模型没有测力台数据，也没有逐关节肌肉力求解。球碰到手、触网、落地和掌部控制出球时，速度变化都需要结合接触解释。

侧垫和侧翻的成功样本可加 `--require-active`，检查每段至少有一次主动处理球。球碰到身体后自然弹起也会触发 contact，但不会通过此项检查。检查侧垫时将球心投影到腕肘轴，腕部为零，朝肘方向为正。检查侧滚时核对头髋的最小水平间距和掌部贴近地板时的移动距离。

0.9.4 基准覆盖侧垫、扣球、鱼跃、侧扑、手背、二传、下手发球、跳飘和连续拦网。旧输入 SET-002 第 52 球在 0.9.3 和0.9.5 都未追上新版来球，单独保留为未命中案例。

## 0.10.8 全套脚本复测

`Tools/CollectReview.ps1` 采集沙排主样本、网前边界、室内 Pro、Easy、提前、延后、回位、常规多机位和延后多机位。常规镜头覆盖 16 个练习，延后镜头重点看三种进攻、两种跳发和单手二传。个别采样失败仍会跑完其余组，最终返回失败并列出日志。独立第一视角和完整三局两胜另行采集。

`boundary/chase` 下是指定情境。external 为 12 组首次触球后的绕杆回救，pole 为 12 组网柱、杆根及杆尖定向试验，blockNear、blockClear 使用相同按键比较贴网和留距。它们不计入自然比赛的球数和成功率。文件夹由实机参数 `-beachChase` 生成。

在项目根目录运行，使用已经构建的 Windows 版和带 NumPy 的 Python 3。0 号球为离线脚本。下面命令不需要个人录音或反馈。脚本描述操作，球、人体和动作通过训练时的同一条更新路径计算。

```powershell
$player = Join-Path $PWD 'Builds/v0.10.8/ProjectVolley.exe'
$out = Join-Path $env:TEMP ('volley-check-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $out | Out-Null
$options = "-volleyCheck -rigPreview `"$out`" -auditSuite -auditGait -auditOnly -auditFull -auditPro -auditIntent -batchmode -force-d3d11 -logFile `"$out/player.log`""
$p = Start-Process -FilePath $player -ArgumentList $options -PassThru -Wait -WindowStyle Hidden
if ($p.ExitCode) { throw "检查失败，请看 $out/player.log" }
$tracks = Join-Path $out 'motion/tracks'
python -B Tools/continuity_review.py $tracks --strict --csv "$out/continuity.csv"
python -B Tools/forcecross.py $tracks --csv "$out/forces.csv"
python -B Tools/forcecross_sanity.py
```

- `-auditSuite` 遍历 43 项，`-auditGait` 加入 9 组无球动作。另用 `-auditMotion RUN-10:0:0:106:4,RUN-11:0:0:106:4` 等测试 RUN-10 至 RUN-17 的换向。用 `python Tools/turn_review.py --cuts` 列出这些片段。
- `-auditFull` 写出完整的 120 Hz 压缩轨迹，渲染间隔不影响这些记录。保留 `-auditOnly` 可跳过画面。要看双机位，去掉 `-batchmode -auditOnly`，加 `-auditAngles -screen-width 1152 -screen-height 648 -screen-fullscreen 0`。用 `-auditFirst` 单独观察第一人称。
- 去掉 `-auditPro -auditIntent` 复测 Easy。Pro 加微调后，用新输出目录分别加 `-auditBias -2` 和 `-auditBias 2`，将普通参考击球提前或推迟 8 步，专项起跳输入可错开 5 步。运行 `python Tools/bias_review.py 基准轨迹目录 提前轨迹目录 延后轨迹目录 --strict`。不要求不同输入都命中。
- 旧档跳发可另存一份加 `-auditRetimed` 的重测，文件名有 retimed 后缀。它只供对照，不应冒充原按键时机或写入玩家提交。
- 连续性脚本区分突变和复看提示。forcecross 另用鞋底顶点和分段质量估计重心，用杆件近似交叉检查角动量。air 提示离地段偏差，overshoot 和 reaccelerate 提示制动异常，rotate 与 shear 提醒复看。结果受鞋底接触阈值、跑步腾空间隙和质量分布影响。检查时结合画面和 grounded 字段，不能直接当作实测受力。
