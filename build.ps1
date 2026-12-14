. "$PSScriptRoot/env.ps1"
& $dotnet publish src/LocalAI.csproj -c Release --no-restore -o LocalAI
if($LASTEXITCODE){throw "Не удалось собрать Local AI"}
if(Test-Path Portable.md){Copy-Item Portable.md LocalAI/README.md}
