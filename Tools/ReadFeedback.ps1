<#
.SYNOPSIS
    查看训练和沙排反馈。默认按保存时间从早到晚列出训练当前轮和沙排各局。
.DESCRIPTION
    仅在本机读取 Feedback 目录的完整 JSON 记录，列出关联录音路径，不播放或上传录音。
    默认读取当前发行包。-Manifest 指向另一个发行包的 ProjectVolley.build.json。
    -DataRoot 显式指定含 TrainingRounds.json 和 Feedback 的单版目录（也可指定旧版根目录）。
    旧记录没有轮次时，仅在 -All 下列出。-AsObject 保留完整的 Telemetry 供后续分析。
.EXAMPLE
    .\Tools\ReadFeedback.ps1
.EXAMPLE
    .\Tools\ReadFeedback.ps1 -Drill BCH-2V2
.EXAMPLE
    .\Tools\ReadFeedback.ps1 -Round 2 -Drill REC-005-L
.EXAMPLE
    .\Tools\ReadFeedback.ps1 -All -Drill DEF-009 -NewestFirst
.EXAMPLE
    .\Tools\ReadFeedback.ps1 -All -AsObject | Group-Object Drill
#>
[CmdletBinding(DefaultParameterSetName = 'Current')]
param(
    [Parameter(Mandatory = $true, ParameterSetName = 'Specific')]
    [ValidateRange(1, 2147483647)]
    [int]$Round,

    [Parameter(Mandatory = $true, ParameterSetName = 'History')]
    [Alias('AllHistory')]
    [switch]$All,

    [Alias('Id')]
    [string]$Drill,
    [switch]$NewestFirst,
    [switch]$AsObject,
    [string]$Manifest,
    [string]$DataRoot
)

$ErrorActionPreference = 'Stop'
if (-not $DataRoot) {
    if (-not $Manifest) {
        $project = Split-Path -Parent $PSScriptRoot
        $version = (Select-String -LiteralPath (Join-Path $project 'ProjectSettings\ProjectSettings.asset') -Pattern '^  bundleVersion: ([\d.]+)$').Matches.Groups[1].Value
        $Manifest = Join-Path $project "Builds\v$version\ProjectVolley.build.json"
    }
    $stamp = Get-Content -LiteralPath $Manifest -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($stamp.version -notmatch '^\d+(\.\d+)+$' -or $stamp.buildId -notmatch '^[a-f0-9]{32}$') { throw '无法确认发行版' }
    $DataRoot = Join-Path $env:USERPROFILE "AppData\LocalLow\ProjectVolley\ProjectVolley\Releases\v$($stamp.version)\$($stamp.buildId)"
}
$explicitRound = $PSBoundParameters.ContainsKey('Round')
$folder = Join-Path $DataRoot 'Feedback'
if (-not $All -and -not $Round) {
    $state = Join-Path $DataRoot 'TrainingRounds.json'
    $Round = 1
    if (Test-Path -LiteralPath $state -PathType Leaf) {
        try {
            $current = Get-Content -LiteralPath $state -Raw -Encoding UTF8 | ConvertFrom-Json
            if ([int]$current.round -lt 1) { throw '缺少轮次' }
            $Round = [int]$current.round
        }
        catch { throw "无法读取当前轮次。可以使用 -Round 指定轮次。文件 $state" }
    }
}

function Format-TrialSeconds($Value) {
    if ($null -eq $Value) { return '—' }
    return ('{0:0.000} s' -f [double]$Value)
}

function Read-TrialNote([System.IO.FileInfo]$File) {
    $entry = Get-Content -LiteralPath $File.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($null -eq $entry -or $null -eq $entry.telemetry) { throw '缺少训练数据' }
    $t = $entry.telemetry
    if (-not $All -and ($t.drill -ne 'BCH-2V2' -or $explicitRound) -and [int]$t.round -ne $Round) { return }
    if ($Drill -and $t.drill -ne $Drill) { return }

    # The Unity recorder writes ISO UTC. Newer PowerShell may parse it as DateTime.
    $saved = $File.LastWriteTimeUtc
    if ($entry.savedUtc -is [datetime]) {
        $saved = $entry.savedUtc.ToUniversalTime()
    }
    elseif ($entry.savedUtc) {
        $parsed = [DateTimeOffset]::MinValue
        if ([DateTimeOffset]::TryParse([string]$entry.savedUtc, [CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::AssumeUniversal, [ref]$parsed)) {
            $saved = $parsed.UtcDateTime
        }
    }
    $audio = $null
    $recording = [string]$entry.audioFile
    if ($recording -and $recording -match '^[^\\/:]+\.wav$') {
        $audio = Join-Path $File.DirectoryName $recording
    }

    $track = [System.IO.Path]::ChangeExtension($File.FullName,'jsonl.gz')
    if ($entry.trajectoryFile -ne [System.IO.Path]::GetFileName($track) -or
        -not (Test-Path -LiteralPath $track -PathType Leaf)) { $track = $null }
    [pscustomobject]@{
        SavedUtc = $saved
        Build = $t.build
        BuildId = $t.buildId
        Commit = $t.sourceCommit
        CodeSha256 = $t.codeSha256
        ProfileSha256 = $t.profileSha256
        Round = [int]$t.round
        Drill = [string]$t.drill
        Title = [string]$t.title
        Result = [string]$t.result
        Text = [string]$entry.text
        AudioPath = $audio
        TrajectoryPath = $track
        JsonPath = $File.FullName
        TrialId = $entry.trialId
        Summary = $entry.summary
        Telemetry = $t
    }
}

$records = @(
    if (Test-Path -LiteralPath $folder -PathType Container) {
        foreach ($file in Get-ChildItem -LiteralPath $folder -Filter '*.json' -File) {
            try { Read-TrialNote $file }
            catch { Write-Warning "跳过无法读取的记录 $($file.Name)" }
        }
    }
)
$sorted = $records | Sort-Object SavedUtc, JsonPath -Descending:$NewestFirst
if ($AsObject) { $sorted; return }

$scope = if ($All) { '全部轮次与各局' } elseif ($Drill -eq 'BCH-2V2') {
    if ($explicitRound) { "第 $Round 局" } else { '沙排各局' }
} elseif ($explicitRound -or $Drill) { "第 $Round 轮" } else { "训练第 $Round 轮和沙排各局" }
if ($Drill) { $scope += " / $Drill" }
"$scope  ·  $($records.Count) 条反馈  ·  本机时间"
"目录    $DataRoot"
foreach ($item in $sorted) {
    $t = $item.Telemetry
    $beach = $item.Drill -eq 'BCH-2V2'
    $label = if ($beach) { "第 $($item.Round) 局" } elseif ($item.Round -gt 0) { "第 $($item.Round) 轮" } else { '未标轮次' }
    $time = $item.SavedUtc.ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss')
    $body = if ($t.bodyPart) { "  ·  $($t.bodyPart)" } else { '' }
    $press = if ($null -ne $t.clickTime -and ($t.presses -gt 0 -or $t.clickTime -ge 0)) { $t.clickTime }
    $hit = if ($t.contacted) { $t.contactTime }
    $ground = if ($t.landed) { $t.landingTime }
    $jump = if ($t.jumps -gt 0) { $t.jumpTime }
    $text = if ($item.Text) { $item.Text } else { '（无文字）' }
    $audio = if ($item.AudioPath) { $item.AudioPath } else { '（无录音）' }

    ''
    "$time  |  $label  |  $($item.Drill)  $($item.Title)  |  $($t.mode)  #$($t.number)"
    "  结果    $($item.Result)$body  ·  $($t.feedbackPhase)  ·  $($t.view)"
    if ($beach) {
        $v = $t.beachView
        "  定位    $(Format-TrialSeconds $v.time)   物理步 $($v.tick)–$($v.nextTick)   视角 $($v.camera)   焦点球员 $([int]$v.focus+1)   视场角 $($v.fov)°"
    } else {
        "  时机    预计 $(Format-TrialSeconds $t.predictedTime)    按键 $(Format-TrialSeconds $press)    起跳 $(Format-TrialSeconds $jump)    触球 $(Format-TrialSeconds $hit)    球落地 $(Format-TrialSeconds $ground)"
        if ($null -ne $t.actionPressTime -and $t.actionPressTime -ge 0 -and $null -ne $t.scheduledActionTime) {
            $offset = 1000 * ($t.scheduledActionTime - $t.actionPressTime)
            "  动作    触发按键 $(Format-TrialSeconds $t.actionPressTime)    起势 $(Format-TrialSeconds $t.scheduledActionTime)    校正 $('{0:+0.0;-0.0;0.0}' -f $offset) 毫秒"
        }
        if ($null -ne $t.replay) {
            "  回放    $($t.replay.camera)    第 $($t.replay.frameIndex) 帧    时间轴 $(Format-TrialSeconds $t.replay.seconds)    相对喂球 $(Format-TrialSeconds $t.replay.fromFeed)"
        }
    }
    "  意见    $text"
    "  录音    $audio"
    "  记录    $($item.JsonPath)"
    if ($item.TrajectoryPath) { "  逐帧    $($item.TrajectoryPath)" }
}
