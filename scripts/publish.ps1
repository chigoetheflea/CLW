[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/CodexMonitor.App/CodexMonitor.App.csproj'
$output = Join-Path $root "artifacts/win-x64/$Configuration"

dotnet publish $project --configuration $Configuration --runtime win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=None --output $output
exit $LASTEXITCODE
