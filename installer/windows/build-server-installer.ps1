#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Version,
    [string] $Bundle = (Join-Path $PSScriptRoot 'out\bundle'),
    [string] $Output = (Join-Path $PSScriptRoot 'out\installers'),
    [string] $Dependencies = (Join-Path $PSScriptRoot 'dependencies.json'),
    [string] $Downloads = (Join-Path $PSScriptRoot 'out\downloads'),
    [string] $Repository = 'axufuris/VoraMediaServer',
    [string] $Commit = '',
    [switch] $SkipWebBuild
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Import-Module (Join-Path $PSScriptRoot 'Bundle.psm1') -Force

if ($Version -notmatch '^\d{1,9}\.\d{1,9}\.\d{1,9}$') { throw "Version must be X.Y.Z, not '$Version'." }
foreach ($file in @('tools\ffmpeg.exe', 'tools\ffprobe.exe', 'tools\fpcalc.exe', 'tools\comskip.exe', 'tools\dovi_tool.exe', 'tools\whisper\whisper-cli.exe', 'postgres\bin\initdb.exe', 'postgres\bin\pg_ctl.exe', 'redist\VC_redist.x64.exe')) {
    if (-not (Test-Path -LiteralPath (Join-Path $Bundle $file))) { throw "$Bundle has no $file; run build-bundle.ps1 first." }
}

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$deps = Read-Dependencies $Dependencies
$out = [System.IO.Path]::GetDirectoryName($Output)
$stage = Join-Path $out 'server-stage'
if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
New-Item -ItemType Directory -Path $stage | Out-Null
New-Item -ItemType Directory -Path $Output -Force | Out-Null
Remove-Item -Path (Join-Path $Output 'Vora-Server-Setup-*.exe'), (Join-Path $Output 'update-manifest-server.json') -ErrorAction SilentlyContinue

$iscc = Install-InnoSetup $deps.innoSetup (Join-Path $out 'tools') $Downloads

$web = Join-Path $repo 'src\Vora.Web'
if (-not $SkipWebBuild) {
    Push-Location $web
    try {
        & npm ci --no-audit --no-fund
        if ($LASTEXITCODE -ne 0) { throw 'npm ci failed.' }
        & npm run build
        if ($LASTEXITCODE -ne 0) { throw 'Building the web app failed.' }
    }
    finally {
        Pop-Location
    }
}
if (-not (Test-Path -LiteralPath (Join-Path $web 'dist\index.html'))) { throw "$web\dist has no index.html; build the web app first." }

$common = @('-c', 'Release', '-r', 'win-x64', '--self-contained', '-p:DebugType=none', "-p:Version=$Version", '--nologo', '-v', 'q')
if ($Commit) { $common += "-p:SourceRevisionId=$Commit" }
$app = Join-Path $stage 'app'
$setup = Join-Path $stage 'setup'
& dotnet publish (Join-Path $repo 'src\Vora.Api\Vora.Api.csproj') @common -o $app
if ($LASTEXITCODE -ne 0) { throw 'Publishing the server failed.' }
& dotnet publish (Join-Path $repo 'src\Vora.ServerSetup\Vora.ServerSetup.csproj') @common '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' -o $setup
if ($LASTEXITCODE -ne 0) { throw 'Publishing the setup helper failed.' }
$updater = Join-Path $stage 'updater'
& dotnet publish (Join-Path $repo 'src\Vora.Updater\Vora.Updater.csproj') @common '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' -o $updater
if ($LASTEXITCODE -ne 0) { throw 'Publishing the updater failed.' }

$serverExe = Join-Path $app 'Vora.Api.exe'
$productVersion = (Get-Item -LiteralPath $serverExe).VersionInfo.ProductVersion
if (-not $productVersion -or -not $productVersion.StartsWith($Version)) { throw "The published server is version '$productVersion', not $Version." }

$wwwroot = Join-Path $app 'wwwroot'
New-Item -ItemType Directory -Path $wwwroot -Force | Out-Null
Copy-Item -Path (Join-Path $web 'dist\*') -Destination $wwwroot -Recurse -Force

$licenses = Join-Path $stage 'licenses'
New-Item -ItemType Directory -Path $licenses | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination (Join-Path $licenses 'Vora-LICENSE.txt')
Copy-Item -Path (Join-Path $Bundle 'licenses\*') -Destination $licenses -Recurse
@(
    "Vora Media Server $Version is free software under the GNU Affero General Public License v3 (Vora-LICENSE.txt).",
    "Source: https://github.com/$Repository/tree/v$Version",
    '',
    'It includes:',
    "- PostgreSQL $($deps.postgresql.version), $($deps.postgresql.license) licence. Source: $($deps.postgresql.source)",
    "- pgvector $($deps.pgvector.version), $($deps.pgvector.license) licence. Source: $($deps.pgvector.source)",
    "- jellyfin-ffmpeg $($deps.ffmpeg.version) (ffmpeg.exe, ffprobe.exe), $($deps.ffmpeg.license). Source: $($deps.ffmpeg.source)",
    "- Comskip $($deps.comskip.version), $($deps.comskip.license). Source: $($deps.comskip.source)",
    "- Chromaprint fpcalc $($deps.fpcalc.version), $($deps.fpcalc.license). Source: $($deps.fpcalc.source)",
    "- dovi_tool $($deps.doviTool.version), $($deps.doviTool.license) (dovi_tool\LICENSE.txt). Source: $($deps.doviTool.source)",
    "- whisper.cpp $($deps.whisper.version), $($deps.whisper.license) (whisper.cpp\LICENSE.txt). Source: $($deps.whisper.source)",
    "- $($deps.vcRedist.license) $($deps.vcRedist.version), installed when missing. $($deps.vcRedist.source)",
    '- The .NET runtime and ASP.NET Core, MIT. Source: https://github.com/dotnet/runtime',
    '',
    'For the source of the GPL programs above, use the addresses given, or open an issue at',
    "https://github.com/$Repository/issues and we will send it to you."
) | Set-Content -LiteralPath (Join-Path $licenses 'THIRD-PARTY-NOTICES.txt') -Encoding utf8

$script = Join-Path $PSScriptRoot 'server\VoraServer.iss'
$compiled = Invoke-Tool $iscc @(
    '/Qp',
    "/DAppVersion=$Version",
    "/DAppDir=$app",
    "/DSetupDir=$setup",
    "/DUpdaterDir=$updater",
    "/DToolsDir=$(Join-Path $Bundle 'tools')",
    "/DPostgresDir=$(Join-Path $Bundle 'postgres')",
    "/DRedistFile=$(Join-Path $Bundle 'redist\VC_redist.x64.exe')",
    "/DLicensesDir=$licenses",
    "/O$Output",
    $script) -TimeoutSeconds 1800
if ($compiled.ExitCode -ne 0) { throw "Compiling the server installer failed ($($compiled.ExitCode)):`n$($compiled.Output)" }

$installer = Join-Path $Output "Vora-Server-Setup-$Version.exe"
if (-not (Test-Path -LiteralPath $installer)) { throw "ISCC finished but $installer is missing:`n$($compiled.Output)" }

$manifest = [ordered] @{
    product = 'server'
    version = $Version
    file    = [System.IO.Path]::GetFileName($installer)
    size    = (Get-Item -LiteralPath $installer).Length
    sha256  = (Get-Sha256 $installer).ToLowerInvariant()
    notes   = "https://github.com/$Repository/releases/tag/v$Version"
    minFrom = $null
}
$manifestPath = Join-Path $Output 'update-manifest-server.json'
[System.IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Compress), [System.Text.UTF8Encoding]::new($false))

Write-Host "Built $installer ($([math]::Round($manifest.size / 1MB)) MB) and $manifestPath."
