$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$env:DOTNET_ROOT="$PSScriptRoot\build\sdk"
$env:DOTNET_CLI_HOME="$PSScriptRoot\build\home"
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_NOLOGO='1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='true'
$env:NUGET_PACKAGES="$PSScriptRoot\build\packages"
$env:TEMP=$env:TMP="$PSScriptRoot\build\tmp"
New-Item -ItemType Directory -Force $env:TEMP | Out-Null
$dotnet="$env:DOTNET_ROOT\dotnet.exe"
