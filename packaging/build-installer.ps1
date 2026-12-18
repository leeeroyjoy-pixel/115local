#requires -Version 7.0
param([string]$ToolCache, [switch]$TestDesktop)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path $PSScriptRoot -Parent
Set-Location -LiteralPath $root
$build = Join-Path $root ('build\installer-' + [Guid]::NewGuid().ToString('N'))
$payload = Join-Path $build 'payload'
if (!$ToolCache) { $ToolCache = Join-Path $build 'compiler' }
New-Item -ItemType Directory -Force -Path $build,$ToolCache | Out-Null
$ToolCache = (Resolve-Path -LiteralPath $ToolCache).Path
function Get-VerifiedTool([string]$Name, [string]$Url, [string]$Sha) {
    $file = Join-Path $ToolCache $Name
    if (!(Test-Path -LiteralPath $file)) {
        Invoke-WebRequest -Uri $Url -OutFile $file -MaximumRetryCount 2 -TimeoutSec 180
    }
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $Sha) {
        throw "Unexpected SHA-256 for $Name"
    }
    return $file
}
function Invoke-Checked([string]$File, [string]$Arguments, [int]$Seconds=90, [int]$Expected=0) {
    $p = Start-Process -FilePath $File -ArgumentList $Arguments -WindowStyle Hidden -PassThru
    if (!$p.WaitForExit($Seconds * 1000)) { throw "Timed out: $File $Arguments" }
    if ($p.ExitCode -ne $Expected) { throw "Exit $($p.ExitCode) for $File $Arguments" }
}

$compiler = Get-VerifiedTool 'inno.exe' 'https://github.com/jrsoftware/issrc/releases/download/is-6_7_3/innosetup-6.7.3.exe' '9c73c3bae7ed48d44112a0f48e66742c00090bdb5bef71d9d3c056c66e97b732'
$null = Get-VerifiedTool 'ChineseSimplified.isl' 'https://raw.githubusercontent.com/jrsoftware/issrc/is-6_7_3/Files/Languages/Unofficial/ChineseSimplified.isl' '7D544B9BB1D142CFA11F2E5D3CC8ABE2E55F8E066C5124E3772675AA236E1278'
Invoke-Checked $compiler "/portable=1 /currentuser /verysilent /suppressmsgboxes /noicons /norestart /dir=""$build\Inno"""

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
if (!$env:NUGET_PACKAGES) { $env:NUGET_PACKAGES = Join-Path $build 'packages' }
dotnet publish .\src\Local115.csproj -c Release -r win-x64 --self-contained true -o $payload -p:Version=1.8.0 -p:DebugType=None -p:DebugSymbols=false --source https://api.nuget.org/v3/index.json
if ($LASTEXITCODE) { throw 'Windows publish failed' }
$files = Get-ChildItem -LiteralPath $payload -Recurse -File
if ($files | Where-Object { $_.Extension -in '.db','.sqlite','.zip','.dpapi','.log','.csv','.pdb' -or $_.Name -match '^(libmpv-2.dll|seed.json|makers.json)$' }) {
    throw 'Unexpected data or binary in clean application payload'
}
foreach ($file in '115Local.exe','WebView2Loader.dll','coreclr.dll','ui\index.html','ui\tidy.js','ui\tag-labels.js') {
    if (!(Test-Path -LiteralPath "$payload\$file")) { throw "Missing file $file" }
}
$notices = New-Item -ItemType Directory -Path "$payload\notices"
$deps = Get-Content "$payload\115Local.deps.json" -Raw | ConvertFrom-Json -AsHashtable
foreach ($package in $deps.libraries.Keys) {
    $path = Join-Path $env:NUGET_PACKAGES ($package.ToLowerInvariant() -replace '^runtimepack\.','')
    if (Test-Path -LiteralPath $path) {
        Get-ChildItem -LiteralPath $path -File | Where-Object { $_.Name -match '^(LICENSE|THIRD-PARTY-NOTICES)(\.txt|\.md)?$' } |
            ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $notices.FullName (($package -replace '/','-') + '-' + $_.Name)) }
    }
}
& "$build\Inno\ISCC.exe" /Q "/DCompilerFiles=$ToolCache" "/DPayload=$payload" "$PSScriptRoot\115Local-1.8.0.iss"
if ($LASTEXITCODE) { throw 'Installer compilation failed' }

$exe = Join-Path $root 'dist\115Local-1.8.0-win-x64-Setup.exe'
$test = Join-Path $build 'test install'
$client = Join-Path $test 'release\115Local.exe'
$flags = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /VERIFYSETUP=1 /NOICONS /DIR=""$test"""
try {
    Invoke-Checked $exe "$flags /TASKS=player /LOG=""$build\setup.log""" 360
} catch {
    Get-Content "$build\setup.log" -Tail 25 -ErrorAction SilentlyContinue
    throw
}
foreach ($file in 'data\library.db','data\wiki14\catalog.db','data\wiki14\wiki.db','release\libmpv-2.dll') {
    if (!(Test-Path -LiteralPath "$test\$file")) { throw "Installation missing $file" }
}
if ((Get-Content "$test\data\seed.json" -Raw).Trim() -ne '[]') { throw 'Library seed must be empty' }
if (Get-ChildItem "$test\data" -Recurse -Filter '*.dpapi') { throw 'Unexpected account data' }
Invoke-Checked $client '--init-empty' 30 2
foreach ($check in 'offline-feed','tidy-test') {
    $flag = if ($check -eq 'offline-feed') { '--offline-feed-test' } else { '--tidy-test' }
    Invoke-Checked $client $flag
    $report = Get-Content "$test\data\$check.txt" -Raw
    if (!$report.StartsWith('PASS')) { throw $report }
    Write-Output $report
}
if ($TestDesktop) {
    Invoke-Checked $client '--ui-test' 55
    $ui = Get-Content "$test\data\ui-test.txt" -Raw | ConvertFrom-Json
    if (!$ui.empty -or !$ui.mosaic -or !$ui.tidy -or $ui.error) { throw "New library UI failed: $($ui | ConvertTo-Json)" }
    Invoke-Checked $client '--player-test' 40
    if ((Get-Content "$test\data\player-test.txt" -Raw) -notmatch 'PASS') { throw 'Playback failed' }
    Invoke-Checked $client '--mosaic-test --render-grid' 65
    if ((Get-Content "$test\data\mosaic-render.txt" -Raw) -notmatch 'PASS') { throw 'Multi-view playback failed' }
    Write-Output 'PASS WebView2 empty library, two-part playback and 4/6/8 streams'
}
$hash = (Get-FileHash "$test\data\library.db").Hash
Invoke-Checked $exe "$flags /MERGETASKS=""!player,!desktopicon"" /LOG=""$build\reinstall.log""" 120
if ($hash -ne (Get-FileHash "$test\data\library.db").Hash -or !(Test-Path "$test\release\libmpv-2.dll")) {
    throw 'Reinstall did not preserve the library or player'
}
$sum = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant()
"$sum  $(Split-Path $exe -Leaf)" | Set-Content -LiteralPath "$exe.sha256" -Encoding ascii
Write-Output "Verified $exe  SHA256=$sum"
