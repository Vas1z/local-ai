param([string]$ModelRoot="LocalAI")
. "$PSScriptRoot/env.ps1"
$hash='3d0b790534fe4b79525fc3692950408dca41171676ed7e21db57af5c65ef6ab6'
$len=1359279776L
$block=64MB
$url="https://registry.ollama.ai/v2/library/qwen3/blobs/sha256:$hash"
$folder=(New-Item -ItemType Directory -Force build/parts-1.7b).FullName
$count=[int][Math]::Ceiling($len/$block)
0..($count-1) | ForEach-Object -Parallel {
 $i=$_
 $start=$i*[long]$using:block
 $end=[Math]::Min([long]$using:len,$start+$using:block)-1
 $path="$using:folder/$i.part"
 $PSNativeCommandUseErrorActionPreference=$false
 for($attempt=1;$attempt -le 10;$attempt++){
  $have=if(Test-Path $path){(Get-Item $path).Length}else{0L}
  $from=$start+$have
  if($from -eq $end+1){break}
  if($from -gt $end){throw "Слишком длинный фрагмент $i"}
  $next="$path.$([Guid]::NewGuid().ToString('N')).tmp"
  curl.exe -fsSL --connect-timeout 30 --speed-limit 2048 --speed-time 90 -r "$from-$end" $using:url -o $next
  if(Test-Path -LiteralPath $next){
   $received=Get-Item -LiteralPath $next
   if($received.Length -gt ($end-$from+1)){throw "Некорректный диапазон $i"}
   if($have -eq 0){Move-Item -LiteralPath $next -Destination $path -Force}
   else{
    $append=[IO.File]::Open($path,'Append','Write','None')
    try{$inputFile=$received.OpenRead();try{$inputFile.CopyTo($append)}finally{$inputFile.Dispose()}}finally{$append.Dispose()}
    Remove-Item -LiteralPath $next
   }
  }
  if((Test-Path $path) -and (Get-Item $path).Length -eq $end-$start+1){break}
  Start-Sleep -Seconds ([math]::Min(15,$attempt*2))
 }
 if(!(Test-Path $path) -or (Get-Item $path).Length -ne $end-$start+1){throw "Ошибка фрагмента $i"}
 "OK $i"
} -ThrottleLimit 10
foreach($i in 0..($count-1)){
 if((Get-Item "$folder/$i.part").Length -ne [Math]::Min([long]$block,$len-$i*[long]$block)){throw "Неполный фрагмент $i"}
}
$dest="$PSScriptRoot/build/qwen-1.7b.gguf"
$output=[IO.File]::Create($dest)
try{foreach($i in 0..($count-1)){
 $inputFile=[IO.File]::OpenRead("$folder/$i.part")
 try{$inputFile.CopyTo($output)}finally{$inputFile.Dispose()}
}}finally{$output.Dispose()}
if((Get-FileHash $dest).Hash -ne $hash){throw 'Неверная сумма модели'}
New-Item -ItemType Directory -Force "$ModelRoot/models/blobs" | Out-Null
Move-Item -LiteralPath $dest -Destination "$ModelRoot/models/blobs/sha256-$hash" -Force
./fetch.ps1 model -ModelRoot $ModelRoot
