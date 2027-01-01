#Requires -Version 7.2
[CmdletBinding()]
param(
    [string] $Bundle = (Join-Path $PSScriptRoot 'out\bundle'),
    [string] $Dependencies = (Join-Path $PSScriptRoot 'dependencies.json')
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'Bundle.psm1') -Force

$deps = Read-Dependencies $Dependencies
$tools = Join-Path $Bundle 'tools'
$failures = [System.Collections.Generic.List[string]]::new()

function Assert-Contains {
    param([string] $What, [string] $Text, [string[]] $Expected)
    $names = foreach ($line in $Text -split "\r?\n") {
        $tokens = $line.Trim() -split '\s+'
        if ($tokens.Count -eq 1) { $tokens[0] } elseif ($tokens.Count -gt 1) { $tokens[1] }
    }
    foreach ($item in $Expected) {
        if ($names -cnotcontains $item) { $failures.Add("$What does not list $item.") }
    }
}

$recorded = Get-Content -Raw -LiteralPath (Join-Path $Bundle 'bundle.json') | ConvertFrom-Json
if ($recorded.dependencies -ne (Get-Sha256 $Dependencies)) {
    $failures.Add('The bundle was built from a different dependencies.json; build it again.')
}

foreach ($exe in @('ffmpeg.exe', 'ffprobe.exe', 'fpcalc.exe', 'comskip.exe', 'dovi_tool.exe', 'whisper\whisper-cli.exe', 'espeak-ng\espeak-ng.exe')) {
    $path = Join-Path $tools $exe
    if (-not (Test-Path -LiteralPath $path)) { $failures.Add("tools\$exe is missing."); continue }
    if ((Get-PeMachine $path) -ne 0x8664) { $failures.Add("tools\$exe is not an x64 program.") }
}

$ffmpeg = Join-Path $tools 'ffmpeg.exe'
$ffmpegVersion = (Invoke-Tool $ffmpeg @('-hide_banner', '-version')).Output
$wantedFfmpeg = ($deps.ffmpeg.version -split '-')[0]
if ($ffmpegVersion -notmatch "ffmpeg version $([regex]::Escape($wantedFfmpeg))-Jellyfin") {
    $failures.Add("ffmpeg says '$(($ffmpegVersion -split "`n")[0].Trim())'; Vora needs jellyfin-ffmpeg $wantedFfmpeg to find it as jellyfin-ffmpeg.")
}
Assert-Contains 'ffmpeg -hwaccels' (Invoke-Tool $ffmpeg @('-hide_banner', '-hwaccels')).Output @('cuda', 'd3d11va', 'qsv')
Assert-Contains 'ffmpeg -encoders' (Invoke-Tool $ffmpeg @('-hide_banner', '-encoders')).Output @('h264_nvenc', 'hevc_nvenc', 'h264_qsv', 'hevc_qsv', 'h264_amf', 'hevc_amf', 'libx264', 'libx265')
Assert-Contains 'ffmpeg -filters' (Invoke-Tool $ffmpeg @('-hide_banner', '-filters')).Output @('scale_cuda', 'tonemap_cuda', 'tonemap_opencl', 'zscale', 'hwupload', 'overlay')

$ffprobeVersion = (Invoke-Tool (Join-Path $tools 'ffprobe.exe') @('-hide_banner', '-version')).Output
if ($ffprobeVersion -notmatch "ffprobe version $([regex]::Escape($wantedFfmpeg))-Jellyfin") { $failures.Add('ffprobe is not the jellyfin-ffmpeg build.') }

$fpcalc = (Invoke-Tool (Join-Path $tools 'fpcalc.exe') @('-version')).Output
if ($fpcalc -notmatch "fpcalc version $([regex]::Escape($deps.fpcalc.version))") { $failures.Add("fpcalc says '$($fpcalc.Trim())'.") }

$doviTool = (Invoke-Tool (Join-Path $tools 'dovi_tool.exe') @('--version')).Output
if ($doviTool -notmatch "dovi_tool $([regex]::Escape($deps.doviTool.version))") { $failures.Add("dovi_tool says '$($doviTool.Trim())'.") }

$whisper = Invoke-Tool (Join-Path $tools 'whisper\whisper-cli.exe') @('--version')
if ($whisper.ExitCode -ne 0 -or $whisper.Output -notmatch 'whisper') { $failures.Add("whisper-cli did not start: '$($whisper.Output.Trim())'.") }

$espeak = Join-Path $tools 'espeak-ng\espeak-ng.exe'
foreach ($language in @('en-us', 'en-gb')) {
    $said = Invoke-Tool $espeak @("--path=$(Split-Path $espeak)", '-q', '--ipa', '-v', $language, 'Zorblax')
    if ($said.ExitCode -ne 0 -or -not $said.Output.Trim()) { $failures.Add("espeak-ng can't sound out a word in $language.") }
}

$postgresBin = Join-Path $Bundle 'postgres\bin'
$wantedPostgres = ($deps.postgresql.version -split '-')[0]
$postgresVersion = (Invoke-Tool (Join-Path $postgresBin 'postgres.exe') @('--version')).Output
if ($postgresVersion -notmatch "PostgreSQL\) $([regex]::Escape($wantedPostgres))\b") { $failures.Add("postgres says '$($postgresVersion.Trim())'.") }

$data = Join-Path ([System.IO.Path]::GetTempPath()) ("vora-bundle-test-{0}" -f [Guid]::NewGuid().ToString('N'))
$password = [Guid]::NewGuid().ToString('N')
$port = 54398
& (Join-Path $PSScriptRoot 'start-postgres.ps1') -Bundle $Bundle -Data $data -Port $port -Password $password | Out-Null
try {
    $env:PGPASSWORD = $password
    $sql = "create extension vector; create extension pg_trgm; select extversion from pg_extension where extname = 'vector'; select round(('[1,2,3]'::vector <=> '[3,2,1]'::vector)::numeric, 4); select similarity('vora', 'vorra') > 0;"
    $result = Invoke-Tool (Join-Path $postgresBin 'psql.exe') @('-h', '127.0.0.1', '-p', "$port", '-U', 'postgres', '-d', 'postgres', '-v', 'ON_ERROR_STOP=1', '-At', '-c', $sql)
    if ($result.ExitCode -ne 0) {
        $failures.Add("The vector and pg_trgm extensions did not load: $($result.Output.Trim())")
    }
    else {
        $lines = @($result.Output.Trim() -split "\r?\n" | Where-Object { $_ -and $_ -notmatch '^CREATE EXTENSION$' })
        if ($lines[0] -ne $deps.pgvector.version) { $failures.Add("pgvector reports $($lines[0]), dependencies.json says $($deps.pgvector.version).") }
        if ($lines[1] -ne '0.2857') { $failures.Add("pgvector's cosine distance came back as $($lines[1]).") }
        if ($lines[2] -ne 't') { $failures.Add('pg_trgm did not work.') }
    }
}
finally {
    Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
    & (Join-Path $postgresBin 'pg_ctl.exe') stop --wait --mode=fast --pgdata=$data | Out-Null
    Remove-Item -LiteralPath $data -Recurse -Force -ErrorAction SilentlyContinue
}

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Host "::error::$_" }
    throw "The bundle failed $($failures.Count) check(s)."
}
Write-Host 'The bundle passed every check.'
