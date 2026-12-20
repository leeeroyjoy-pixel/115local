#requires -Version 7.0
param([switch]$Online)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
function Test-Client([string]$flag,[string]$report,[int]$seconds){
 $p=Start-Process -FilePath "$root\release\115Local.exe" -ArgumentList $flag -WorkingDirectory "$root\release" -WindowStyle Hidden -PassThru
 if(!$p.WaitForExit($seconds*1000)){throw "timeout $flag"}
 if($p.ExitCode){throw "exit $($p.ExitCode) $flag"}
 $txt=Get-Content -LiteralPath "$root\data\$report.txt" -Raw -Encoding utf8
 $txt.Trim()
}
$grid=Test-Client '--mosaic-test --relay-grid' 'mosaic-test' 55
if($grid -notmatch 'PASS'){throw $grid}
$grid
$limited=Test-Client '--mosaic-test --small-pool' 'mosaic-small' 45
if($limited -notmatch 'PASS'){throw $limited}
$limited
$tidy=Test-Client '--tidy-test' 'tidy-test' 40
if($tidy -notmatch '^PASS'){throw $tidy}
$tidy
$feed=Test-Client '--offline-feed-test' 'offline-feed' 30
if($feed -notmatch 'PASS'){throw $feed}
$feed
$wiki=Test-Client '--wiki-test' 'wiki-test' 40
if($wiki -notmatch 'PASS'){throw "wiki $wiki"}
$wiki
$cloud=Test-Client '--cloud-test' 'cloud-test' 30
if($cloud -notmatch 'PASS'){throw "cloud plan $cloud"}
$cloud
$base=Test-Client '--test' 'test' 30
if($base -notmatch 'split=1,2'){throw 'expected MIRD-270 CD1/CD2'}
$base
$ui=Test-Client '--ui-test' 'ui-test' 50
$json=$ui|ConvertFrom-Json
if(!$json.reactions -or !$json.mosaic -or !$json.genres.localized -or !$json.tidy -or !$json.login -or !$json.wiki.actorOK -or !$json.wiki.batchOK -or !$json.wiki.draftsOK -or !$json.genres.ok -or !$json.wiki.ok -or !$json.cloud -or $json.error -or $json.files -ne 2 -or !$json.tiles -or $json.overflow -or !$json.cover -or !$json.full){throw "UI $ui"}
$ui
$player=Test-Client '--player-test' 'player-test' 30
if($player -notmatch 'PASS'){throw "Player $player"}
$player
if($Online){
 Test-Client '--cloud-read-test' 'cloud-read' 120
 $probe=Test-Client '--probe' 'test' 160
 if($probe -notmatch 'seek=6[4-9]' -or $probe -notmatch 'complete'){throw "Online $probe"}
 $probe
}
