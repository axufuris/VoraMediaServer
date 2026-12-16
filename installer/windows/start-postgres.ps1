#Requires -Version 7.2
[CmdletBinding()]
param(
    [string] $Bundle = (Join-Path $PSScriptRoot 'out\bundle'),
    [Parameter(Mandatory)] [string] $Data,
    [int] $Port = 54329,
    [Parameter(Mandatory)] [string] $Password,
    [string] $Locale = 'en-US'
)

$ErrorActionPreference = 'Stop'

$bin = Join-Path $Bundle 'postgres\bin'
if (Test-Path -LiteralPath $Data) { Remove-Item -LiteralPath $Data -Recurse -Force }
New-Item -ItemType Directory -Path $Data | Out-Null

$passwordFile = Join-Path ([System.IO.Path]::GetTempPath()) ("vora-pg-{0}.txt" -f [Guid]::NewGuid().ToString('N'))
try {
    [System.IO.File]::WriteAllText($passwordFile, $Password)
    & (Join-Path $bin 'initdb.exe') --pgdata=$Data --username=postgres --auth=scram-sha-256 "--pwfile=$passwordFile" --encoding=UTF8 "--locale=$Locale" --no-instructions | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "initdb failed (exit $LASTEXITCODE)." }
}
finally {
    Remove-Item -LiteralPath $passwordFile -Force -ErrorAction SilentlyContinue
}

$pgCtlOutput = Join-Path $Data 'pg_ctl.out'
$pgCtl = Start-Process -FilePath (Join-Path $bin 'pg_ctl.exe') -NoNewWindow -PassThru `
    -RedirectStandardOutput $pgCtlOutput -RedirectStandardError "$pgCtlOutput.err" `
    -ArgumentList @('start', '--wait', "--pgdata=`"$Data`"", "--log=`"$(Join-Path $Data 'postgres.log')`"", "--options=`"-p $Port -c listen_addresses=127.0.0.1 -c max_connections=200`"")
$pgCtl.WaitForExit()
if ($pgCtl.ExitCode -ne 0) {
    Get-Content -LiteralPath $pgCtlOutput, "$pgCtlOutput.err", (Join-Path $Data 'postgres.log') -ErrorAction SilentlyContinue | Out-Host
    throw "PostgreSQL did not start (pg_ctl exit $($pgCtl.ExitCode))."
}

"Host=127.0.0.1;Port=$Port;Username=postgres;Password=$Password"
