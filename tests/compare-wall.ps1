#requires -Version 7.0
param([Parameter(Mandatory)][string]$Lab, [int]$Runs=5)
$ErrorActionPreference='Stop'
$Lab=(Resolve-Path $Lab).Path
if(!(Test-Path "$Lab\comparison.marker")){throw 'Run tests/compare.ps1 first'}
$sample=Get-Content "$PSScriptRoot\wall-test.js" -Raw
foreach($v in 'old','new'){
    $js="$Lab\$v-App\ui\start.js"
    $text=Get-Content $js -Raw
    if(!$text.Contains('if(test)setTimeout(uiTest,400)') -and !$text.Contains('requestAnimationFrame(wallTest)')){throw 'Missing UI test entry point'}
    if($text.Contains('if(test)setTimeout(uiTest,400)')){
        $text.Replace('if(test)setTimeout(uiTest,400)','if(test)requestAnimationFrame(wallTest)')+"`n"+$sample | Set-Content -LiteralPath $js -Encoding utf8
    }
}
$samples=@()
foreach($i in 0..$Runs){
    $pair=if($i%2){'old','new'}else{'new','old'}
    foreach($v in $pair){
        $start=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $p=Start-Process -FilePath "$Lab\$v-App\115Local.exe" -WorkingDirectory $Lab -ArgumentList '--ui-test' -WindowStyle Hidden -PassThru
        if(!$p.WaitForExit(45000) -or $p.ExitCode) {throw 'WebView2 failed'}
        $info=Get-Content "$Lab\data\ui-test.txt" -Raw | ConvertFrom-Json
        if ($info.error -or ($v -eq 'new' -and !$info.delta)) {throw "Delta check failed $($info.error)"}
        $counts=$info.matches -join ','
        if(!$expected){$expected=$counts}
        if($expected -ne $counts){throw 'Search mismatch'}
        if ($i) {
            $sampleTimes=@($info.samples | Sort-Object)
            $samples+=[pscustomobject]@{version=$v; ready=$info.ready-$start; filterMs=($sampleTimes[5]+$sampleTimes[6])/2; firstMs=$info.samples[0]; cards=$info.count; counts=$counts}
        }
    }
}
$samples
