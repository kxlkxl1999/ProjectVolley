# 开发环境与复查

**0.2.0 · 第一阶段**。启动本机构建 `Builds\Phase1\ProjectVolley.exe`，或打开 [TrainingLab.unity](../Assets/Scenes/TrainingLab.unity) 后按 Play。初始场景为 REC-001 正面垫球，默认第一人称、Easy、单球、正常速度。旧的 `Builds\Windows` 空场预览不包含本阶段功能。详见[训练场操作](TrainingLab.md)。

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
| [TrainingChecks.Verify](../Assets/ProjectVolley/Runtime/TrainingChecks.cs) | 用游戏中的 120 Hz 步进检查移动、制动、松开起跳、惯性、正面与左右垫球、同球重发、微调顺序和短吊够不到的反例 |
| [FeedbackDialog.Verify](../Assets/ProjectVolley/Runtime/FeedbackDialog.cs) | 中文 JSON 和模拟 PCM 音频的 WAV 关联，输出到工程 `Temp\VolleyChecks\<唯一目录>`。不打开麦克风或写入玩家反馈目录 |

修改统一运动员模板 [TrainingAthlete.asset](../Assets/ProjectVolley/TrainingAthlete.asset) 后重跑检查。检查依赖默认运动员的步幅、速度和预期站位，改动后需复核失败场景。训练场按固定时间步独立模拟球员与球，图形刷新率与物理频率分开。

## Windows 本地构建

关掉同一项目的编辑器实例，再执行下面命令。构建入口自动打开 TrainingLab 并执行上述 Unity 检查。输出在 `Builds\Phase1`。分发时保留程序、数据目录和运行库，排除 Unity 自动生成的 `*_BackUpThisFolder_ButDontShipItWithYourGame` 目录。

```powershell
$editor = 'D:\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe'
$flags = "-batchmode -nographics -quit -projectPath `"$PWD`" -executeMethod ProjectVolley.Editor.LabChecks.BuildWindows -logFile `"$PWD\build.log`""
$build = Start-Process -FilePath $editor -ArgumentList $flags -WindowStyle Hidden -PassThru -Wait
if ($build.ExitCode -ne 0) { throw '请查看 build.log' }
```

### 独立程序复查

在同一个 PowerShell 终端执行以下命令。保留图形设备，勿向独立程序传 `-nographics`。

```powershell
$player = Join-Path $PWD 'Builds\Phase1\ProjectVolley.exe'
$log = Join-Path $PWD 'volley-check.log'
$run = Start-Process -FilePath $player -ArgumentList "-volleyCheck -logFile `"$log`"" -WindowStyle Hidden -PassThru -Wait
Select-String -LiteralPath $log -Pattern 'Saved frame','Smoke pass','Exception'
if ($run.ExitCode -ne 0) { throw "图形检查失败，退出码 $($run.ExitCode)，请查看 $log" }
```

[PreviewSmokeTest](../Assets/ProjectVolley/Runtime/PreviewSmokeTest.cs) 自动垫一次 REC-001，核实触球后越过二传测量高度并落地，用模拟键盘在反馈框输入中文，通过 Ctrl + Enter 写入独立临时目录并核对球次数据，最后检查助跑起跳和落地。检查只截取游戏相机画面，临时缓存中的 `volley-court.png`、`volley-athlete.png`、`volley-side.png` 和 `volley-jump.png` 分别对应第一人称、背后、侧面和起跳。路径见日志中的 `Saved frame`。用退出码判断是否成功，`Smoke pass` 是一球数据的日志前缀。

还需手动验证真实键鼠输入、镜头舒适度、音效、中文输入法、麦克风权限与录音质量。按 B 暂停记录，见[反馈方法](Feedback.md)。玩家保存的记录位于 `%USERPROFILE%\AppData\LocalLow\ProjectVolley\ProjectVolley\Feedback`，不在仓库内。

### 打包

构建和检查通过后，在仓库根目录用 PowerShell 7 运行 `./Tools/PackageWindows.ps1`。脚本附上[试玩说明](试玩说明.txt)，将程序、数据和运行库压缩至 `Artifacts`，核对关键文件并输出 SHA-256。已有同名包时可加 `-Suffix '-r2'` 以保留旧版。分发前建议换一个空目录解压，再对解压出的程序运行上述检查。

## 编辑器与版本控制

- VS Code 的 [扩展推荐](../.vscode/extensions.json) 和 [调试配置](../.vscode/launch.json) 随仓库保存。在编辑器中启动 Play 后可从 VS Code 附加调试。
- 图形模板来自当前 Unity 编辑器随附的 Universal 3D 空白模板。球馆、运动员和排球由运行时代码生成。[FeedPreview](../Assets/ProjectVolley/Runtime/FeedPreview.cs) 直接读取 Input System 的键盘和鼠标，修改模板通用输入表不会改变训练键位。
- Git 跟踪 Assets 及其 .meta、Packages、ProjectSettings、Docs 和 Tools。引擎缓存、构建产物、编辑器生成的工程文件和个人设置留在本机。模型、分层贴图、音频和视频按 [.gitattributes](../.gitattributes) 使用 LFS。
- 本机使用仓库级 GitHub CLI 凭据助手，避免旧 Git 凭据缓存复用过期登录。只为该仓库的 origin 设为直连，不影响其他仓库的代理。其他工作站按自己的网络环境配置。
- 切勿提交个人凭据、许可证、绝对路径日志、调试截图或第三方受限资源。提交前用 `git status --short` 和 `git diff --cached --stat` 检查范围。
