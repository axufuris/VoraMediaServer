#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string[]] $Manifest,
    [string] $KeyVariable = 'WINDOWS_UPDATE_SIGNING_KEY',
    [string] $PublicKeySource = (Join-Path $PSScriptRoot '..\..\src\Vora.Transcoding\Updates\UpdateSignature.cs')
)

$ErrorActionPreference = 'Stop'

function Find-OpenSsl {
    $found = Get-Command openssl -ErrorAction SilentlyContinue
    if ($found) { return $found.Source }
    $git = Join-Path $env:ProgramFiles 'Git\usr\bin\openssl.exe'
    if (Test-Path -LiteralPath $git) { return $git }
    throw 'openssl was not found.'
}

$pem = [Environment]::GetEnvironmentVariable($KeyVariable)
if ([string]::IsNullOrWhiteSpace($pem)) { throw "$KeyVariable is empty: the signing key is the windows-release environment's secret." }

$source = Get-Content -LiteralPath $PublicKeySource -Raw
$match = [regex]::Match($source, '-----BEGIN PUBLIC KEY-----(?<body>[A-Za-z0-9+/=\s]+?)-----END PUBLIC KEY-----')
if (-not $match.Success) { throw "No public key in $PublicKeySource." }
$publicBody = ($match.Groups['body'].Value -split '\s+' | Where-Object { $_ }) -join "`n"

$openssl = Find-OpenSsl
$work = Join-Path ([System.IO.Path]::GetTempPath()) ("vora-sign-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $keyFile = Join-Path $work 'key.pem'
    $publicFile = Join-Path $work 'public.pem'
    [System.IO.File]::WriteAllText($keyFile, ($pem.Trim() -replace "`r`n", "`n") + "`n")
    [System.IO.File]::WriteAllText($publicFile, "-----BEGIN PUBLIC KEY-----`n$publicBody`n-----END PUBLIC KEY-----`n")

    foreach ($file in $Manifest) {
        $path = (Resolve-Path -LiteralPath $file).Path
        $signature = "$path.sig"
        & $openssl dgst -sha256 -sign $keyFile -out $signature $path
        if ($LASTEXITCODE -ne 0) { throw "Signing $path failed." }
        $verified = (& $openssl dgst -sha256 -verify $publicFile -signature $signature $path) -join ' '
        if ($LASTEXITCODE -ne 0 -or $verified -notmatch 'Verified OK') {
            Remove-Item -LiteralPath $signature -Force
            throw "The signature of $path does not verify with the public key in $PublicKeySource. $KeyVariable holds a different key."
        }
        Write-Host "Signed $path"
    }
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force
}
