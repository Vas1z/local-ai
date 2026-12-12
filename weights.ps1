. "$PSScriptRoot/env.ps1"
$hash='163553aea1b1de62de7c5eb2ef5afb756b4b3133308d9ae7e42e951d8d696ef5'
$len=2620774592L
$block=64MB
$url="https://registry.ollama.ai/v2/library/qwen3/blobs/sha256:$hash"
$folder=(New-Item -ItemType Directory -Force build/parts).FullName
$count=[int][Math]::Ceiling($len/$block)
0..($count-1) | ForEach-Object -Parallel {
 $i=$_
 $start=$i*[long]$using:block
 $end=[Math]::Min([long]$using:len,$start+$using:block)-1
 $path="$using:folder/$i.part"
 if(!(Test-Path $path) -or (Get-Item $path).Length -ne $end-$start+1){
  curl.exe -fsSL --retry 5 --retry-all-errors --max-time 300 -r "$start-$end" $using:url -o $path
  if($LASTEXITCODE -or (Get-Item $path).Length -ne $end-$start+1){throw "Ошибка фрагмента $i"}
 }
} -ThrottleLimit 6
$dest="$PSScriptRoot/build/qwen.gguf"
$output=[IO.File]::Create($dest)
try{foreach($i in 0..($count-1)){
 $inputFile=[IO.File]::OpenRead("$folder/$i.part")
 try{$inputFile.CopyTo($output)}finally{$inputFile.Dispose()}
}}finally{$output.Dispose()}
if((Get-FileHash $dest).Hash -ne $hash){throw 'Неверная сумма модели'}
Move-Item -LiteralPath $dest -Destination "LocalAI/models/blobs/sha256-$hash"
./fetch.ps1 model
