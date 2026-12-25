# 给刚才这一球留反馈

**0.3.0 · 先选项目，按球记录，按轮复查**

启动游戏会显示「技术清单」，训练中也能按 **M** 打开。左栏选技术分组，中栏选项目，右栏显示来球、操作和观察重点。左右键换组，上下键或滚轮选项目，PgUp / PgDn 翻页。按 Enter 或点「开始试打」「继续试打」进入已开放的项目。只想浏览时，按 M 或 Esc 返回训练。

**在下一球开始前按 B**，训练会暂停。先核对「本球反馈」里的场景和球次，再写下你做了什么、看到什么、按打球经验应该怎样。球还在飞时也能记录，数据只包含按下 B 那一刻已经发生的事。

> DEF-009 鱼跃。出球后我向前跨一步就够到了。想练鱼跃的话，试试把落点再放远半米。

1. **写字或录音**。可以只用一种，也可以两种都用。文字支持中文输入和粘贴，最多 1,200 字符。
2. **添加语音**。点击「开始录音」后才会使用麦克风。首次使用若系统询问权限，可按需允许。看到「正在录音」和计时后再说话。点击「停止录音」结束，最长 60 秒。切换到其他窗口会停止录音。想重录可先点「删除录音」。若设备不可用，可直接保存文字，稍后检查 Windows 麦克风权限和默认输入设备。
3. **保存或放弃**。点击「保存反馈」或按 Ctrl + Enter，看到「本次反馈已保存到本机」即完成。录音中直接保存会同时结束录音。按 Esc 或点「取消」会丢弃这次未保存的文字和录音。

## 什么时候换轮

一次试打可以重复很多球，一球也可以留多条记录。「已试打」按不同项目计数，「本轮反馈」按保存的记录条数计数。一条记录里同时有文字和录音，仍算一条反馈。

按 M 回到清单，选中某项就能看到「本轮反馈」和「此前累计」。想继续同一轮时直接选项试打。要集中验证一批调整时，用鼠标点击「开始下一轮」，再点击「确认开始下一轮」。按 Esc 或点「取消」可保留原轮次。确认后新一轮从零统计试打进度和本轮反馈，之前的 JSON 和 WAV 都保留。重开游戏不会自动换轮。

## 回到对话一起复查

告诉我轮次、训练编号或你想查的问题就行。重开游戏后球次可能重复，给出大致时段更好找。

- “帮我看今天下午 REC-003-L 的第 7 球。我是按晚了，还是手没够到？”
- “找一下昨天提到一传容易过网的反馈，对比 Easy 和 Pro 的出球速度。”
- “比较第 1 轮和第 2 轮 DEF-009 的起扑时机。只分析原因，先别改参数。”

## 记录在哪里

在反馈面板点「查看本地目录」，或将下方路径粘贴到 Windows 文件资源管理器地址栏。

```text
%USERPROFILE%\AppData\LocalLow\ProjectVolley\ProjectVolley\Feedback
```

每次保存都会新建一个 UTF-8 JSON 文件，有语音时会多一份同名的 WAV 文件。旧版记录留在原目录。缺少轮次的记录归入历史，按轮筛选时不会混入第 1 轮。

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

快照中的距离用米、时间用秒。判断一传到位时，先看 `measuredAtSetter` 是否为真，再看 `setterCrossing`。它记录球下降到 2.20 米高度时的位置。还没到这个高度时，不能拿默认坐标判断球路。

复查起跳时，`jumps` 表示本球开始后起跳的次数。至少起跳过一次才会记录最近一次的蓄力时长、助跑速度、起跳位置和离地速度。等 `jumpLanded` 为真，才能用 `jumpLandingFeet` 减去 `takeoffFeet` 比较前飘距离。时间以喂球为零点，倒计时里提前起跳会显示负数。

**反馈只保存在本机**。游戏不会上传、转写录音或自动修改训练参数。想删除一条记录，按文件名找到对应的 JSON 和可选的同名 WAV，一起删除即可。

## 用 PowerShell 复查

在源码仓库根目录运行 [Tools/ReadFeedback.ps1](../Tools/ReadFeedback.ps1)。默认读取启动脚本时的当前轮，按保存时间从早到晚列出记录。显示时间为本机时间，包含训练编号、文字、录音路径、按键与触球时机、结果和原始 JSON 路径。尚未发生的事件显示为「—」。脚本只读，不播放或上传录音。

```powershell
# 当前轮全部记录
.\Tools\ReadFeedback.ps1

# 只看第 2 轮的鱼跃
.\Tools\ReadFeedback.ps1 -Round 2 -Drill DEF-009

# 跨轮次，包含没有轮次的旧记录，最近的排在前面
.\Tools\ReadFeedback.ps1 -All -Drill REC-001 -NewestFirst

# 查看记录里的实测动作与观察重点
$notes = .\Tools\ReadFeedback.ps1 -All -Drill DEF-009 -AsObject
$notes | ForEach-Object {
    $_.Telemetry | Select-Object round, group, drill, title, action, prompt, result
}
```

`-Round` 和 `-All` 二选一，两者都省略时按当前轮筛选。首次运行尚无进度文件时，当前轮默认为 1。若要复查一份备份，可加 `-DataRoot 'D:\VolleyReview'`。传入的目录应包含 `TrainingRounds.json` 和 `Feedback` 子目录。使用 `-AsObject` 获取原始时间 `SavedUtc`、录音路径 `AudioPath`、记录路径 `JsonPath` 和完整的 `Telemetry` 快照。
