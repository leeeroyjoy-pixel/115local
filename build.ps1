#requires -Version 7.0
$ErrorActionPreference='Stop'
$env:DOTNET_CLI_HOME="$PSScriptRoot\build"
$env:NUGET_PACKAGES="$PSScriptRoot\build\packages"
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_NOLOGO='1'
Set-Location $PSScriptRoot
if(!(Test-Path -LiteralPath '.\src\app.ico')){& .\tools\icon.ps1}
dotnet restore .\src\Local115.csproj -r win-x64 -p:SelfContained=false --source https://api.nuget.org/v3/index.json
if($LASTEXITCODE){throw 'NuGet restore failed'}
dotnet publish .\src\Local115.csproj -c Release -r win-x64 --self-contained false -p:DebugType=None --no-restore -o .\release
if($LASTEXITCODE){throw 'Publish failed'}
if(!(Test-Path -LiteralPath '.\release\libmpv-2.dll')){Write-Warning 'Playback requires Windows x64 libmpv-2.dll next to the executable.'}
"Built $PSScriptRoot\release\115Local.exe"
