[CmdletBinding()]
param([string]$Suffix = '')

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$build = Join-Path $root 'Builds\Calibration'
$artifacts = Join-Path $root 'Artifacts'
if ($Suffix -notmatch '^[A-Za-z0-9._-]*$') { throw 'Invalid package suffix' }
$version = (Select-String -LiteralPath (Join-Path $root 'ProjectSettings\ProjectSettings.asset') -Pattern '^  bundleVersion: ([\d.]+)$').Matches.Groups[1].Value
if (-not $version) { throw 'No build version' }
$archive = Join-Path $artifacts "ProjectVolley-v$version-Windows-x64$Suffix.zip"
if (Test-Path -LiteralPath $archive) { throw "Archive already exists. Specify -Suffix for another package." }
$required = @('ProjectVolley.exe','UnityPlayer.dll','ProjectVolley_Data\Managed\Assembly-CSharp.dll',
    'ProjectVolley_Data\globalgamemanagers','MonoBleedingEdge\EmbedRuntime\mono-2.0-bdwgc.dll')
foreach ($name in $required) {
    if (-not (Test-Path -LiteralPath (Join-Path $build $name) -PathType Leaf)) { throw "Missing $name" }
}
[void][IO.Directory]::CreateDirectory($artifacts)
$notes = Get-Item -LiteralPath (Join-Path $root 'Docs\试玩说明.txt')
$list = Get-Item -LiteralPath (Join-Path $root 'Docs\技术清单.html')
Copy-Item -LiteralPath $notes.FullName,$list.FullName -Destination $build
$files = Get-ChildItem -LiteralPath $build -Force | Where-Object {
    $_.Name -in @('ProjectVolley.exe','UnityCrashHandler64.exe','ProjectVolley_Data','MonoBleedingEdge','D3D12',$notes.Name,$list.Name) -or $_.Extension -eq '.dll'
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
