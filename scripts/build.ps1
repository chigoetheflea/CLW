[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)

$solution = Join-Path (Split-Path -Parent $PSScriptRoot) 'CodexMonitor.slnx'
dotnet build $solution --configuration $Configuration
exit $LASTEXITCODE
