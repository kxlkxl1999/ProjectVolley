# 给刚才这一球留反馈

**0.10.11 · 按发行包隔离，按球记录，按轮复查**

## 沙排 2v2

在判分或回放时按 B。点「开始录音」，说完点「停止录音」，可点「再录一条」。也可以直接输入文字。Ctrl + Enter 保存，Esc 取消。每条语音独立附带同一整球，文字附在第一条。要标记另一个瞬间，先保存，再移到新位置按 B。每条最长 60 秒。

沙排赛前、判分或回放按 L 可只看本版沙排反馈。训练的 L 列表同时列出两种记录。Enter 重开原来的机位和时间点，空格继续，V 回到列表。在已存回放中再按 B 可补充意见。T 重发来球只适用于训练。

### 从文件分析一次沙排反馈

```powershell
$notes = @(& .\Tools\ReadFeedback.ps1 -Drill BCH-2V2 -NewestFirst -AsObject)
if ($notes.Count) {
    python Tools/beach_feedback.py $notes[0].JsonPath
}
```

- 每场生成独立编号，结合全场球序组成 trialId。round 表示局号。用 -Round 指定局号，不指定时默认读取沙排全部局。保留 JSON、同名 .jsonl.gz 及录音 .wav。只在本机保存。
- telemetry.decisionTick 标识判分步。整球含判分后两秒，期间按 B 会将余下动作补齐，画面停在按键时刻。telemetry.beachView 记录按键时刻、相邻物理步、插值比例、回放区间、暂停和倍速、机位、焦点、相机世界坐标和四元数、垂直视场角和宽高比。另记按键 UTC 和保存 UTC。窗口比例改变时两侧取景可能稍有变化。
- 轨迹首行是 projectvolley.beach.v1 头，含构建、比赛、触球索引和骨架层次。以后每行一帧，state 包含四人位置、速度、动作与目标、朝向和视线，以及球位、速度、自旋、网形变、触球和比分相关状态。inputs 从上一帧之后排到当前步，含两次采样之间的短按。本版每秒 120 帧，包含无球跑动和判分后两秒。每条标注各带一份整球，长回合和多条录音会多占磁盘空间。旧版有些时段每秒 60 帧，还原画面时按实际 tick 间隔读取。
- state.trim、passDrive 分别表示横向和一传力度的鼠标微调，范围 −1 至 1。正值分别表示向右、向前推。触球步保留当时的微调量。actors 内的 shotTarget 和 swingYaw 是进攻准备时的瞄准位置和挥臂相对躯干的水平偏角。出球还会受抵达时刻、球速、手速和接触法线影响。
- 0.10.11 起，可在沙排的 `inputs` 或室内的 `state.input` 中查看 `Guide`。0 表示玩家输入前未显示球路，1 表示白线，2 表示绿线。每个屏幕刷新之间可能有多个物理步。回放时保持干净画面，分析原视角时可查这个值。
- 从 0.10.10 起，沙排头部 `report.randomSeed` 和 `report.openingDraw` 分别记录比赛随机种子、开球前已使用的随机数个数。按原构建的随机数实现重建同一场比赛时，先跳过对应次数的 NextDouble 调用，再从保存的发球方、比分和场地开始。缺字段或负值表示该偏移未知，不能当作零。旧包仍可按逐帧数据回看。跨构建重测时，即使输入相同，改进的判定也可能改变后续来球。
- 回放中同一物理步有多个碰撞时，文字旁的 1/2 或 2/2 表示这一步里的顺序。按 C 或 Shift + C 逐次定位。这和本队使用了几次触球分别计数。
- 当前沙排的 state.impact 记录实际相撞的时间与部位。仅在 radius 大于零且 tick 与帧相同的记录上使用。时刻为 (tick − 1 + fraction) / 120 秒。point 表示这时的球心，surfaceFrom、surfaceTo 和 radius 是该部位的运动球形探针。hand 取 −1、0、1 分别表示身体、左臂和右臂。probe 从零开始编号。incoming 和 outgoing 是冲量前后的速度，surfaceVelocity 是碰撞计算使用的入碰部位速度。startFraction 表示这段球路从步内何时开始。
- 沙排判触网的帧含 `state.netTouch`，只在 tick 与帧相同时读取。player 为球员序号 0–3。hand 为 −1 时 probe 是身体采样点，0 和 1 代表左、右手及前臂。from、to 为一步前后的采样点世界坐标，radius 为半径，fraction 为步内时间比例，antenna 区分触杆和触网。时刻为 (tick − 1 + fraction) / 120 秒。球碰人另行记录。
- `state.outsideLane` 只在杆外救球时使用，−1 和 1 为世界坐标负 X、正 X 侧，0 为常规比赛。球击中标志杆自由端时 `state.net.rod` 保存受力侧 wing、起始时刻 start 和弯曲角速度分量 rate，回放按同一时钟重算摆动。
- state.brushes 记录同一次拦网的后续短碰，也记录首次低手防守中球从手臂反弹到头或躯干的连续接触。回放按时间先后经过这些转折点。标注可位于两个物理帧之间，检查时应先按冲量时间分段，再做插值。旧版未存这些字段的记录沿用旧格式。
- pose 用 Base64 保存小端 float32，每个骨骼依次为父级空间位置 xyz、旋转 xyzw、缩放 xyz。球员索引 0、1、2、3 依次为你、搭档、对手 1、对手 2。工具加 `--csv 新文件名.csv` 可导出整球各关节的局部数据，文件可能较大。

## 室内训练

启动游戏会显示「技术清单」，训练中也能按 **M** 打开。左栏选技术分组，中栏选项目，右栏显示来球、操作和观察重点。左右键换组，上下键或滚轮选项目，PgUp / PgDn 翻页。按 Enter 或点「开始试打」「继续试打」进入已开放的项目。只想浏览时，按 M 或 Esc 返回训练。

**训练中按 B** 会暂停当前这一球。先核对窗口里的场景和球次，再写下你做了什么、看到什么、按打球经验应该怎样。球还在飞时也能记录，数据只包含按下 B 那一刻已经发生的事。

连续喂球时，若同一项目、同一轮次仍保有上一球，可点「改为上一球」核对球号再保存。回放里按 B 固定记录当前观看的球。新包从空记录开始。

> DEF-009 鱼跃。出球后我向前跨一步就够到了。想练鱼跃的话，试试把落点再放远半米。

1. **写字或录音**。可以只用一种，也可以两种都用。文字支持中文输入和粘贴，最多 1,200 字符。
2. **添加语音**。点击「开始录音」后才启用麦克风。点「停止录音」结束，每条最长 60 秒。继续点「再录一条」可追加，点「移除末条」只撤掉最后一段草稿。切换窗口会停止录音。
3. **批量保存**。点「保存反馈」或按 Ctrl + Enter，录音中会先停止录音。每条分别生成 WAV、JSON 和轨迹，文字只跟第一条一起保存。多个片段共用打开反馈时的球次和观察时刻。若要标记不同帧，请分别打开 B 提交。Esc 取消会丢弃所有未存草稿。
4. **确认条数**。再次按 B 可见本球已存条数，按 L 查看语音序号，例如 2/3。中途写盘失败会保留尚未保存的录音，重试不会重复保存已成功的条目。

## 球落地后继续试跑

从 0.9.3 起，在单球回放结束后额外采集移动、制动和起跳。留在训练场按 B 提交，反馈 JSON 的 `telemetry.afterPlay` 会保留最近 360 个运动采样，按 60 Hz 约六秒，停稳约半秒后暂停采样。跨段时用 clock 判断时间间隔。feet、velocity 是场地坐标，鞋、膝、手的位置及胸、髋的旋转相对角色根节点。这个补充记录用于分析，不延长 V 回放。换球后重新记录。

## 给回放里的某一帧留意见

在回放里按 **G** 开关手部特写。按 C 停在触球帧，按左右方向键逐帧检查合掌、拇指间距和指尖的弯曲。按 B 保存会同时记下当前机位与镜头朝向。

按 B 会选取最近的一个物理帧。记录中的 `telemetry.replay` 包含以秒为单位的回放时刻、相对出球时刻、镜头位置和朝向、该帧的球心与球速，以及双肘和双手的参考点。训练结果和已经发生的触球、落地数据仍在 `telemetry` 中。回放里看到的时间以该片段起始为零，可能包含出球前的准备动作。

触球或首次落地后按 **V**，按 **C** 停在触球处，漏接时会停在落地处。用左右方向键逐帧查看，按 Tab 换观察机位。找到有疑问的画面时按 **B**，回放暂停，反馈会带上所看球次、回放时刻和镜头。即使已开始喂下一球，从上一球回放提交的意见仍归上一球。

> DEF-005，环绕球体看手背。触球前一帧，手掌好像还没伸到球下方。请对照这一球的首次触球部位。

保存后可以关闭游戏。按 **L** 打开存档，用方向键或滚轮选择，Enter 打开存档回放，V / Esc 返回列表。在回放里写下的意见会恢复当时的观察帧和镜头。按 T 使用该球的来球参数和当前版本的物理重新试打，R 可再次重发，按 M 重新选项恢复新预设。发球项目从抛球前开始。

每次发行以游戏版本和独立生成的构建编号共同区分。首次启动新包从第 1 轮开始，清单和 L 存档均为空。同一份包解压多次仍能续测。旧数据不复制、不迁移，0.4 及以前的游戏继续使用原来的目录。清单上的历史计数只涵盖这个包内的轮次。请保留与程序同目录的构建清单，遗失清单时只能使用隔离的未识别目录。

发行包内的 `ProjectVolley.build.json` 记录版本、构建编号、Git 提交、构建时是否有未提交的工程改动和实际运行程序集的 SHA-256。反馈 JSON 与轨迹首行的报告均写入这些字段、物理频率和本次运动员参数的 SHA-256。原始参数在轨迹的 `athleteJson` 中。分析脚本校验两者，防止配错球。默认读取本机当前构建，也可用 `-Manifest '路径\ProjectVolley.build.json'` 指定某个包。

## 用代码查看一球

以训练项目和轮次筛选意见，在本机输出最近一次存档的时间、按键、触球帧和手掌到球心的最小距离。距离只是诊断量，实际碰撞还会检查球半径、前臂和连续运动。

```powershell
$records = .\Tools\ReadFeedback.ps1 -All -NewestFirst -AsObject
$record = $records | Where-Object TrajectoryPath | Select-Object -First 1
python .\Tools\trajectory.py $record.JsonPath
```

加 `--csv 新文件名.csv` 可以导出全部帧，已有文件会拒绝覆盖。Python 3.8 以上版本只需标准库。`load(path)` 返回反馈、轨迹头和逐帧列表。

轨迹采用 UTF-8、GZip 和逐行 JSON，格式为 `ProjectVolley/1`。第一行含版本、球次、体型配置、节点名表、采样率、帧数、喂球、触球、落地和书签帧。事件从 0 开始，缺失为 −1。末行用 complete 核对帧数。每秒 120 步，最多 12 秒。等待发球时只留最后 2 秒准备，首次落地后最多再留 1.5 秒。训练中按 B 会冻结当时已有的记录，完整观察请等落地后再按。

- `state.input` 是本步交给训练系统的键鼠指令，包含方向、加速、跳跃按下与松开、左键按下或保持、右键、滚轮、目标和鼠标增量。`state.motor` 是动作系统处理后的移动指令。自动制动等内部效果也反映在运动状态中。
- `state.clock` 相对出球计时。`ball / velocity / spin / rotation` 是球心、速度、角速度和姿态。`feet / movement / yaw / pitch / hold / crouch` 等记录身体运动，`leftHand / rightHand / leftElbow / rightElbow` 为击球和观察参考点。
- `local` 是角色所有层级的局部位置、四元数和缩放，按首行的 `nodes` 顺序排列。自 0.6.0 起记录 49 个节点，包含颈部、双肩、双手和 30 个手指关节。`parents[i]` 表示第 i 个节点的父节点序号，根节点对应 −1。长度以米计，时间以秒计。回放直接应用记录的姿态，重试使用当前运动模型。
- 分析脚本对带有层级信息的触球帧输出 `contactJoints` 和 `thumbJointGapMetres`。例如 `joint_point(h, rows[h["contact"]], "Right middle 3", (0, 0, 0.013))` 可取得救球时右手中指末节向前 13 毫米的指腹参考点。先确认 `h["contact"] >= 0`。两拇指间距按末节关节中心计算，包含手指本身的厚度。

## 什么时候换轮

一次试打可以重复很多球，一球也可以留多条记录。「已试打」按不同项目计数，「本轮反馈」按保存的记录条数计数。一条记录里同时有文字和录音，仍算一条反馈。

按 M 回到清单，选中某项就能看到「本轮反馈」和「本版往轮」。想继续同一轮时直接选项试打。要集中验证一批调整时，用鼠标点击「开始下一轮」，再点击「确认开始下一轮」。按 Esc 或点「取消」可保留原轮次。确认后新一轮从零统计试打进度和本轮反馈，之前的 JSON、逐帧记录和 WAV 都保留。重开游戏不会自动换轮。

## 回到对话一起复查

告诉我轮次、训练编号或你想查的问题就行。重开游戏后球次可能重复，给出大致时段更好找。

- “帮我看今天下午 REC-003-L 的第 7 球。我是按晚了，还是手没够到？”
- “找一下昨天提到一传容易过网的反馈，对比 Easy 和 Pro 的出球速度。”
- “比较第 1 轮和第 2 轮 DEF-009 的起扑时机。只分析原因，先别改参数。”

## 记录在哪里

在反馈面板点「查看本地目录」，或将下方路径粘贴到 Windows 文件资源管理器地址栏。

```text
%USERPROFILE%\AppData\LocalLow\ProjectVolley\ProjectVolley\Releases\v0.10.11\<构建编号>\Feedback
```

每次保存都会新建一个 UTF-8 JSON 文件和同名 .jsonl.gz 轨迹文件，有语音时会多一份同名的 WAV 文件。旧版记录留在原目录。缺少轮次的记录归入历史，按轮筛选时不会混入第 1 轮。

上一级的 `TrainingRounds.json` 保存当前轮次 `round`、已经试打的项目编号 `played` 和最近项目 `last`。单球的反馈内容仍以 `Feedback` 里的记录为准。

| 字段 | 用来复查什么 |
| --- | --- |
| `trialId`、`savedUtc`、`summary`、`text` | 关联球次、保存时间（UTC）、场景摘要和留言 |
| `audioFile`、`channels`、`sampleRate`、`sampleFrames` | 录音文件名、声道数、采样率和帧数。没有录音时文件名为空 |
| `telemetry.round`、`telemetry.group` | 保存时所属的轮次和技术分组 |
| `telemetry.drill`、`telemetry.title`、`telemetry.prompt` | 项目编号、名称和本次观察重点 |
| `telemetry.action`、`telemetry.bodyPart`、`telemetry.result` | 实际动作、触球部位和当前结果。未完成时部分字段可能为空 |
| `telemetry.mode`、`telemetry.number`、`telemetry.view`、`telemetry.feedbackPhase` | 模式、球次、视角和记录时所处的阶段 |
| `telemetry.predictedTime`、`clickTime`、`contactTime`、`landingTime` | 同一快照中的预计时刻、按键时刻、触球时刻和球落地时刻 |
| `telemetry.actionPressTime`、`scheduledActionTime` | 启动动作的那次按键和计划起势时刻，单位秒。未启动为 −1 |

从 0.9.2 起每帧 state 也保存 clickTime、actionPressTime 和 scheduledActionTime。重复点按时，用 actionPressTime 与 scheduledActionTime 配对。后者减去前者再乘 1000 即校正毫秒数，正值表示推迟起势，负值表示从准备段稍靠后的位置开始。旧版没有这组字段。

轨迹报告用 contactSurface 标记最早相交的部位，另存接触面位置、法线、速度、出球目标、触球及释放旋转、续触和落地后反弹。比较 contactTime 与 releaseTime 时，要区分瞬时接触和分段推送。首触部位不能代表全程受力面积。

复查室内二传时，先看 `telemetry.setTarget`、`action` 和 `bodyPart`。4 号位传球要看球下降至约 2.95 米时的位置，攻手未扣时的最终落点可能越过边线。后排 1、6 号位则用 `landingCenter.z` 的绝对值评估落地距网距离。

快照中的距离用米、时间用秒。判断一传到位时，先看 `measuredAtSetter` 是否为真，再看 `setterCrossing`。它记录球下降到 2.20 米高度时的位置。还没到这个高度时，不能拿默认坐标判断球路。

复查起跳时，`jumps` 表示本球开始后起跳的次数。至少起跳过一次才会记录最近一次的蓄力时长、助跑速度、起跳位置和离地速度。等 `jumpLanded` 为真，才能用 `jumpLandingFeet` 减去 `takeoffFeet` 比较前飘距离。时间以喂球为零点，倒计时里提前起跳会显示负数。

**反馈只保存在本机**。游戏不会上传、转写录音或自动修改训练参数。想删除一条记录，按文件名找到对应的 JSON、.jsonl.gz 和可选的同名 WAV，一起删除即可。

## 用 PowerShell 复查

在源码仓库根目录运行 [Tools/ReadFeedback.ps1](../Tools/ReadFeedback.ps1)。默认读取训练当前轮和沙排各局，按保存时间从早到晚列出记录。显示时间为本机时间，包含训练编号、文字、录音路径、按键与触球时机、结果和原始 JSON 路径。尚未发生的事件显示为「—」。脚本只读，不播放或上传录音。

```powershell
# 当前轮全部记录
.\Tools\ReadFeedback.ps1

# 只看第 2 轮的鱼跃
.\Tools\ReadFeedback.ps1 -Round 2 -Drill DEF-009

# 本版的所有轮次，最近的排在前面
.\Tools\ReadFeedback.ps1 -All -Drill REC-001 -NewestFirst

# 查看记录里的实测动作与观察重点
$notes = .\Tools\ReadFeedback.ps1 -All -Drill DEF-009 -AsObject
$notes | ForEach-Object {
    $_.Telemetry | Select-Object round, group, drill, title, action, prompt, result
}
```

`-Round` 和 `-All` 二选一，两者都省略时仅训练按当前轮筛选。首次运行尚无进度文件时，当前轮默认为 1。若要复查一份备份，可加 `-DataRoot 'D:\VolleyReview'`。传入的目录应包含 `TrainingRounds.json` 和 `Feedback` 子目录。使用 `-AsObject` 获取原始时间 `SavedUtc`、录音路径 `AudioPath`、记录路径 `JsonPath` 和完整的 `Telemetry` 快照。

### 镜头和身体朝向

0.9.0 起，轨迹的 `state.viewSample` 为真时，`viewPosition`、`viewRotation`、`viewFov` 分别给出训练镜头的世界坐标、旋转四元数、垂直视场角。每个物理步最多记第一次显示的镜头。若同一渲染帧推进了多个物理步，只有最后一步有实际镜头。缺样和旧版数据不能把零值当成镜头朝向。

`yaw` 和 `pitch` 是操作朝向，`local[0].rotation` 是角色根节点的旋转。分析转头、跟球与解锁分别对比头部骨骼、画面镜头和操作朝向。回放下提交意见时，`replay.eye`、`replay.rotation` 仍只代表回看时的观察机位。

### 球网记录

0.8.0 起，逐帧 `state.net` 含模拟时刻、最近一次和前一次局部扰动。按 `state.netHits` 首次增加的位置定位触网。回放里的 J 直接跳到该帧，并切换到侧面。选择下一帧可看到压入加深。回放反馈额外记录 `replay.firstNetSeconds` 和 `replay.netTravel`，后者为所选帧上所有网格节点的最大位移，单位为米。
