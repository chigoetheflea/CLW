[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)

$project = Join-Path (Split-Path -Parent $PSScriptRoot) 'tests/CodexMonitor.Tests/CodexMonitor.Tests.csproj'
dotnet test $project --configuration $Configuration
exit $LASTEXITCODE
