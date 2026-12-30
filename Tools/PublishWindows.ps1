[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Run,
    [switch]$VerifyOnly
)

# Only promote the unpacked and reviewed archive. Do not run Unity here.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = (Select-String -LiteralPath (Join-Path $root 'ProjectSettings/ProjectSettings.asset') -Pattern '^  bundleVersion: ([\d.]+)$').Matches.Groups[1].Value
if (!$version) { throw 'Missing player version' }
$candidates = Join-Path $root 'Artifacts/Candidates'
$build = Join-Path $candidates "v$version"
$package = "ProjectVolley-v$version-Windows-x64.zip"
$zip = Join-Path $candidates $package
$target = Join-Path $root "Builds/v$version"
$output = Join-Path $root "Artifacts/$package"
$runRoot = (Resolve-Path -LiteralPath $Run).Path
$tested = Join-Path $runRoot 'ship'
$stamp = Get-Content -Raw -LiteralPath (Join-Path $build 'ProjectVolley.build.json') | ConvertFrom-Json
if ($stamp.modified -or $stamp.version -ne $version -or $stamp.buildId -notmatch '^[0-9a-f]{32}$') {
    throw 'Invalid or modified candidate'
}
if ((Test-Path -LiteralPath $target) -or (Test-Path -LiteralPath $output)) {
    throw 'A published version already exists'
}
$review = Get-Content -LiteralPath (Join-Path $root "Docs/Review-$version.md") -Raw
if (!$review.Contains($stamp.buildId)) { throw 'Review notes must identify this exact candidate' }
$status = & python -B (Join-Path $root 'Tools/review_round.py') status $build
$code = $LASTEXITCODE
if ($code -notin 0,1 -or !$status -or $status[-1] -notmatch '^24/24 recorded, 0 missing or stale,') {
    throw 'Incomplete review or outdated evidence'
}
Write-Output $status[-1]
$metrics = Select-String -LiteralPath (Join-Path $runRoot 'fresh.jobs.log') -Pattern '^\w+ \d+$'
$jobs = @($metrics | ForEach-Object { $_.Line.Split(' ')[0] } | Sort-Object -Unique)
if ($jobs.Count -lt 24 -or ($metrics.Line -match ' [1-9]\d*$')) { throw 'Incomplete or failed automatic checks' }
foreach ($job in $jobs) {
    if (!(Test-Path -LiteralPath (Join-Path $runRoot "fresh/metrics/$job.txt") -PathType Leaf)) {
        throw "Missing automatic report $job"
    }
}
$metadata = Join-Path $runRoot 'fresh/ProjectVolley.build.json'
if ((Get-Content -Raw -LiteralPath $metadata | ConvertFrom-Json).buildId -ne $stamp.buildId) {
    throw 'Tested a different build'
}
$checks = @{
    'fresh/final' = 'Beach controls PASS'
    'fresh/boundary' = 'Beach boundary PASS'
    'keyboard' = 'Replay check complete: True'
    'shiptraining' = 'Replay check complete: True'
    'standard' = 'Beach standard PASS'
    'standardB' = 'Beach standard PASS'
    'shipstd' = 'Beach standard PASS'
    'shipcheck' = 'Beach feedback PASS'
    'guideRun' = 'Guide check PASS'
    'guideZip' = 'Guide check PASS'
    'modes' = 'Mode selection PASS'
}
foreach ($item in $checks.GetEnumerator()) {
    if (!(Select-String -Quiet -LiteralPath (Join-Path $runRoot ($item.Key+'.player.log')) -SimpleMatch $item.Value)) {
        throw "Missing player test $($item.Key)"
    }
}
foreach ($sample in 'pro','easy','early','late','return','shots','lateShots') {
    $log = Join-Path $runRoot "fresh/$sample.log"
    if (!(Select-String -Quiet -LiteralPath $log -SimpleMatch 'Replay check complete: True')) {
        throw "Missing motion test $sample"
    }
}
$expected = (Get-Content -LiteralPath (Join-Path $runRoot 'zip.sha256') -Raw).Trim()
if ((Get-FileHash -LiteralPath $zip).Hash -ne $expected) { throw 'Archive changed since testing' }
# Check all archive members against both the candidate and the tested unpack.
$check = @'
import hashlib, json, sys, zipfile
from pathlib import Path
build, actual, archive = map(Path, sys.argv[1:])
def check(value, reason):
    if not value:
        raise ValueError(reason)
with zipfile.ZipFile(archive) as source:
    files = [i for i in source.infolist() if not i.is_dir()]
    names = {i.filename.replace(chr(92), "/") for i in files}
    check(len(names) == len(files), "Duplicate member")
    check(names == {p.relative_to(actual).as_posix() for p in actual.rglob("*") if p.is_file()}, "Unpacked file mismatch")
    check({"ProjectVolley.exe", "ProjectVolley.build.json", "ProjectVolley_Data/Managed/Assembly-CSharp.dll"} <= names, "Not a player")
    for info in files:
        name = info.filename.replace(chr(92), "/")
        check(not any(v in name.lower() for v in ("feedback/", ".jsonl", ".pdb")), "Unexpected private content")
        digest = hashlib.sha256(source.read(info)).digest()
        for path in (actual / name, build / name):
            check(hashlib.sha256(path.read_bytes()).digest() == digest, "Changed member " + name)
    print(len(files), "candidate files verified")
'@
$check | & python -B - $build $tested $zip
if ($LASTEXITCODE) { throw 'Archive validation failed' }
if ($VerifyOnly) { return }
[void][IO.Directory]::CreateDirectory((Split-Path -Parent $target))
[IO.Compression.ZipFile]::ExtractToDirectory($zip,$target)
[IO.File]::Copy($zip,$output,$false)
Write-Output (Join-Path $target 'ProjectVolley.exe')
Write-Output $output
