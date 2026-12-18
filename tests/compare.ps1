#requires -Version 7.0
param([string]$Baseline='771c1bb',[ValidateRange(2,100)][int]$Runs=10,[string]$Source='https://api.nuget.org/v3/index.json')
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
Set-Location -LiteralPath $root
$lab=Join-Path $root ('build\compare-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory "$lab\data\wiki14","$lab\data\covers","$lab\cache","$lab\logs","$lab\new-src" | Out-Null
New-Item -ItemType File "$lab\comparison.marker" | Out-Null
Copy-Item data\seed.json,data\makers.json "$lab\data"
Copy-Item data\wiki14\catalog.db,data\wiki14\wiki.db "$lab\data\wiki14"
git archive --format=zip -o "$lab\old.zip" $Baseline src
if ($LASTEXITCODE) { throw 'Unknown baseline' }
[IO.Compression.ZipFile]::ExtractToDirectory("$lab\old.zip","$lab\old-src")
Get-ChildItem src -Exclude bin,obj | Copy-Item -Destination "$lab\new-src" -Recurse
$timings=@{old=@();new=@()}
foreach($v in 'old','new'){
    $src=if ($v -eq 'old') {"$lab\old-src\src"} else {"$lab\new-src"}
    foreach($entry in 'App','CompareLibrary'){
        if ($entry -eq 'CompareLibrary') { Copy-Item "$PSScriptRoot/CompareLibrary.cs" $src }
        dotnet publish "$src\Local115.csproj" -c Release --source $Source "-p:StartupObject=Local115.$entry" -o "$lab\$v-$entry" -v:q
        if($LASTEXITCODE){throw "Build $v $entry"}
    }
    dotnet "$lab\$v-CompareLibrary\115Local.dll" --test
    if($LASTEXITCODE){throw "Comparison $v"}
    Copy-Item "$lab\data\comparison.json" "$lab\$v.json"
}
$old=Get-Content "$lab\old.json" -Raw | ConvertFrom-Json
$new=Get-Content "$lab\new.json" -Raw | ConvertFrom-Json
foreach($key in 'before','pages','order','manual','imported'){
    if(!$old.$key -or $old.$key -ne $new.$key){throw "Mismatch in $key"}
}
"PASS movie metadata, files, covers, Wiki pages, batch order, manual matching and NFO"
"Single edit (ms) $($old.elapsed) -> $($new.elapsed)"
foreach($i in 0..$Runs){
    $pair=if($i%2){'new','old'}else{'old','new'}
    foreach($v in $pair){
        dotnet "$lab\$v-App\115Local.dll" --test
        if ($LASTEXITCODE) {throw "Load test $v"}
        $line=Get-Content "$lab\data\test.txt" -First 1
        if($line -notmatch 'time (\d+)'){throw $line}
        if($i){$timings[$v]+=[int]$Matches[1]}
    }
}
foreach($v in 'old','new'){
    $t=@($timings[$v] | Sort-Object)
    $median=($t[[math]::Floor(($Runs-1)/2)]+$t[[math]::Floor($Runs/2)])/2
    $p95=$t[[math]::Ceiling($Runs*0.95)-1]
    "$v milliseconds $($timings[$v] -join ', ')  median=$median p95=$p95"
}
"Scratch directory $lab"
