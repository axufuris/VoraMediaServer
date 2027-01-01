#Requires -Version 7.2
[CmdletBinding()]
param(
    [string] $Dependencies = (Join-Path $PSScriptRoot 'dependencies.json'),
    [string] $Output = (Join-Path $PSScriptRoot 'out\bundle'),
    [string] $Downloads = (Join-Path $PSScriptRoot 'out\downloads')
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Import-Module (Join-Path $PSScriptRoot 'Bundle.psm1') -Force

$deps = Read-Dependencies $Dependencies
$work = Join-Path ([System.IO.Path]::GetDirectoryName($Output)) 'work'

foreach ($folder in @($Output, $work)) {
    if (Test-Path -LiteralPath $folder) { Remove-Item -LiteralPath $folder -Recurse -Force }
    New-Item -ItemType Directory -Path $folder | Out-Null
}

$tools = Join-Path $Output 'tools'
$postgres = Join-Path $Output 'postgres'
$licenses = Join-Path $Output 'licenses'
$redist = Join-Path $Output 'redist'

$ffmpegZip = Get-VerifiedDownload 'jellyfin-ffmpeg' $deps.ffmpeg $Downloads
Expand-ZipEntries -Zip $ffmpegZip -Destination $tools -Keep { param($name) $name -in @('ffmpeg.exe', 'ffprobe.exe') }

$fpcalcZip = Get-VerifiedDownload 'fpcalc' $deps.fpcalc $Downloads
Expand-ZipEntries -Zip $fpcalcZip -Destination $tools -Keep { param($name) $name -like '*/fpcalc.exe' -or $name -eq 'fpcalc.exe' }
Get-ChildItem -LiteralPath $tools -Directory | ForEach-Object {
    Move-Item -LiteralPath (Join-Path $_.FullName 'fpcalc.exe') -Destination $tools -Force
    Remove-Item -LiteralPath $_.FullName -Recurse -Force
}

$doviToolZip = Get-VerifiedDownload 'dovi_tool' $deps.doviTool $Downloads
Expand-ZipEntries -Zip $doviToolZip -Destination $tools -Keep { param($name) $name -eq 'dovi_tool.exe' }
New-Item -ItemType Directory -Force -Path (Join-Path $licenses 'dovi_tool') | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'notices\dovi_tool-LICENSE.txt') -Destination (Join-Path $licenses 'dovi_tool\LICENSE.txt')

$whisperZip = Get-VerifiedDownload 'whisper.cpp' $deps.whisper $Downloads
Expand-ZipEntries -Zip $whisperZip -Destination (Join-Path $tools 'whisper') -StripPrefix 'Release/' -Keep { param($name) $name -in @('whisper-cli.exe', 'whisper.dll') -or $name -like 'ggml*.dll' }
New-Item -ItemType Directory -Force -Path (Join-Path $licenses 'whisper.cpp') | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'notices\whisper.cpp-LICENSE.txt') -Destination (Join-Path $licenses 'whisper.cpp\LICENSE.txt')

$espeakMsi = Get-VerifiedDownload 'espeak-ng' $deps.espeak $Downloads
$espeakFiles = Join-Path $work 'espeak'
Expand-Msi -Msi $espeakMsi -Destination $espeakFiles
$espeakFrom = Join-Path $espeakFiles 'eSpeak NG'
$espeakTo = Join-Path $tools 'espeak-ng'
$espeakEnglish = 'espeak-ng-data\lang\gmw'
New-Item -ItemType Directory -Force -Path (Join-Path $espeakTo $espeakEnglish), (Join-Path $licenses 'espeak-ng') | Out-Null
foreach ($file in @('espeak-ng.exe', 'libespeak-ng.dll')) { Copy-Item -LiteralPath (Join-Path $espeakFrom $file) -Destination $espeakTo }
foreach ($file in @('en_dict', 'intonations', 'phondata', 'phonindex', 'phontab')) {
    Copy-Item -LiteralPath (Join-Path $espeakFrom "espeak-ng-data\$file") -Destination (Join-Path $espeakTo 'espeak-ng-data')
}
Get-ChildItem -LiteralPath (Join-Path $espeakFrom $espeakEnglish) -File | Where-Object { $_.Name -eq 'en' -or $_.Name -like 'en-*' } |
    Copy-Item -Destination (Join-Path $espeakTo $espeakEnglish)
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'notices\espeak-ng-COPYING.txt') -Destination (Join-Path $licenses 'espeak-ng\COPYING.txt')

$comskipZip = Get-VerifiedDownload 'comskip' $deps.comskip $Downloads
Expand-ZipEntries -Zip $comskipZip -Destination $tools -Keep { param($name) $name -eq 'comskip.exe' }
Expand-ZipEntries -Zip $comskipZip -Destination (Join-Path $licenses 'comskip') -Keep { param($name) $name -eq 'readme.txt' }

$postgresZip = Get-VerifiedDownload 'PostgreSQL' $deps.postgresql $Downloads
$leaveOut = @('pgAdmin 4/', 'StackBuilder/', 'doc/', 'symbols/')
Expand-ZipEntries -Zip $postgresZip -Destination $postgres -StripPrefix 'pgsql/' -Keep {
    param($name)
    foreach ($prefix in $leaveOut) { if ($name.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $false } }
    $true
}
New-Item -ItemType Directory -Force -Path (Join-Path $licenses 'postgresql') | Out-Null
foreach ($file in @('server_license.txt', 'commandlinetools_3rd_party_licenses.txt')) {
    Move-Item -LiteralPath (Join-Path $postgres $file) -Destination (Join-Path $licenses 'postgresql') -Force
}
Get-ChildItem -LiteralPath $postgres -File | Remove-Item -Force

$pgvector = Join-Path $work 'pgvector'
& git -c advice.detachedHead=false clone --quiet --depth 1 --branch "v$($deps.pgvector.version)" $deps.pgvector.repository $pgvector
if ($LASTEXITCODE -ne 0) { throw "Cloning pgvector v$($deps.pgvector.version) failed." }
$commit = (& git -C $pgvector rev-parse HEAD).Trim()
if ($commit -ne $deps.pgvector.commit) {
    throw "pgvector v$($deps.pgvector.version) is commit $commit, but dependencies.json says $($deps.pgvector.commit). Nothing was built."
}

$vcvars = Find-VcVars
$env:PGROOT = $postgres
& cmd.exe /d /c "call `"$vcvars`" >nul && cd /d `"$pgvector`" && nmake /nologo /F Makefile.win && nmake /nologo /F Makefile.win install"
if ($LASTEXITCODE -ne 0) { throw "Building pgvector failed (nmake exit $LASTEXITCODE)." }
New-Item -ItemType Directory -Force -Path (Join-Path $licenses 'pgvector') | Out-Null
Copy-Item -LiteralPath (Join-Path $pgvector 'LICENSE') -Destination (Join-Path $licenses 'pgvector')

Remove-Item -LiteralPath (Join-Path $postgres 'include') -Recurse -Force
Get-ChildItem -LiteralPath (Join-Path $postgres 'lib') -File -Include *.lib, *.pdb -Recurse | Remove-Item -Force
Get-ChildItem -LiteralPath (Join-Path $postgres 'bin') -File | Where-Object { $_.Name -like 'wx*.dll' -or $_.Name -eq 'stackbuilder.exe' } | Remove-Item -Force

$vcRedist = Get-VerifiedDownload 'Visual C++ runtime' $deps.vcRedist $Downloads
New-Item -ItemType Directory -Force -Path $redist | Out-Null
Copy-Item -LiteralPath $vcRedist -Destination (Join-Path $redist 'VC_redist.x64.exe')

$components = [ordered] @{}
foreach ($property in $deps.PSObject.Properties) {
    if ($property.Name -eq 'innoSetup') { continue }
    $components[$property.Name] = [ordered] @{
        version = $property.Value.version
        license = $property.Value.license
        source = $property.Value.source
    }
}
[ordered] @{
    dependencies = Get-Sha256 $Dependencies
    components = $components
} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $Output 'bundle.json') -Encoding utf8NoBOM

Remove-Item -LiteralPath $work -Recurse -Force
$size = (Get-ChildItem -LiteralPath $Output -Recurse -File | Measure-Object -Sum Length).Sum
Write-Host ("Bundle ready in {0} ({1:N0} MB)." -f $Output, ($size / 1MB))
