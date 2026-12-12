param([ValidateSet("model","ollama","sdk")]$Part)
$ErrorActionPreference="Stop"
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Force build | Out-Null
function Get-Component($url,$path,$sha){
 if (!(Test-Path $path) -or ($sha -and (Get-FileHash $path).Hash -ne $sha)){
  curl.exe -fLsS --connect-timeout 30 --retry 5 --retry-all-errors -C - $url -o "$path.part"
  if($LASTEXITCODE){throw "Ошибка загрузки $url"}
  if ($sha -and (Get-FileHash "$path.part").Hash -ne $sha){throw "Неверная сумма $path"}
  Move-Item -Force -LiteralPath "$path.part" -Destination $path
 }
}
if ($Part -eq "model"){
 $api="https://registry.ollama.ai/v2/library/qwen3"
 Get-Component "$api/manifests/4b-q4_K_M" "build/model-4b-q4_K_M.json"
 $m=Get-Content build/model-4b-q4_K_M.json -Raw | ConvertFrom-Json
 $dest="LocalAI/models/manifests/registry.ollama.ai/library/qwen3"
 New-Item -ItemType Directory -Force $dest,LocalAI/models/blobs,LocalAI/LICENSES | Out-Null
 foreach($blob in ($m.layers+@($m.config))){
  $path="LocalAI/models/blobs/"+$blob.digest.Replace(':','-')
  Get-Component "$api/blobs/$($blob.digest)" $path $blob.digest.Substring(7)
  if($blob.mediaType -like '*.license'){Copy-Item $path LocalAI/LICENSES/Qwen3.txt}
 }
 Copy-Item build/model-4b-q4_K_M.json "$dest/4b"
}
if ($Part -eq "ollama"){
 $ver='v0.40.22'
 Get-Component "https://github.com/ollama/ollama/releases/download/$ver/ollama-windows-amd64.zip" build/ollama.zip '8c07d3b7cdc20d8d5a5e129b44f2001e1bd55a06623c448ddcfa91673103f0a8'
 New-Item -ItemType Directory -Force LocalAI/LICENSES | Out-Null
 Get-Component "https://raw.githubusercontent.com/ollama/ollama/$ver/LICENSE" LocalAI/LICENSES/Ollama.txt
 Get-Component 'https://raw.githubusercontent.com/xoofx/markdig/7ff8db9016593b71f9ae17d9b2b053fbd54e9cdf/license.txt' LocalAI/LICENSES/Markdig.txt
 Get-Component 'https://raw.githubusercontent.com/UglyToad/PdfPig/baeac0d0c344e543ed8b277eac3edd8f8b9c1ac4/LICENSE' LocalAI/LICENSES/PdfPig.txt
}
if ($Part -eq "sdk"){
 Get-Component 'https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json' build/net.json
 $file=(Get-Content build/net.json -Raw | ConvertFrom-Json).releases[0].sdk.files | Where-Object url -Like '*win-x64.zip'
 $url=$file.url.Replace("builds.dotnet.microsoft.com","dotnetcli.blob.core.windows.net")
 Get-Component $url build/sdk.zip
 if((Get-FileHash build/sdk.zip -Algorithm SHA512).Hash -ne $file.hash){throw 'SDK SHA512'}
 Expand-Archive build/sdk.zip build/sdk -Force
}

