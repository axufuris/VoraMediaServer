#Requires -Version 7.2
[CmdletBinding()]
param(
    [string] $Bundle = (Join-Path $PSScriptRoot 'out\bundle'),
    [string] $Configuration = 'Debug',
    [int] $Port = 54330
)

$ErrorActionPreference = 'Stop'

$repo = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$data = Join-Path ([System.IO.Path]::GetTempPath()) ("vora-test-pg-{0}" -f [Guid]::NewGuid().ToString('N'))
$password = [Guid]::NewGuid().ToString('N')
$connection = & (Join-Path $PSScriptRoot 'start-postgres.ps1') -Bundle $Bundle -Data $data -Port $Port -Password $password | Select-Object -Last 1

$savedPath = $env:PATH
try {
    $env:VORA_TEST_POSTGRES = $connection
    $env:PATH = "$(Join-Path $Bundle 'tools');$savedPath"
    & dotnet build (Join-Path $repo 'Vora.slnx') --configuration $Configuration
    if ($LASTEXITCODE -ne 0) { throw "The build failed (exit $LASTEXITCODE)." }
    # One project at a time: beside the Infrastructure tests' ffmpeg runs, the
    # API tests' in-process worker (which tests a real GPU when there is one)
    # missed its 15 s to register on Windows.
    $failed = [System.Collections.Generic.List[string]]::new()
    foreach ($project in Get-ChildItem -LiteralPath (Join-Path $repo 'tests') -Filter '*.Tests.csproj' -Recurse | Sort-Object Name) {
        Write-Host "::group::$($project.BaseName)"
        & dotnet test $project.FullName --no-build --configuration $Configuration --verbosity minimal
        if ($LASTEXITCODE -ne 0) { $failed.Add($project.BaseName) }
        Write-Host '::endgroup::'
    }
    if ($failed.Count -gt 0) { throw "Tests failed in $($failed -join ', ')." }
}
finally {
    $env:PATH = $savedPath
    Remove-Item Env:\VORA_TEST_POSTGRES -ErrorAction SilentlyContinue
    & (Join-Path $Bundle 'postgres\bin\pg_ctl.exe') stop --wait --mode=fast --pgdata=$data | Out-Null
    Remove-Item -LiteralPath $data -Recurse -Force -ErrorAction SilentlyContinue
}
