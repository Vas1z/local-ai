param([ValidateSet("model","ollama","sdk")]$Part, [string]$ModelRoot="LocalAI")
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
 Get-Component "$api/manifests/1.7b" "build/model-1.7b.json"
 $m=Get-Content build/model-1.7b.json -Raw | ConvertFrom-Json
 if($m.layers[0].digest -ne 'sha256:3d0b790534fe4b79525fc3692950408dca41171676ed7e21db57af5c65ef6ab6'){throw 'Манифест 1.7B изменился. Проверьте версию модели.'}
 $dest="$ModelRoot/models/manifests/registry.ollama.ai/library/qwen3"
 New-Item -ItemType Directory -Force $dest,"$ModelRoot/models/blobs","$ModelRoot/LICENSES" | Out-Null
 foreach($blob in ($m.layers+@($m.config))){
  if($blob.digest -notmatch '^sha256:[0-9a-f]{64}$'){throw 'Неверный формат хеша'}
  $path="$ModelRoot/models/blobs/"+$blob.digest.Replace(':','-')
  Get-Component "$api/blobs/$($blob.digest)" $path $blob.digest.Substring(7)
  if((Get-Item $path).Length -ne $blob.size){throw 'Неверный размер слоя'}
  if($blob.mediaType -like '*.license'){Copy-Item $path "$ModelRoot/LICENSES/Qwen3.txt"}
 }
 Copy-Item build/model-1.7b.json "$dest/1.7b"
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

