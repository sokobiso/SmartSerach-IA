$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot '.dotnet-local'
$env:NUGET_PACKAGES = Join-Path $PSScriptRoot '.nuget-local'
