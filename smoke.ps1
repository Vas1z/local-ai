. "$PSScriptRoot/env.ps1"
$dest="build/Тест интерфейса"
& $dotnet publish src/LocalAI.csproj -c Release --no-restore -p:Smoke=true -o $dest
if($LASTEXITCODE){throw 'Ошибка сборки'}
Copy-Item -Recurse LocalAI/models,LocalAI/ollama -Destination $dest -Force
Copy-Item src/config.json $dest
