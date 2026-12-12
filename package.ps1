. "$PSScriptRoot/env.ps1"
$zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path build/ollama.zip))
try{
 New-Item -ItemType Directory -Force LocalAI/ollama/lib/ollama,LocalAI/LICENSES,LocalAI/data/settings,LocalAI/data/chats,LocalAI/logs | Out-Null
 foreach($entry in $zip.Entries){
  if($entry.FullName -match '^(ollama.exe|lib/ollama/[^/]+)$' -and $entry.Name -notlike '*quantize*'){
    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,"$PSScriptRoot/LocalAI/ollama/"+$entry.FullName,$true)
  }
 }
}finally{$zip.Dispose()}
Copy-Item LocalAI/ollama/lib/ollama/*LICENSE LocalAI/LICENSES
Copy-Item build/packages/microsoft.netcore.app.runtime.win-x64/*/LICENSE.TXT LocalAI/LICENSES/DotNet.txt
Copy-Item build/packages/microsoft.netcore.app.runtime.win-x64/*/THIRD-PARTY-NOTICES.TXT LocalAI/LICENSES/
Copy-Item build/packages/microsoft.windowsdesktop.app.runtime.win-x64/*/LICENSE LocalAI/LICENSES/WindowsDesktop.txt
if(!(Test-Path LocalAI/config.json)){ Copy-Item src/config.json LocalAI/ }
