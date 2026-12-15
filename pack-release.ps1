param([string]$ArchiveName='LocalAI-Qwen3-1.7B-Windows-x64.zip')
$ErrorActionPreference='Stop'
$base=$PSScriptRoot
Set-Location $base
$app=Join-Path $base 'LocalAI'
if($ArchiveName -notmatch '^LocalAI-[a-zA-Z0-9._-]+\.zip$'){throw 'Неверное имя ZIP'}
$out=Join-Path $base $ArchiveName
if(Test-Path -LiteralPath $out){throw 'Архив с таким именем уже существует'}
New-Item -ItemType Directory -Force "$base/build" | Out-Null
$tmp=Join-Path "$base/build" ("portable-"+[Guid]::NewGuid().ToString('N')+'.zip')
$manifest='models/manifests/registry.ollama.ai/library/qwen3/1.7b'
$model=Get-Content -LiteralPath "$app/$manifest" -Raw | ConvertFrom-Json
if($model.layers[0].digest -ne 'sha256:3d0b790534fe4b79525fc3692950408dca41171676ed7e21db57af5c65ef6ab6'){throw 'Неверная модель'}
if((Get-Content src/config.json -Raw | ConvertFrom-Json).default_model -ne 'qwen3:1.7b'){throw 'Неверная конфигурация'}
$names=@('LocalAI.exe','config.json','README.md','D3DCompiler_47_cor3.dll','PenImc_cor3.dll','PresentationNative_cor3.dll','vcruntime140_cor3.dll','wpfgfx_cor3.dll',$manifest)
foreach($layer in ($model.layers+@($model.config))){
 if($layer.digest -notmatch '^sha256:[0-9a-f]{64}$'){throw 'Ошибка формата хеша'}
 $names+='models/blobs/'+$layer.digest.Replace(':','-')
}
foreach($item in Get-ChildItem "$app/ollama","$app/LICENSES" -Recurse -File){
 $rel=[IO.Path]::GetRelativePath($app,$item.FullName).Replace('\','/')
 if($rel -notmatch '^(LICENSES/[^/]+|ollama/ollama.exe|ollama/lib/ollama/[^/]+)$'){throw "Неожиданный файл $rel"}
 $names+=$rel
}
if($names.Count -ne 55){throw "Проверьте состав сборки, файлов $($names.Count)"}
$hashes=@{}
$zip=[IO.Compression.ZipFile]::Open($tmp,'Create')
try{
 foreach($rel in $names){
  $path=if($rel -eq 'config.json'){"$base/src/config.json"}else{"$app/$rel"}
  $item=Get-Item -LiteralPath $path
  if($item.LinkType -or $item.Length -eq 0 -or ($rel.EndsWith('.exe') -and $item.Length -lt 10000)){throw "Проверьте $rel"}
  $key="LocalAI/$rel"
  $hashes[$key]=if($rel.StartsWith('models/blobs/')){$rel.Split('-')[-1]}else{(Get-FileHash -LiteralPath $path).Hash}
  $level=if($item.Length -gt 1GB){'NoCompression'}else{'Fastest'}
  [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$path,$key,[IO.Compression.CompressionLevel]$level)
 }
}finally{$zip.Dispose()}
$zip=[IO.Compression.ZipFile]::OpenRead($tmp)
$total=0L
$weights=0L
try{
 if($zip.Entries.Count -ne $hashes.Count){throw 'Ошибка количества файлов'}
 foreach($entry in $zip.Entries){
  $stream=$entry.Open()
  try{$actual=(Get-FileHash -InputStream $stream -Algorithm SHA256).Hash}finally{$stream.Dispose()}
  if($actual -ne $hashes[$entry.FullName]){throw "Ошибка проверки $($entry.FullName)"}
  $total+=$entry.Length
  if($entry.FullName.StartsWith('LocalAI/models/')){$weights+=$entry.Length}
 }
}finally{$zip.Dispose()}
Move-Item -LiteralPath $tmp -Destination $out
"Verified: $($hashes.Count) files. Total $total, models $weights, app $($total-$weights), zip $((Get-Item $out).Length)"
