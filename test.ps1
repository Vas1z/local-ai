. "$PSScriptRoot/env.ps1"
$base=Join-Path $PWD ("build/guards-"+[Guid]::NewGuid().ToString("N"))
$box=New-Item -ItemType Directory -Path "$base/box"
[IO.File]::WriteAllText("$base/outside.txt","outside")
New-Item -ItemType Junction -Path "$box/junction" -Target $base | Out-Null
New-Item -ItemType HardLink -Path "$box/hardlink.txt" -Target "$base/outside.txt" | Out-Null
try{
 & $dotnet run --project tests --no-restore -- $box.FullName
 if($LASTEXITCODE){throw 'Ошибка теста'}
}finally{
 if((Get-Item -LiteralPath "$box/junction").LinkType -eq 'Junction'){[IO.Directory]::Delete("$box/junction")}
}
