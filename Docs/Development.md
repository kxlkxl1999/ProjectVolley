# 开发环境与复查

**0.10.8 · 跑动、起跳和接触复核**

启动 `Builds/v0.10.8/ProjectVolley.exe` 或在 Unity 中打开 [TrainingLab.unity](../Assets/Scenes/TrainingLab.unity) 后按 Play。独立程序需要先在本机构建。旧的 `Builds\Skills` 对应 0.3.0，未提供回放。更早的 `Builds\Phase1` 和 `Builds\Windows` 不含分项清单。

启动后显示技术清单，左右键换组，上下键或滚轮选项目，Enter 试打。查看右栏的来球、操作、观察重点与反馈数。标为“未开放”的项目可查看说明，不能开始试打。按 B 给单球留意见，按 **M** 回到清单重新选择。换轮需要鼠标点击“开始下一轮”并再次确认，未完成试打也可以主动换轮。详见[训练场操作](TrainingLab.md)与[反馈方法](Feedback.md)。

## 本机基线

| 用途 | 本次配置 |
| --- | --- |
| 系统与目标 | Windows 11 x64，Windows Standalone x64 |
| 版本 | Unity Hub 4.0.4、Unity CLI 1.4.0、Unity Editor 6000.7.1f1 |
| 工程 | URP 17.7.0，Input System 6.7.0，Visual Studio Editor 2.0.28 |
| 代码 | VS Code 1.127.0，Microsoft Unity 1.3.3、C# Dev Kit 11.12.10、C# 11.10.7 |
| 离线检查 | 用户级 .NET SDK 10.0.405。Unity 代码保持 C# 9 和兼容 Unity 的 API |
| 仓库 | Git、Git LFS、GitHub CLI。默认分支 main，远端为私有仓库 |

主目录是 Unity 项目根目录。Windows 本机的 Editor 安装根目录是 `D:\Unity\Hub\Editor`。工程中不保存个人账户、授权文件和工作站专用的可执行文件绝对路径。首次打开要等包解析和导入完成。个别旧终端若还没识别新工具，重新打开终端即可。

## 快速检查

在仓库根目录的新 PowerShell 终端执行。

```powershell
unity editors verify 6000.7.1f1
unity projects verify "$PWD"
dotnet run --project Tools/CalibrationChecks -c Release
```

最后一项直接链接 [CalibrationMath.cs](../Assets/ProjectVolley/Runtime/CalibrationMath.cs)，检查空格按住时长与起跳高度、最后三分之一窗口、D90 换算和 DEF-001 参考轨迹。它可独立运行，仅覆盖计算公式。

打开训练场景，退出 Play 模式，从 Unity 菜单选择 **Project Volley → Verify training project**。检查由 [LabChecks.Verify](../Assets/ProjectVolley/Editor/LabChecks.cs) 执行，成功时控制台出现 `TrainingLab verification PASS`。

| 检查入口 | 覆盖范围 |
| --- | --- |
| [VolleyBall.Verify](../Assets/ProjectVolley/Runtime/VolleyBall.cs) | 有无空气作用的飞行、参考落点、滚停、高速触网、网带、网柱与界外落地 |
| [TrainingChecks.Verify](../Assets/ProjectVolley/Runtime/TrainingChecks.cs) | 用游戏中的 120 Hz 步进检查移动、制动、松开起跳、惯性、正面与左右垫球、同球重发、微调顺序和短吊够不到的反例。继续调用 [VerifyPractice](../Assets/ProjectVolley/Runtime/PracticePlay.cs)，覆盖网前、扑救、发球与身体碰球等训练。二传的 [VerifySetting](../Assets/ProjectVolley/Runtime/SettingChecks.cs) 检查高快球通过攻手位置的时刻、后排球落地位置、单手抢传和漏接反例 |
| [FeedbackDialog.Verify](../Assets/ProjectVolley/Runtime/FeedbackDialog.cs) | 中文 JSON 和模拟 PCM 音频的 WAV 关联，输出到工程 `Temp\VolleyChecks\<唯一目录>`。不打开麦克风或写入玩家反馈目录 |

修改统一运动员模板 [TrainingAthlete.asset](../Assets/ProjectVolley/TrainingAthlete.asset) 后重跑检查。检查依赖默认运动员的步幅、速度和预期站位，改动后需复核失败场景。训练场按固定时间步独立模拟球员与球，图形刷新率与物理频率分开。

## Windows 本地构建

关掉同一项目的编辑器实例，再执行下面命令。构建入口自动打开 TrainingLab 并执行上述 Unity 检查。输出在 `Builds\v0.10.8`。分发时保留程序、ProjectVolley.build.json、数据目录和运行库，排除 Unity 自动生成的 `*_BackUpThisFolder_ButDontShipItWithYourGame` 目录。

```powershell
$editor = 'D:\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe'
$flags = "-batchmode -nographics -quit -projectPath `"$PWD`" -executeMethod ProjectVolley.Editor.LabChecks.BuildWindows -logFile `"$PWD\build.log`""
$build = Start-Process -FilePath $editor -ArgumentList $flags -WindowStyle Hidden -PassThru -Wait
if ($build.ExitCode -ne 0) { throw '请查看 build.log' }
```

### 独立程序复查

在同一个 PowerShell 终端执行以下命令。保留图形设备，勿向独立程序传 `-nographics`。

```powershell
$player = Join-Path $PWD 'Builds\v0.10.8\ProjectVolley.exe'
$log = Join-Path $PWD 'volley-check.log'
$run = Start-Process -FilePath $player -ArgumentList "-volleyCheck -logFile `"$log`"" -WindowStyle Hidden -PassThru -Wait
Select-String -LiteralPath $log -Pattern 'Saved frame','Smoke pass','Smoke text feedback','Smoke approach jump','Exception'
if ($run.ExitCode -ne 0) { throw "图形检查失败，退出码 $($run.ExitCode)，请查看 $log" }
```

需要检查手部时，在 `-volleyCheck` 后加 `-rigPreview D:/VolleyChecks/Hands`，指定一个独立的输出目录。程序会把实况和回放中同一帧的 49 个节点逐个比对，输出正面垫球、传球、拦网、扣吊和扑救的近景。增加 `-netMotion` 则输出球员转台以及两条触网轨迹的序列帧。追加 `-rigMotion` 会在其下的 `motion` 生成连续 PNG。每个物理步采一张图，触球帧只采一次。按 24 fps 编码时全段为五分之一速。同名图片会被覆盖。

[PreviewSmokeTest](../Assets/ProjectVolley/Runtime/PreviewSmokeTest.cs) 在独立临时目录复查以下行为。

1. 从清单进入 REC-001，核实垫球后越过二传测量高度并落地。
2. 模拟键盘输入中文，以 Ctrl + Enter 保存一条反馈，核对球次数据和本轮计数。
3. 调用换轮指令，重新读取进度，检查上一轮记录仍在、新一轮试打状态已清空，再进入第 2 轮 DEF-009。实际鼠标点击和二次确认仍需手测。
4. 检查助跑起跳和落地。用退出码判断是否成功，`Smoke pass` 是一球数据的日志前缀。
5. [回放自动检查](../Assets/ProjectVolley/Runtime/ReplaySmokeTest.cs) 用模拟键鼠定位触球、前后逐帧、切换自由镜头、拖动时间轴，检查长时间等待抛球、漏接落地、退出恢复，验证跨轮次复查会新建一条意见并保持旧意见内容不变。额外对比鱼跃、翻滚、扣球、二传和拦网的角色部件坐标、旋转和缩放。

检查只截取游戏相机画面，临时缓存中的 `volley-court.png`、`volley-athlete.png`、`volley-side.png` 和 `volley-jump.png` 分别对应第一人称、背后、侧面和起跳。路径见日志中的 `Saved frame`。

### 本地输入复测

可选环境变量 `VOLLEY_TEST_NOTES` 指向包含反馈和逐帧轨迹的本地目录。只有在 `-volleyCheck` 检查中读取。选择与当前骨架布局兼容的轨迹，例如 0.6.0 的 49 节点存档。脚本把当时每一帧的输入交给新版同一练习，日志中的 `Input audit` 列出触球变化和臂长峰值。另行核对未涉及发球的原始喂球参数。检查结果写入测试日志，不导入新版反馈列表。

新版可能改变抛球高度、起始朝向、移动距离和按键，旧输入不保证命中。需要看当时的完整姿态时，用原版的 L 打开记录。运动参数调整后，另测按新节奏能否完成动作。

可用 [动作复核流程](MotionReview.md) 多机位复拍，输出 120 Hz 关节、速度及阶段信息。

### 回放手测

[ReplayTake](../Assets/ProjectVolley/Runtime/ReplayTake.cs) 按 120 Hz 保存球和球员关节的状态。每球最多 12 秒，出球前仅保留最近 2 秒，首次落地后最多再保留 1.5 秒。[ReplayCamera](../Assets/ProjectVolley/Runtime/ReplayCamera.cs) 独立控制观察机位，运动画面无声。提交反馈时由 [ReplayArchive](../Assets/ProjectVolley/Runtime/ReplayArchive.cs) 将轨迹压缩写入本地。校验工具会在隔离目录做存档读回和逐帧输入复算。

1. 先完成一次正面垫球，再按 V、C 检查触球帧。漏接一球，落地后重试，C 应定位首次落地。用左右方向键核对每步约 8.33 毫秒，拖动进度条到两端，检查 Home、空格和四档速度。
2. 按 Tab 测试环绕球员、自由飞行和环绕球体。右键拖动与滚轮只控制镜头，自由飞行的 Q、E 不应切训练模式或重发。按 V 或 Esc 返回，确认训练状态与进入前相符。
3. 下一球触球或落地前回看上一球，按 B 检查反馈框里的球次。使用测试数据验证反馈保存了对应的回放时刻和镜头。新球触球或首次落地后再按 V，应切换到最新一球。重新启动程序，确认回放已清空，已保存的意见和轮次仍在。详见[回放操作](Controls.md#单球回放)。

### 技术清单和反馈复查

- [SkillCatalog](../Assets/ProjectVolley/Runtime/SkillCatalog.cs) 定义编号、分组、说明和开放状态。[SkillMenu](../Assets/ProjectVolley/Runtime/SkillMenu.cs) 每页显示 9 项。复查 12 项的一传接发或扑救防守时，试试键盘跨页、滚轮操作、鼠标点选、未开放条目和 M / Esc 返回。
- [SkillProgress](../Assets/ProjectVolley/Runtime/SkillProgress.cs) 用 `TrainingRounds.json` 保存轮次、已试打编号和最近项目，从各条反馈的 `telemetry.drill` 和 `telemetry.round` 统计本轮与历史条数。无轮次的旧记录计入历史。用独立测试数据复查换轮的取消和确认，不要为验证功能重置玩家的真实进度。
- 发行包的数据根目录为 `%USERPROFILE%\AppData\LocalLow\ProjectVolley\ProjectVolley\Releases\v0.10.8\<构建编号>`。同版本重打包时以 `ProjectVolley.build.json` 中的构建编号定位对应的 `Feedback` 子目录。用 [ReadFeedback.ps1](../Tools/ReadFeedback.ps1) 读取本轮记录，或指定 `-DataRoot` 指向隔离数据目录。完整用法见[复查命令](Feedback.md#用-powershell-复查)。
- 还需手动验证真实键鼠输入、镜头舒适度、音效、中文输入法、麦克风权限及录音质量。自动检查无法判断某个来球更适合跨步还是鱼跃。

### 打包

构建和检查通过后，在仓库根目录用 PowerShell 7 运行 [PackageWindows.ps1](../Tools/PackageWindows.ps1)。

```powershell
.\Tools\PackageWindows.ps1
```

脚本从 `Builds\v0.10.8` 取得程序、数据和运行库，附上[试玩说明](试玩说明.txt)和[技术清单](技术清单.html)，读取工程版本并生成 `Artifacts\ProjectVolley-v0.10.8-Windows-x64.zip`。它会核对关键文件、排查意外打包的反馈目录并输出 SHA-256。已有同名包时可加 `-Suffix '-r2'` 以保留旧版。分发前建议换一个空目录解压，再对解压出的程序运行上述检查。复查脚本保留在源码仓库中。

## 编辑器与版本控制

- VS Code 的 [扩展推荐](../.vscode/extensions.json) 和 [调试配置](../.vscode/launch.json) 随仓库保存。在编辑器中启动 Play 后可从 VS Code 附加调试。
- 图形模板来自当前 Unity 编辑器随附的 Universal 3D 空白模板。球馆、运动员和排球由运行时代码生成。[FeedPreview](../Assets/ProjectVolley/Runtime/FeedPreview.cs) 直接读取 Input System 的键盘和鼠标，修改模板通用输入表不会改变训练键位。
- Git 跟踪 Assets 及其 .meta、Packages、ProjectSettings、Docs 和 Tools。引擎缓存、构建产物、编辑器生成的工程文件和个人设置留在本机。模型、分层贴图、音频和视频按 [.gitattributes](../.gitattributes) 使用 LFS。
- 本机使用仓库级 GitHub CLI 凭据助手，避免旧 Git 凭据缓存复用过期登录。只为该仓库的 origin 设为直连，不影响其他仓库的代理。其他工作站按自己的网络环境配置。
- 切勿提交个人凭据、许可证、绝对路径日志、调试截图或第三方受限资源。提交前用 `git status --short` 和 `git diff --cached --stat` 检查范围。

## 随挥复查

Unity 自检的 Swing 日志记录双模式下早按、正常和晚按的起势偏移，以及触球前后各四帧与触球帧的手腕速度。用角色局部坐标排除助跑和起跳产生的位移。另测过晚、无按键、重复按键和未触球。

在图形检查的启动参数中加 `-rigPreview <空目录> -powerMotion`，将在其 `motion` 子目录依次输出扣球侧面、扣球斜上方、大力跳发侧面和大力跳发斜上方。每段 128 帧，段内从 0 开始编号，第 58 帧为触球。用同一输入重算，核对触球瞬间、向前伸展和落地时手腕相对肩、腰的位置。


## 用旧输入拍摄新版动作

将 VOLLEY_TEST_NOTES 指向只读的旧反馈目录。在隔离检查命令中使用 `-rigPreview D:/VolleyChecks/Review -auditMotion ATK-001:15:208:126:2`。参数依次是技术编号、球次、首帧、输出帧数和采样步长，多段用半角逗号隔开。程序取该编号和球次最新的一份有效记录，在新场景里按原始指令重算并将 PNG 写入 motion。步长 2 时按 30 fps 播放为半速。请指定新的输出目录，并根据旧记录长度调整范围。


## 沙排验证

编辑器的 TrainingChecks 会执行 BeachRules.Verify 和 BeachMatch.Verify，覆盖计分、换边、拦网计次、反向跑动时的接应预算和完整赛制的逻辑推演。用 Windows 玩家测试时，另选空的输出目录，执行以下命令。它会创建实际四人骨架并检查手臂接触、回放返回后的姿势、脚本玩家输入和独立按键事件。还会在临时目录模拟同球多段录音、跨球、机位恢复、从存档追加和无触球文字记录。将 `-beachFilm` 添加到参数可导出同一次上手二传的全场、跟随、球员视角图像序列，以及另一球判分前后的近景。sand.csv 记录实机沙地音效的触发物理步、球员、样本、音量、声像和音高。sounds.csv 还包含击球、触网和滑沙。

- 加 `-beachScout` 采集触球和低机位近景、声音样本，以及 reception 目录下的 14 条接发对照。运行 `python -B Tools/beach_reception_review.py "$out/reception"` 从原始轨迹复核同球、按键、微调和实际出球。对照选择同一个第三球发球方向，在相同站位重开该球，不代表连续比赛。运行 `python -B Tools/beach_view_review.py "$out/audit" "$out/reception"` 按头骨、视线和镜头比例重建球心画面坐标，核对方向键轴和标注画面。球心出画、手遮挡和整球消失需要分别看。
- 在相同采集目录运行 `python -B Tools/beach_audio_review.py "$out" --mix "$out/listening"` 检查触球与声音时点，并用程序导出的干声做双声道试听。它没有使用扬声器或麦克风。使用 `-beachPilot -pilotFilm` 重放输入时，每个音效另写入 timeline.csv，供实机画面配音对齐。
- 另起空目录用 `-beachStandard` 进行三局两胜测试，环境变量 `VOLLEY_STANDARD_SEED` 可指定种子。每球输出完整评分前后轨迹，检查单次得分与局末切换。

```powershell
$out = Join-Path $PWD ('Artifacts/Beach-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $out
$flags = "-volleyCheck -beachCheck `"$out`" -screen-width 1280 -screen-height 720 -screen-fullscreen 0 -logFile `"$out/player.log`""
Start-Process -FilePath 'Builds/v0.10.8/ProjectVolley.exe' -ArgumentList $flags -WindowStyle Hidden -Wait
Select-String -Path "$out/player.log" -Pattern 'Beach player check|Beach manual|Beach feedback|Beach sand|Beach controls|Exception'
```
