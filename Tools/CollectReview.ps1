[CmdletBinding()]
param(
    [string]$Build,
    [string]$Output,
    [switch]$PlanOnly
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$Build) {
    $version = (Select-String -LiteralPath (Join-Path $root 'ProjectSettings/ProjectSettings.asset') -Pattern '^  bundleVersion: ([\d.]+)$').Matches.Groups[1].Value
    $Build = Join-Path $root "Builds/v$version"
}
$Build = (Resolve-Path -LiteralPath $Build).Path
$player = Join-Path $Build 'ProjectVolley.exe'
$stamp = Get-Content -LiteralPath (Join-Path $Build 'ProjectVolley.build.json') -Raw | ConvertFrom-Json
if (!(Test-Path -LiteralPath $player -PathType Leaf) -or $stamp.buildId -notmatch '^[a-f0-9]{32}$' -or
    (Get-FileHash -LiteralPath (Join-Path $Build 'ProjectVolley_Data/Managed/Assembly-CSharp.dll')).Hash -ne $stamp.codeSha256) {
    throw 'Invalid build or player assembly'
}
if (!$Output) {
    $Output = Join-Path $root ("Artifacts/ReviewRounds/{0}/samples-{1}" -f $stamp.buildId, [guid]::NewGuid().ToString('N'))
}
$Output = [IO.Path]::GetFullPath($Output)
if (Test-Path -LiteralPath $Output) { throw 'Select a new recording directory' }
$env:PYTHONUTF8 = '1'
$turns = & python -B (Join-Path $PSScriptRoot 'turn_review.py') --cuts
if ($LASTEXITCODE -or !$turns) { throw 'Missing turn tests' }
$pics = ('DEF-002-L','DEF-002-R','DEF-005','DEF-009','ATK-001','BLK-001','REC-005-L','SET-001','SRV-005','RUN-10' |
    ForEach-Object { $_ + ':0:0:67:7' }) -join ','
$base = '-auditFull -auditGait -auditSuite -auditOnly -batchmode'
$pro = "$base -auditPro -auditIntent -auditMotion $turns"
$window = '-screen-width 1280 -screen-height 720 -screen-fullscreen 0'
$runs = [ordered]@{
    final = "-beachScout $window"
    pro = "$pro -auditFirst"
    easy = "$base -auditFirst"
    early = "$pro -auditBias -2"
    late = "$pro -auditBias 2"
    return = '-auditFull -auditPro -auditReturn -auditOnly -batchmode -auditMotion SRV-005:0:188:235:2,SRV-004:0:188:235:2,SRV-001:0:92:235:2'
    shots = "-auditFull -auditPro -auditIntent -auditAngles -auditCourt -auditMotion $pics $window"
}
Write-Output "Build $($stamp.buildId) -> $Output"
if (!$PlanOnly) {
    & python -B (Join-Path $PSScriptRoot 'review_round.py') start $Build
    if ($LASTEXITCODE) { throw 'Could not open review' }
    [void][IO.Directory]::CreateDirectory($Output)
    Copy-Item -LiteralPath (Join-Path $Build 'ProjectVolley.build.json') -Destination $Output
}
foreach ($name in $runs.Keys) {
    $folder = Join-Path $Output $name
    $entry = if ($name -eq 'final') { '-beachCheck' } else { '-rigPreview' }
    $log = if ($name -eq 'final') { "$folder.player.log" } else { "$folder.log" }
    $opts = "-volleyCheck $entry `"$folder`" $($runs[$name]) -force-d3d11 -logFile `"$log`""
    if ($PlanOnly) { Write-Output $opts; continue }
    if ((Get-Content -LiteralPath (Join-Path $Build 'ProjectVolley.build.json') -Raw | ConvertFrom-Json).buildId -ne $stamp.buildId) {
        throw 'Build changed during review'
    }
    $p = Start-Process -FilePath $player -ArgumentList $opts -WindowStyle Hidden -PassThru
    if (!$p.WaitForExit(900000)) {
        $p.Kill()
        throw "Review timeout. See $log"
    }
    $done = if ($name -eq 'final') { 'Beach controls PASS' } else { 'Replay check complete: True' }
    if ($p.ExitCode -or !(Select-String -LiteralPath $log -SimpleMatch $done -Quiet)) { throw "Review failed. See $log" }
}
if (!$PlanOnly) {
    & python -B (Join-Path $PSScriptRoot 'review_metrics.py') $Output
    if ($LASTEXITCODE) { throw "Inspect the diagnostics in $Output/metrics. Keep all reviewer assignments." }
}
