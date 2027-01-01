#Requires -Version 7.2
[CmdletBinding()]
param(
    [string] $Dependencies = (Join-Path $PSScriptRoot 'dependencies.json'),
    [string] $Downloads = (Join-Path $PSScriptRoot 'out\downloads'),
    [string] $Summary
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Import-Module (Join-Path $PSScriptRoot 'Bundle.psm1') -Force

$deps = Read-Dependencies $Dependencies
$changes = [System.Collections.Generic.List[string]]::new()

function Get-GitHub {
    param([string] $Path)
    $headers = @{ Accept = 'application/vnd.github+json'; 'User-Agent' = 'vora-windows-dependencies' }
    if ($env:GH_TOKEN) { $headers.Authorization = "Bearer $env:GH_TOKEN" }
    $result = Invoke-RestMethod -Uri "https://api.github.com/$Path" -Headers $headers
    $result
}

function Test-Address {
    param([string] $Url)
    $code = & curl.exe --silent --location --head --output NUL --write-out '%{http_code}' $Url
    $code -eq '200'
}

function Get-Text {
    param([string] $Url)
    (& curl.exe --fail --silent --show-error --location $Url) -join "`n"
}

function Set-Dependency {
    param([string] $Name, [string] $Version, [string] $Url, [hashtable] $Extra = @{})
    $current = $deps.$Name
    if ($current.version -eq $Version) { return }

    $candidate = [pscustomobject] @{ version = $Version; url = $Url; sha256 = '' }
    $partial = Join-Path $Downloads ("candidate-{0}" -f [System.IO.Path]::GetFileName(([Uri] $Url).AbsolutePath))
    New-Item -ItemType Directory -Force -Path $Downloads | Out-Null
    & curl.exe --fail --silent --show-error --location --retry 4 --output $partial $Url
    if ($LASTEXITCODE -ne 0) { throw "Downloading $Name $Version failed." }
    $candidate.sha256 = Get-Sha256 $partial
    Move-Item -LiteralPath $partial -Destination (Join-Path $Downloads ("{0}-{1}" -f $candidate.sha256.Substring(0, 12), [System.IO.Path]::GetFileName(([Uri] $Url).AbsolutePath))) -Force

    $changes.Add("$Name $($current.version) -> $Version")
    $current.version = $Version
    $current.url = $Url
    $current.sha256 = $candidate.sha256
    foreach ($key in $Extra.Keys) { $current.$key = $Extra[$key] }
}

function Get-VersionKey {
    param([string] $Text)
    ($Text -split '[.-]' | ForEach-Object { '{0:D6}' -f [int] $_ }) -join '.'
}

$pgParts = [regex]::Match($deps.postgresql.version, '^(\d+)\.(\d+)-(\d+)$')
$pgMajor = [int] $pgParts.Groups[1].Value
$pgMinor = [int] $pgParts.Groups[2].Value
$pgBuild = [int] $pgParts.Groups[3].Value
$edb = 'https://get.enterprisedb.com/postgresql/postgresql-{0}.{1}-{2}-windows-x64-binaries.zip'
while (Test-Address ($edb -f $pgMajor, ($pgMinor + 1), 1)) { $pgMinor++; $pgBuild = 1 }
while (Test-Address ($edb -f $pgMajor, $pgMinor, ($pgBuild + 1))) { $pgBuild++ }
Set-Dependency 'postgresql' "$pgMajor.$pgMinor-$pgBuild" ($edb -f $pgMajor, $pgMinor, $pgBuild) @{ source = "https://www.postgresql.org/ftp/source/v$pgMajor.$pgMinor/" }

$vectorTag = Get-GitHub 'repos/pgvector/pgvector/tags?per_page=100' |
    Where-Object { $_.name -match '^v\d+\.\d+\.\d+$' } |
    Sort-Object { Get-VersionKey $_.name.Substring(1) } -Descending |
    Select-Object -First 1
$vectorVersion = $vectorTag.name.Substring(1)
if ($vectorVersion -ne $deps.pgvector.version) {
    $changes.Add("pgvector $($deps.pgvector.version) -> $vectorVersion")
    $deps.pgvector.version = $vectorVersion
    $deps.pgvector.commit = $vectorTag.commit.sha
    $deps.pgvector.source = "https://github.com/pgvector/pgvector/tree/$($vectorTag.name)"
}

$ffmpegMajor = ($deps.ffmpeg.version -split '\.')[0]
$ffmpegRelease = Get-GitHub 'repos/jellyfin/jellyfin-ffmpeg/releases?per_page=50' |
    Where-Object { -not $_.prerelease -and -not $_.draft -and $_.tag_name -match "^v$ffmpegMajor\.\d+\.\d+-\d+$" } |
    Sort-Object { Get-VersionKey $_.tag_name.Substring(1) } -Descending |
    Select-Object -First 1
$ffmpegAsset = $ffmpegRelease.assets | Where-Object { $_.name -like '*_portable_win64-clang-gpl.zip' } | Select-Object -First 1
if ($ffmpegAsset) {
    $ffmpegVersion = $ffmpegRelease.tag_name.Substring(1)
    Set-Dependency 'ffmpeg' $ffmpegVersion $ffmpegAsset.browser_download_url @{ source = "https://github.com/jellyfin/jellyfin-ffmpeg/tree/$($ffmpegRelease.tag_name)" }
}

$chromaprint = Get-GitHub 'repos/acoustid/chromaprint/releases/latest'
$fpcalcAsset = $chromaprint.assets | Where-Object { $_.name -like '*-windows-x86_64.zip' } | Select-Object -First 1
if ($fpcalcAsset) {
    Set-Dependency 'fpcalc' $chromaprint.tag_name.TrimStart('v') $fpcalcAsset.browser_download_url @{ source = "https://github.com/acoustid/chromaprint/tree/$($chromaprint.tag_name)" }
}

$doviTool = Get-GitHub 'repos/quietvoid/dovi_tool/releases/latest'
$doviToolAsset = $doviTool.assets | Where-Object { $_.name -like 'dovi_tool-*-x86_64-pc-windows-msvc.zip' } | Select-Object -First 1
if ($doviToolAsset) {
    Set-Dependency 'doviTool' $doviTool.tag_name $doviToolAsset.browser_download_url @{ source = "https://github.com/quietvoid/dovi_tool/tree/$($doviTool.tag_name)" }
}

$whisper = Get-GitHub 'repos/ggml-org/whisper.cpp/releases?per_page=20' |
    Where-Object { $_.assets.name -contains 'whisper-bin-x64.zip' } |
    Select-Object -First 1
if ($whisper) {
    $whisperAsset = $whisper.assets | Where-Object { $_.name -eq 'whisper-bin-x64.zip' } | Select-Object -First 1
    Set-Dependency 'whisper' $whisper.tag_name $whisperAsset.browser_download_url @{ source = "https://github.com/ggml-org/whisper.cpp/tree/$($whisper.tag_name)" }
}

$espeak = Get-GitHub 'repos/espeak-ng/espeak-ng/releases/latest'
$espeakAsset = $espeak.assets | Where-Object { $_.name -eq 'espeak-ng.msi' } | Select-Object -First 1
if ($espeakAsset) {
    Set-Dependency 'espeak' $espeak.tag_name $espeakAsset.browser_download_url @{ source = "https://github.com/espeak-ng/espeak-ng/tree/$($espeak.tag_name)" }
}

$comskip = [regex]::Matches((Get-Text 'https://www.kaashoek.com/files/'), 'comskip(\d{2})_(\d{3})\.zip') |
    ForEach-Object { [pscustomobject] @{ Version = "0.$($_.Groups[1].Value).$($_.Groups[2].Value)"; File = $_.Value } } |
    Sort-Object { Get-VersionKey $_.Version } -Descending |
    Select-Object -First 1
if ($comskip) {
    Set-Dependency 'comskip' $comskip.Version "https://www.kaashoek.com/files/$($comskip.File)"
}

$redistUrl = & curl.exe --silent --location --head --output NUL --write-out '%{url_effective}' 'https://aka.ms/vs/17/release/vc_redist.x64.exe'
if ($redistUrl -and $redistUrl -ne $deps.vcRedist.url) {
    $redistFile = Join-Path $Downloads 'candidate-VC_redist.x64.exe'
    New-Item -ItemType Directory -Force -Path $Downloads | Out-Null
    & curl.exe --fail --silent --show-error --location --retry 4 --output $redistFile $redistUrl
    if ($LASTEXITCODE -ne 0) { throw 'Downloading the Visual C++ runtime failed.' }
    $redistVersion = (Get-Item -LiteralPath $redistFile).VersionInfo.ProductVersion
    Remove-Item -LiteralPath $redistFile -Force
    if ($redistVersion -ne $deps.vcRedist.version) {
        Set-Dependency 'vcRedist' $redistVersion $redistUrl
    }
}

$innoMajor = ($deps.innoSetup.version -split '\.')[0]
$inno = [regex]::Matches((Get-Text 'https://jrsoftware.org/isdl.php'), "innosetup-($innoMajor\.\d+\.\d+)\.exe") |
    ForEach-Object { $_.Groups[1].Value } |
    Sort-Object { Get-VersionKey $_ } -Descending -Unique |
    Select-Object -First 1
if ($inno) {
    Set-Dependency 'innoSetup' $inno "https://github.com/jrsoftware/issrc/releases/download/is-$($inno.Replace('.', '_'))/innosetup-$inno.exe"
}

if ($changes.Count -gt 0) {
    $json = ($deps | ConvertTo-Json -Depth 4) -replace "`r`n", "`n"
    [System.IO.File]::WriteAllText($Dependencies, "$json`n")
}

if ($Summary) {
    $lines = if ($changes.Count -gt 0) { $changes | ForEach-Object { "- $_" } } else { @('Everything is current.') }
    [System.IO.File]::WriteAllText($Summary, ($lines -join "`n") + "`n")
}
if ($env:GITHUB_OUTPUT) {
    Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "changed=$($changes.Count -gt 0 ? 'true' : 'false')"
}
$changes | ForEach-Object { Write-Host $_ }
if ($changes.Count -eq 0) { Write-Host 'Every Windows dependency is current.' }
