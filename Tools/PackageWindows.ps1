[CmdletBinding()]
param([string]$Suffix = '')

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $root 'Artifacts\Candidates'
if ($Suffix -notmatch '^[A-Za-z0-9._-]*$') { throw 'Invalid package suffix' }
$version = (Select-String -LiteralPath (Join-Path $root 'ProjectSettings\ProjectSettings.asset') -Pattern '^  bundleVersion: ([\d.]+)$').Matches.Groups[1].Value
if (-not $version) { throw 'No build version' }
$build = Join-Path $artifacts "v$version"
$stamp = Get-Content -Raw -LiteralPath (Join-Path $build 'ProjectVolley.build.json') | ConvertFrom-Json
if ($stamp.modified -or $stamp.version -ne $version -or $stamp.buildId -notmatch '^[0-9a-f]{32}$' -or
    $stamp.codeSha256 -ne (Get-FileHash -LiteralPath (Join-Path $build 'ProjectVolley_Data\Managed\Assembly-CSharp.dll')).Hash) {
    throw 'Release manifest does not match the player'
}
$archive = Join-Path $artifacts "ProjectVolley-v$version-Windows-x64$Suffix.zip"
if (Test-Path -LiteralPath $archive) { throw "Archive already exists. Specify -Suffix for another package." }
$required = @('ProjectVolley.exe','ProjectVolley.build.json','UnityPlayer.dll','ProjectVolley_Data\Managed\Assembly-CSharp.dll',
    'ProjectVolley_Data\globalgamemanagers','MonoBleedingEdge\EmbedRuntime\mono-2.0-bdwgc.dll')
foreach ($name in $required) {
    if (-not (Test-Path -LiteralPath (Join-Path $build $name) -PathType Leaf)) { throw "Missing $name" }
}
[void][IO.Directory]::CreateDirectory($artifacts)
$notes = Get-Item -LiteralPath (Join-Path $root 'Docs\试玩说明.txt')
$list = Get-Item -LiteralPath (Join-Path $root 'Docs\技术清单.html')
# The printed profile path and both title lines must follow the build.
$guide = [IO.File]::ReadAllText($notes.FullName)
$checklist = [IO.File]::ReadAllText($list.FullName)
if (-not $guide.Split("`n")[0].TrimEnd().EndsWith("Windows x64  $version")) {
    throw 'Stale player guide title'
}
if (-not $guide.Contains("\Releases\v$version\<构建编号>\Feedback") -or
    -not $checklist.Contains("PROJECTVOLLEY　/　$version</b>")) {
    throw 'Profile path or checklist version does not match the build'
}
Copy-Item -LiteralPath $notes.FullName,$list.FullName -Destination $build
$files = Get-ChildItem -LiteralPath $build -Force | Where-Object {
    $_.Name -in @('ProjectVolley.exe','ProjectVolley.build.json','UnityCrashHandler64.exe','ProjectVolley_Data','MonoBleedingEdge','D3D12',$notes.Name,$list.Name) -or $_.Extension -eq '.dll'
} | Select-Object -ExpandProperty FullName
Compress-Archive -LiteralPath $files -DestinationPath $archive -CompressionLevel Optimal
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    $names = @($zip.Entries | ForEach-Object { $_.FullName.Replace('/', '\') })
    foreach ($name in ($required + $notes.Name + $list.Name)) {
        if ($name -notin $names) { throw "Archive missing $name" }
    }
    if ($names -match 'BackUpThisFolder|BurstDebugInformation|(^|\\)Feedback\\|\.pdb$') {
        throw 'Unexpected local data in package'
    }
    Write-Output "$archive ($($names.Count) entries)"
} finally { $zip.Dispose() }
Get-FileHash -LiteralPath $archive -Algorithm SHA256
