# 开发环境与复查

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

最后一项直接链接 [CalibrationMath.cs](../Assets/ProjectVolley/Runtime/CalibrationMath.cs)，检查按住空格的时长与起跳高度、最后三分之一窗口、D90 换算和 DEF-001 参考轨迹。它能单独运行。动画、实际碰撞和手感仍需在 Unity 中验证。

## Windows 本地构建

关掉同一项目的编辑器实例，再执行下面命令。构建入口会打开 TrainingLab 并检查模板引用与落点。输出在 `Builds\Windows`。分发时保留程序和运行库，排除 Unity 自动生成的 `*_BackUpThisFolder_ButDontShipItWithYourGame` 目录。

```powershell
$editor = 'D:\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe'
$flags = "-batchmode -nographics -quit -projectPath `"$PWD`" -executeMethod ProjectVolley.Editor.LabChecks.BuildWindows -logFile `"$PWD\build.log`""
$build = Start-Process -FilePath $editor -ArgumentList $flags -WindowStyle Hidden -PassThru -Wait
if ($build.ExitCode -ne 0) { throw '请查看 build.log' }
```

构建后在 `ProjectVolley.exe` 后加 `-volleyCheck` 可以做一次无人值守的图形检查。它只保存游戏自身渲染的两个视角，写入 Unity 临时缓存目录并退出。Player 日志中可查找 `Saved frame` 与两次 `DEF-001` 落地记录。

## 编辑器与版本控制

- VS Code 的 [扩展推荐](../.vscode/extensions.json) 和 [调试配置](../.vscode/launch.json) 随仓库保存。在编辑器中启动 Play 后可从 VS Code 附加调试。
- 图形模板来自当前 Unity 编辑器随附的 Universal 3D 空白模板，使用场景、渲染设置和 Input System 基础资源。初始导入后由编辑器维护包锁和资产标识。排球控制尚未绑定到模板的通用输入表。
- Git 跟踪 Assets 及其 .meta、Packages、ProjectSettings、Docs 和 Tools。引擎缓存、构建产物、编辑器生成的工程文件和个人设置留在本机。模型、分层贴图、音频和视频按 [.gitattributes](../.gitattributes) 使用 LFS。
- 本机使用仓库级 GitHub CLI 凭据助手，避免旧 Git 凭据缓存复用过期登录。只为该仓库的 origin 设为直连，不影响其他仓库的代理。其他工作站按自己的网络环境配置。
- 切勿提交个人凭据、许可证、绝对路径日志、调试截图或第三方受限资源。提交前用 `git status --short` 和 `git diff --cached --stat` 检查范围。
