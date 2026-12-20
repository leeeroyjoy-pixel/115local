#requires -Version 7.0
param(
    [string]$ToolCache, [switch]$TestDesktop, [switch]$Lite, [switch]$Smart,
    [string]$TestPlayer, [string]$TestArchive,
    [string]$PackageSource="https://api.nuget.org/v3/index.json"
)
if ($Lite -and $Smart) { throw 'Choose either Lite or Smart' }
if ($Smart -and ($TestPlayer -or $TestArchive)) { throw 'Smart must verify its embedded player' }
if ($TestPlayer -and $TestArchive) { throw 'Supply just one player fixture' }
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

$hashes = Get-Content -Raw "$root\src\base.json" | ConvertFrom-Json -AsHashtable
# The source tree stores the large catalogue in two parts. Only the verified
# original archive is passed to Setup, so the user never needs a separate file.
$catalogueFile = Join-Path $PSScriptRoot 'base\catalog.pack'
if (!(Test-Path -LiteralPath $catalogueFile) -or (Get-FileHash -LiteralPath $catalogueFile).Hash -ne $hashes['catalog.pack']) {
    $staged = Join-Path $build 'catalog.pack'
    $stream = [IO.File]::Open($staged, 'CreateNew', 'Write')
    try {
        foreach ($part in '001','002') {
            $chunk = [IO.File]::OpenRead("$catalogueFile.$part")
            try { $chunk.CopyTo($stream) } finally { $chunk.Dispose() }
        }
    } finally { $stream.Dispose() }
    if ((Get-FileHash -LiteralPath $staged).Hash -ne $hashes['catalog.pack']) { throw 'Invalid catalogue parts' }
    [IO.File]::Move($staged, $catalogueFile, $true)
}
foreach ($name in 'catalog.pack','wiki.pack') {
    if ((Get-FileHash -LiteralPath "$PSScriptRoot\base\$name").Hash -ne $hashes[$name]) { throw "Invalid bundled data $name" }
}
$compiler = Get-VerifiedTool 'inno.exe' 'https://github.com/jrsoftware/issrc/releases/download/is-6_7_3/innosetup-6.7.3.exe' '9c73c3bae7ed48d44112a0f48e66742c00090bdb5bef71d9d3c056c66e97b732'
$null = Get-VerifiedTool 'ChineseSimplified.isl' 'https://raw.githubusercontent.com/jrsoftware/issrc/is-6_7_3/Files/Languages/Unofficial/ChineseSimplified.isl' '7D544B9BB1D142CFA11F2E5D3CC8ABE2E55F8E066C5124E3772675AA236E1278'
# The Evergreen bootstrapper changes frequently. Verify Microsoft Authenticode on
# the build machine and bind the verified file to this installer by SHA-256.
$web = Join-Path $ToolCache 'MicrosoftEdgeWebview2Setup.exe'
if (!(Test-Path -LiteralPath $web)) {
    Invoke-WebRequest 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $web -MaximumRetryCount 2 -TimeoutSec 120
}
$webHash = (Get-FileHash -LiteralPath $web).Hash
$signature = Get-AuthenticodeSignature -LiteralPath $web
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.GetNameInfo('SimpleName',$false) -ne 'Microsoft Corporation') {
    throw 'WebView2 bootstrapper must be signed by Microsoft Corporation'
}
if ($Smart) {
    $null = Get-VerifiedTool 'mpv.7z' 'https://github.com/shinchiro/mpv-winbuild-cmake/releases/download/20261210/mpv-dev-x86_64-20261210-git-afd386480c.7z' '9f7cb0c52e4e1297aa5ab2e33fe59273b81646a8d93b9361042d8d4c875d3af5'
}
Invoke-Checked $compiler "/portable=1 /currentuser /verysilent /suppressmsgboxes /noicons /norestart /dir=""$build\Inno"""

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
if (!$env:NUGET_PACKAGES) { $env:NUGET_PACKAGES = Join-Path $build 'packages' }
$standalone = if ($Lite -or $Smart) { 'false' } else { 'true' }
dotnet publish .\src\Local115.csproj -c Release -r win-x64 --self-contained $standalone -o $payload -p:Version=1.9.3 -p:DebugType=None -p:DebugSymbols=false --source $PackageSource
if ($LASTEXITCODE) { throw 'Windows publish failed' }
$files = Get-ChildItem -LiteralPath $payload -Recurse -File
if ($files | Where-Object { $_.Extension -in '.db','.sqlite','.zip','.dpapi','.log','.csv','.pdb' -or $_.Name -match '^(libmpv-2.dll|seed.json|makers.json)$' }) {
    throw 'Unexpected data or binary in clean application payload'
}
if ((Test-Path -LiteralPath "$payload\coreclr.dll") -eq ($Lite -or $Smart)) { throw 'Incorrect runtime payload' }
foreach ($file in '115Local.exe','WebView2Loader.dll','ui\index.html','ui\tidy.js','ui\tag-labels.js') {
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
$defines = @("/DWebHash=$webHash")
if ($Smart) { $defines += '/DSmart=1' }
if ($Lite) { $defines += '/DLite=1' }
& "$build\Inno\ISCC.exe" /Q @defines "/DCompilerFiles=$ToolCache" "/DPayload=$payload" "$PSScriptRoot\115Local-1.9.3.iss"
if ($LASTEXITCODE) { throw 'Installer compilation failed' }

$suffix = if ($Smart) { '-Smart' } elseif ($Lite) { '-Lite' } else { '' }
$exe = Join-Path $root "dist\115Local-1.9.3-win-x64$suffix-Setup.exe"
$test = Join-Path $build 'test install'
$client = Join-Path $test 'release\115Local.exe'
$flags = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /VERIFYSETUP=1 /NOICONS /DIR=""$test"""
$runner = $exe
if ($Smart -or $TestPlayer -or $TestArchive) {
    $runner = Join-Path $build 'test-setup.exe'
    Copy-Item -LiteralPath $exe -Destination $runner
    if ($TestArchive) { Copy-Item -LiteralPath $TestArchive -Destination "$build\mpv.7z" }
    elseif ($TestPlayer) { Copy-Item -LiteralPath $TestPlayer -Destination "$build\libmpv-2.dll" }
}
if ($Smart -or $TestPlayer -or $TestArchive) { $flags += ' /OFFLINE=1' }
try {
    Invoke-Checked $runner "$flags /TASKS=player /LOG=""$build\setup.log""" 360
} catch {
    Get-Content "$build\setup.log" -Tail 25 -ErrorAction SilentlyContinue
    throw
}
if ($Smart -and !(Select-String -LiteralPath "$build\setup.log" -SimpleMatch 'Player: embedded archive' -Quiet)) { throw 'Missing player' }
foreach ($file in 'data\library.db','data\wiki14\catalog.db','data\wiki14\wiki.db','release\libmpv-2.dll') {
    if (!(Test-Path -LiteralPath "$test\$file")) { throw "Installation missing $file" }
}
if ((Get-Content "$test\data\seed.json" -Raw).Trim() -ne '[]') { throw 'Library seed must be empty' }
if (Get-ChildItem "$test\data" -Recurse -Filter '*.dpapi') { throw 'Unexpected account data' }
if (!(Select-String -LiteralPath "$test\logs\client.log" -SimpleMatch 'Installed bundled catalogue: 121118' -Quiet)) {
    throw 'Setup did not initialize the bundled catalogue'
}
$catalogue = @("$test\data\wiki14\catalog.db","$test\data\wiki14\wiki.db","$test\data\makers.json")
$before = (Get-FileHash -LiteralPath $catalogue).Hash -join ','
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
    Invoke-Checked $client '--mosaic-test --render-grid --relay-grid' 65
    if ((Get-Content "$test\data\mosaic-render.txt" -Raw) -notmatch 'PASS') { throw 'Multi-view playback failed' }
    Write-Output 'PASS WebView2 empty library, two-part playback and 4/6/8 streams'
}
$hash = (Get-FileHash "$test\data\library.db").Hash
$playerHash = (Get-FileHash "$test\release\libmpv-2.dll").Hash
Invoke-Checked $runner "$flags /TASKS=player /OFFLINE=1 /LOG=""$build\reinstall.log""" 120
if (!(Select-String -LiteralPath "$build\reinstall.log" -Pattern 'Player: reuse verified installation' -Quiet) -or
    $playerHash -ne (Get-FileHash "$test\release\libmpv-2.dll").Hash) { throw 'Player reuse failed' }
if ($hash -ne (Get-FileHash "$test\data\library.db").Hash -or !(Test-Path "$test\release\libmpv-2.dll")) {
    throw 'Reinstall did not preserve the library or player'
}
if ($before -ne ((Get-FileHash -LiteralPath $catalogue).Hash -join ',')) { throw 'Reinstall changed the base catalogue' }
Write-Output 'PASS bundled initialization and unchanged databases after reinstall'
$sum = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant()
"$sum  $(Split-Path $exe -Leaf)" | Set-Content -LiteralPath "$exe.sha256" -Encoding ascii
Write-Output "Verified $exe  SHA256=$sum"
