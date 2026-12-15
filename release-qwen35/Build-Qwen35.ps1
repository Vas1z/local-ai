$ErrorActionPreference='Stop'
$root=(Get-Location).Path
$out=Join-Path $env:RUNNER_TEMP 'qwen35-package'
$app=Join-Path $out 'LocalAI'
$assets=Join-Path $out 'assets'
New-Item -ItemType Directory -Force $app,$assets | Out-Null
if((Get-FileHash LocalAI/LocalAI.exe).Hash -ne 'A8525BB7525268DC117C6ED1455B1A7A3E981B901B05154352552DFD98B996B2'){throw 'Unexpected application'}
Copy-Item LocalAI/LocalAI.exe,LocalAI/*.dll -Destination $app
Copy-Item LocalAI/LICENSES,LocalAI/ollama -Recurse -Destination $app
$oldLicense=Join-Path $app 'LICENSES/Qwen3.txt'
if(Test-Path -LiteralPath $oldLicense){Remove-Item -LiteralPath $oldLicense}
Copy-Item release-qwen35/README.md "$app/README.md"
$config=Get-Content src/config.json -Raw | ConvertFrom-Json
$config.default_model='qwen3.5:4b'
$config.think=$false
$config | ConvertTo-Json -Depth 10 | Set-Content "$app/config.json" -Encoding utf8NoBOM
$manifest=Get-Content release-qwen35/manifest.json -Raw | ConvertFrom-Json
if($manifest.layers.Count -ne 5 -or $manifest.layers[1].digest -ne 'sha256:a9d0a3e1d8c91732a3812becd31f8d4a8ff57414903f226306069f0437e2ac50'){throw 'Unexpected manifest'}
New-Item -ItemType Directory -Force "$app/models/blobs","$app/models/manifests/registry.ollama.ai/library/qwen3.5" | Out-Null
foreach($layer in ($manifest.layers+@($manifest.config))){
 if($layer.digest -notmatch '^sha256:[a-f0-9]{64}$'){throw 'Invalid digest'}
 $path=Join-Path "$app/models/blobs" $layer.digest.Replace(':','-')
 curl.exe -fsSL --retry 5 --retry-all-errors --connect-timeout 30 --max-time 1200 "https://registry.ollama.ai/v2/library/qwen3.5/blobs/$($layer.digest)" -o $path
 if($LASTEXITCODE -or (Get-Item $path).Length -ne $layer.size -or (Get-FileHash $path).Hash -ne $layer.digest.Substring(7)){throw "Layer verification failed: $($layer.digest)"}
 "Verified $($layer.mediaType) $($layer.size)"
 if($layer.mediaType -eq 'application/vnd.ollama.image.license'){Copy-Item $path "$app/LICENSES/Qwen3.5.txt"}
}
Copy-Item release-qwen35/manifest.json "$app/models/manifests/registry.ollama.ai/library/qwen3.5/4b"
$files=Get-ChildItem -LiteralPath $app -Recurse -File | Sort-Object FullName
if(@(Get-ChildItem "$app/models/manifests" -Recurse -File).Count -ne 1 -or $files.Count -ne 56){throw 'Unexpected package contents'}
$inventory=foreach($f in $files){
 [ordered]@{name='LocalAI/'+[IO.Path]::GetRelativePath($app,$f.FullName).Replace('\','/');size=$f.Length;sha256=(Get-FileHash $f.FullName).Hash.ToLowerInvariant()}
}
$report=[Collections.Generic.List[string]]::new()
$report.Add("Windows: $([Environment]::OSVersion)")
$report.Add("Ollama: 0.40.22, CPU")
$report.Add("Model: qwen3.5:4b")
$report.Add("Verified payload: $($files.Count) files, $(($files | Measure-Object Length -Sum).Sum) bytes")

$p=$null
try{
 $p=Start-Process -FilePath "$app/LocalAI.exe" -WorkingDirectory $app -WindowStyle Hidden -PassThru
 $address=$null
 for($i=0;$i -lt 60;$i++){
  Start-Sleep -Seconds 2
  if($p.HasExited){throw "Application exited: $($p.ExitCode)"}
  $logPath="$app/logs/ollama.log"
  if(Test-Path $logPath){
   $line=Get-Content $logPath | Select-String 'Listening on 127\.0\.0\.1:(\d+)' | Select-Object -Last 1
   if($line){$address='http://127.0.0.1:'+$line.Matches[0].Groups[1].Value;break}
  }
 }
 if(!$address){throw 'Application did not start Ollama'}
 $tags=Invoke-RestMethod -Uri "$address/api/tags" -NoProxy
 if($tags.models.Count -ne 1 -or $tags.models[0].name -ne 'qwen3.5:4b'){throw 'Wrong active model'}
 $report.Add("Windows application started; only qwen3.5:4b is visible")
 $show=Invoke-RestMethod -Uri "$address/api/show" -Method Post -ContentType 'application/json' -Body '{"model":"qwen3.5:4b"}' -NoProxy
 $report.Add("Model details: $($show.details | ConvertTo-Json -Compress)")
 $request=@{model='qwen3.5:4b';messages=@(@{role='user';content='What is 17 + 25? Reply with only the number.'});think=$false;stream=$false;keep_alive=0;options=@{num_gpu=0;num_ctx=4096;num_predict=32;temperature=0}}|ConvertTo-Json -Depth 6
 $answer=Invoke-RestMethod -Uri "$address/api/chat" -Method Post -ContentType 'application/json' -Body $request -TimeoutSec 600 -NoProxy
 if(!$answer.done -or $answer.message.content -notmatch '\b42\b'){throw "Unexpected answer: $($answer | ConvertTo-Json -Depth 6)"}
 $report.Add("Actual CPU generation: $($answer.message.content.Trim()); $($answer.eval_count) tokens")
 $report.Add("Generation rate on GitHub runner: $([math]::Round($answer.eval_count*1e9/$answer.eval_duration,2)) tokens/s")
}finally{
 if($p -and !$p.HasExited){$p.Kill($true);[void]$p.WaitForExit(20000)}
}
$report
$zipPath=Join-Path $out 'LocalAI-Qwen3.5-4B-Windows-x64.zip'
$archive=[IO.Compression.ZipFile]::Open($zipPath,'Create')
try{
 foreach($f in $files){
  $name='LocalAI/'+[IO.Path]::GetRelativePath($app,$f.FullName).Replace('\','/')
  $level=if($f.Length -gt 100MB){[IO.Compression.CompressionLevel]::NoCompression}else{[IO.Compression.CompressionLevel]::Fastest}
  [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$f.FullName,$name,$level)
 }
}finally{$archive.Dispose()}
$archive=[IO.Compression.ZipFile]::OpenRead($zipPath)
try{
 if($archive.Entries.Count -ne $inventory.Count){throw 'ZIP entry count'}
 foreach($entry in $archive.Entries){
  $expected=$inventory | Where-Object name -eq $entry.FullName
  $stream=$entry.Open()
  try{$actual=(Get-FileHash -InputStream $stream).Hash}finally{$stream.Dispose()}
  if($entry.Length -ne $expected.size -or $actual -ne $expected.sha256){throw "ZIP mismatch: $($entry.FullName)"}
 }
}finally{$archive.Dispose()}
$zip=Get-Item $zipPath
$zipHash=(Get-FileHash $zipPath).Hash.ToLowerInvariant()
$parts=@()
$source=$zip.OpenRead()
try{
 $buffer=[byte[]]::new(4MB)
 $i=1
 while($source.Position -lt $source.Length){
  $name="LocalAI-Qwen3.5-4B-Windows-x64.zip.$('{0:D3}' -f $i)"
  $path=Join-Path $assets $name
  $dest=[IO.File]::Open($path,'CreateNew','Write','None')
  try{
   while($dest.Length -lt 1900MB -and $source.Position -lt $source.Length){
    $read=$source.Read($buffer,0,[int][Math]::Min($buffer.Length,1900MB-$dest.Length))
    if(!$read){throw 'Unexpected end of ZIP'}
    $dest.Write($buffer,0,$read)
   }
  }finally{$dest.Dispose()}
  $part=Get-Item $path
  if($part.Length -ge 2GB){throw 'GitHub asset too large'}
  $parts+=@{name=$name;size=$part.Length;sha256=(Get-FileHash $path).Hash.ToLowerInvariant()}
  $i++
 }
}finally{$source.Dispose()}
if($parts.Count -ne 2){throw 'Expected two archive parts'}
$joined=[Security.Cryptography.IncrementalHash]::CreateHash('SHA256')
try{
 foreach($part in $parts){
  $s=[IO.File]::OpenRead((Join-Path $assets $part.name))
  try{while(($n=$s.Read($buffer,0,$buffer.Length)) -gt 0){$joined.AppendData($buffer,0,$n)}}finally{$s.Dispose()}
 }
 if([Convert]::ToHexString($joined.GetHashAndReset()) -ne $zipHash){throw 'Archive parts did not reconstruct the ZIP'}
}finally{$joined.Dispose()}
@{name='LocalAI-Qwen3.5-4B-Windows-x64';size=$zip.Length;sha256=$zipHash;parts=$parts;files=@($inventory)} | ConvertTo-Json -Depth 7 | Set-Content "$assets/PACKAGE.json" -Encoding utf8NoBOM
Copy-Item release-qwen35/Restore-Qwen35.ps1,release-qwen35/Restore-Qwen35.cmd $assets
$report.Add("All 56 ZIP entries verified, no data, logs, metadata, or other models included")
$report.Add("ZIP bytes: $($zip.Length); SHA256: $zipHash")
$report.Add("Split archive recombination SHA256 verified")
$report | Set-Content "$assets/BUILD_REPORT.txt" -Encoding utf8NoBOM
$report
"ASSET_DIR=$assets" | Out-File $env:GITHUB_ENV -Append -Encoding utf8
Get-ChildItem $assets | Select-Object Name,Length
