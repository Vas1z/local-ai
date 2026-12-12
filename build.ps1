. "$PSScriptRoot/env.ps1"
& $dotnet publish src/LocalAI.csproj -c Release --no-restore -o LocalAI
if($LASTEXITCODE){throw "Не удалось собрать Local AI"}
if(Test-Path README.md){Copy-Item README.md LocalAI/}
