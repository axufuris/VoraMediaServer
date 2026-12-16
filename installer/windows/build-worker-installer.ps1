#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Version,
    [string] $Bundle = (Join-Path $PSScriptRoot 'out\bundle'),
    [string] $Output = (Join-Path $PSScriptRoot 'out\installers'),
    [string] $Dependencies = (Join-Path $PSScriptRoot 'dependencies.json'),
    [string] $Downloads = (Join-Path $PSScriptRoot 'out\downloads'),
    [string] $Repository = 'axufuris/VoraMediaServer',
    [string] $Commit = ''
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Import-Module (Join-Path $PSScriptRoot 'Bundle.psm1') -Force

if ($Version -notmatch '^\d{1,9}\.\d{1,9}\.\d{1,9}$') { throw "Version must be X.Y.Z, not '$Version'." }
foreach ($tool in @('ffmpeg.exe', 'ffprobe.exe')) {
    if (-not (Test-Path -LiteralPath (Join-Path $Bundle "tools\$tool"))) { throw "$Bundle has no tools\$tool; run build-bundle.ps1 first." }
}

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$deps = Read-Dependencies $Dependencies
$stage = Join-Path ([System.IO.Path]::GetDirectoryName($Output)) 'worker-stage'
foreach ($folder in @($stage, $Output)) {
    if (Test-Path -LiteralPath $folder) { Remove-Item -LiteralPath $folder -Recurse -Force }
    New-Item -ItemType Directory -Path $folder | Out-Null
}

$inno = Join-Path ([System.IO.Path]::GetDirectoryName($Output)) "tools\inno-$($deps.innoSetup.version)"
$iscc = Join-Path $inno 'ISCC.exe'
if (-not (Test-Path -LiteralPath $iscc)) {
    $setup = Get-VerifiedDownload 'Inno Setup' $deps.innoSetup $Downloads
    Write-Host "Installing Inno Setup $($deps.innoSetup.version) for this user into $inno"
    $installed = Invoke-Tool $setup @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', '/CURRENTUSER', '/NOICONS', "/DIR=$inno") -TimeoutSeconds 300
    if ($installed.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $iscc)) { throw "Installing Inno Setup failed ($($installed.ExitCode)): $($installed.Output)" }
}

$publish = @('-c', 'Release', '-r', 'win-x64', '--self-contained', '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:DebugType=none', "-p:Version=$Version", '--nologo', '-v', 'q')
if ($Commit) { $publish += "-p:SourceRevisionId=$Commit" }
$app = Join-Path $stage 'app'
$updater = Join-Path $stage 'updater'
& dotnet publish (Join-Path $repo 'src\Vora.Worker\Vora.Worker.csproj') @publish -o $app
if ($LASTEXITCODE -ne 0) { throw 'Publishing the worker failed.' }
& dotnet publish (Join-Path $repo 'src\Vora.Updater\Vora.Updater.csproj') @publish -o $updater
if ($LASTEXITCODE -ne 0) { throw 'Publishing the updater failed.' }

$versionLine = (& (Join-Path $app 'Vora.Worker.exe') --version) -join ' '
if ($versionLine -notmatch [regex]::Escape($Version)) { throw "The published worker reports '$versionLine', not $Version." }

$licenses = Join-Path $stage 'licenses'
New-Item -ItemType Directory -Path $licenses | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination (Join-Path $licenses 'Vora-LICENSE.txt')
@(
    "Vora Transcode Worker $Version is free software under the GNU Affero General Public License v3 (Vora-LICENSE.txt).",
    "Source: https://github.com/$Repository/tree/v$Version",
    '',
    'It includes:',
    "- jellyfin-ffmpeg $($deps.ffmpeg.version) (ffmpeg.exe, ffprobe.exe), $($deps.ffmpeg.license). Source: $($deps.ffmpeg.source)",
    '- The .NET runtime, MIT. Source: https://github.com/dotnet/runtime'
) | Set-Content -LiteralPath (Join-Path $licenses 'THIRD-PARTY-NOTICES.txt') -Encoding utf8

$script = Join-Path $PSScriptRoot 'worker\VoraWorker.iss'
$compiled = Invoke-Tool $iscc @(
    '/Qp',
    "/DAppVersion=$Version",
    "/DAppDir=$app",
    "/DUpdaterDir=$updater",
    "/DToolsDir=$(Join-Path $Bundle 'tools')",
    "/DLicensesDir=$licenses",
    "/O$Output",
    $script) -TimeoutSeconds 900
if ($compiled.ExitCode -ne 0) { throw "Compiling the worker installer failed ($($compiled.ExitCode)):`n$($compiled.Output)" }

$installer = Join-Path $Output "Vora-Worker-Setup-$Version.exe"
if (-not (Test-Path -LiteralPath $installer)) { throw "ISCC finished but $installer is missing:`n$($compiled.Output)" }

$manifest = [ordered] @{
    product = 'worker'
    version = $Version
    file    = [System.IO.Path]::GetFileName($installer)
    size    = (Get-Item -LiteralPath $installer).Length
    sha256  = (Get-Sha256 $installer).ToLowerInvariant()
    notes   = "https://github.com/$Repository/releases/tag/v$Version"
    minFrom = $null
}
$manifestPath = Join-Path $Output 'update-manifest-worker.json'
[System.IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Compress), [System.Text.UTF8Encoding]::new($false))

Write-Host "Built $installer ($([math]::Round($manifest.size / 1MB)) MB) and $manifestPath."
