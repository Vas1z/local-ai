$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$folder=$PSScriptRoot
$metadata=Get-Content -LiteralPath (Join-Path $folder 'PACKAGE.json') -Raw | ConvertFrom-Json
$stem='LocalAI-Qwen3.5-4B-Windows-x64'
if($metadata.name -ne $stem -or $metadata.parts.Count -ne 2){throw 'Invalid package metadata'}
foreach($part in $metadata.parts){
 if($part.name -notmatch '^LocalAI-Qwen3\.5-4B-Windows-x64\.zip\.00[12]$'){throw 'Invalid part name'}
 $file=Get-Item -LiteralPath (Join-Path $folder $part.name)
 Write-Host "Checking $($part.name)"
 if($file.Length -ne $part.size -or (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $part.sha256){throw "Invalid or incomplete download: $($part.name)"}
}
$zip=Join-Path $folder "$stem.zip"
$destination=Join-Path $folder $stem
if(Test-Path -LiteralPath $destination){throw "Destination already exists: $destination"}
$temp=$zip+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
try{
 if(!(Test-Path -LiteralPath $zip)){
  $output=[IO.File]::Open($temp,'CreateNew','Write','None')
  try{
   foreach($part in $metadata.parts){
    $inputFile=[IO.File]::OpenRead((Join-Path $folder $part.name))
    try{$inputFile.CopyTo($output)}finally{$inputFile.Dispose()}
   }
  }finally{$output.Dispose()}
  if((Get-Item -LiteralPath $temp).Length -ne $metadata.size -or (Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne $metadata.sha256){throw 'ZIP integrity check failed'}
  [IO.File]::Move($temp,$zip)
 }elseif((Get-Item -LiteralPath $zip).Length -ne $metadata.size -or (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $metadata.sha256){throw 'Existing ZIP does not match the package'}
 Write-Host 'Extracting Local AI'
 [IO.Compression.ZipFile]::ExtractToDirectory($zip,$destination)
 foreach($file in $metadata.files){
  if($file.name -notmatch '^LocalAI/' -or $file.name.Contains('..') -or $file.name.Contains(':')){throw 'Invalid entry'}
  $path=Join-Path $destination $file.name
  if((Get-Item -LiteralPath $path).Length -ne $file.size -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $file.sha256){throw "Extracted file mismatch: $($file.name)"}
 }
 Write-Host "Ready: $destination\LocalAI\LocalAI.exe"
}catch{
 Write-Host $_.Exception.Message -ForegroundColor Red
 exit 1
}finally{
 if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp}
}
