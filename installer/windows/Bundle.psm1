Set-StrictMode -Version 3.0

Add-Type -AssemblyName System.IO.Compression.FileSystem

function Read-Dependencies {
    param([Parameter(Mandatory)] [string] $Path)
    Get-Content -Raw -LiteralPath $Path | ConvertFrom-Json
}

function Get-Sha256 {
    param([Parameter(Mandatory)] [string] $Path)
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Get-VerifiedDownload {
    param(
        [Parameter(Mandatory)] [string] $Name,
        [Parameter(Mandatory)] $Dependency,
        [Parameter(Mandatory)] [string] $Folder
    )
    New-Item -ItemType Directory -Force -Path $Folder | Out-Null
    $fileName = [System.IO.Path]::GetFileName(([Uri] $Dependency.url).AbsolutePath)
    $target = Join-Path $Folder ("{0}-{1}" -f $Dependency.sha256.Substring(0, 12), $fileName)
    if ((Test-Path -LiteralPath $target) -and (Get-Sha256 $target) -eq $Dependency.sha256) {
        return $target
    }

    $partial = "$target.part"
    Write-Host "Downloading $Name $($Dependency.version) from $($Dependency.url)"
    & curl.exe --fail --silent --show-error --location --retry 4 --retry-delay 5 --output $partial $Dependency.url
    if ($LASTEXITCODE -ne 0) { throw "Downloading $Name failed (curl exit $LASTEXITCODE)." }

    $actual = Get-Sha256 $partial
    if ($actual -ne $Dependency.sha256) {
        Remove-Item -LiteralPath $partial -Force
        throw "The SHA-256 of $Name is $actual, but dependencies.json says $($Dependency.sha256). Nothing was used."
    }
    Move-Item -LiteralPath $partial -Destination $target -Force
    $target
}

function Expand-ZipEntries {
    param(
        [Parameter(Mandatory)] [string] $Zip,
        [Parameter(Mandatory)] [string] $Destination,
        [string] $StripPrefix = '',
        [scriptblock] $Keep = { $true }
    )
    $archive = [System.IO.Compression.ZipFile]::OpenRead($Zip)
    try {
        foreach ($entry in $archive.Entries) {
            $name = $entry.FullName.Replace('\', '/')
            if ($StripPrefix) {
                if (-not $name.StartsWith($StripPrefix, [StringComparison]::OrdinalIgnoreCase)) { continue }
                $name = $name.Substring($StripPrefix.Length)
            }
            if (-not $name -or $name.EndsWith('/')) { continue }
            if ($name.Split('/') -contains '..') { throw "Refusing $($entry.FullName) in $Zip." }
            if (-not (& $Keep $name)) { continue }

            $target = Join-Path $Destination ($name.Replace('/', '\'))
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target, $true)
        }
    }
    finally {
        $archive.Dispose()
    }
}

function Expand-Msi {
    param(
        [Parameter(Mandatory)] [string] $Msi,
        [Parameter(Mandatory)] [string] $Destination
    )
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    $unpack = Start-Process -FilePath 'msiexec.exe' -ArgumentList '/a', "`"$Msi`"", '/qn', "TARGETDIR=`"$Destination`"" -Wait -PassThru
    if ($unpack.ExitCode -ne 0) { throw "Unpacking $Msi failed (msiexec exit $($unpack.ExitCode))." }
}

function Find-VcVars {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path -LiteralPath $vswhere)) { throw 'Visual Studio with the C++ tools is needed to build pgvector; vswhere.exe was not found.' }
    $root = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (-not $root) { throw 'Visual Studio with the C++ x64 tools is needed to build pgvector.' }
    $vcvars = Join-Path $root 'VC\Auxiliary\Build\vcvars64.bat'
    if (-not (Test-Path -LiteralPath $vcvars)) { throw "$vcvars is missing." }
    $vcvars
}

function Get-PeMachine {
    param([Parameter(Mandatory)] [string] $Path)
    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $reader = New-Object System.IO.BinaryReader($stream)
        $stream.Position = 0x3c
        $stream.Position = $reader.ReadInt32() + 4
        $reader.ReadUInt16()
    }
    finally {
        $stream.Dispose()
    }
}

function Invoke-Tool {
    param(
        [Parameter(Mandatory)] [string] $Path,
        [string[]] $Arguments = @(),
        [int] $TimeoutSeconds = 60
    )
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $Path
    foreach ($argument in $Arguments) { $info.ArgumentList.Add($argument) }
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.CreateNoWindow = $true
    $process = [System.Diagnostics.Process]::Start($info)
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
        $process.Kill()
        throw "$Path did not finish within $TimeoutSeconds s."
    }
    [pscustomobject] @{ ExitCode = $process.ExitCode; Output = $stdout.Result + $stderr.Result }
}

function Install-InnoSetup {
    param(
        [Parameter(Mandatory)] $Dependency,
        [Parameter(Mandatory)] [string] $ToolsFolder,
        [Parameter(Mandatory)] [string] $Downloads
    )
    $inno = Join-Path $ToolsFolder "inno-$($Dependency.version)"
    $iscc = Join-Path $inno 'ISCC.exe'
    if (-not (Test-Path -LiteralPath $iscc)) {
        $setup = Get-VerifiedDownload 'Inno Setup' $Dependency $Downloads
        Write-Host "Installing Inno Setup $($Dependency.version) for this user into $inno"
        $installed = Invoke-Tool $setup @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', '/CURRENTUSER', '/NOICONS', "/DIR=$inno") -TimeoutSeconds 300
        if ($installed.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $iscc)) { throw "Installing Inno Setup failed ($($installed.ExitCode)): $($installed.Output)" }
    }
    $iscc
}

Export-ModuleMember -Function Read-Dependencies, Get-Sha256, Get-VerifiedDownload, Expand-ZipEntries, Expand-Msi, Find-VcVars, Get-PeMachine, Invoke-Tool, Install-InnoSetup
