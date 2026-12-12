@echo off
setlocal
pushd "%~dp0" || exit /b 1
echo Checking Local AI and assembling Qwen3 4B...
powershell.exe -NoProfile -NonInteractive -Command ^
  "$ErrorActionPreference='Stop';" ^
  "$hash='163553aea1b1de62de7c5eb2ef5afb756b4b3133308d9ae7e42e951d8d696ef5';" ^
  "function FileDigest($file) {$s=[IO.File]::OpenRead($file); $h=[Security.Cryptography.SHA256]::Create(); try {[BitConverter]::ToString($h.ComputeHash($s)).Replace('-','')} finally {$s.Dispose(); $h.Dispose()}};" ^
  "$dest='LocalAI\models\blobs\sha256-'+$hash;" ^
  "if ((FileDigest 'LocalAI\LocalAI.exe') -ne '30E403EAF0EEF53CEC031EDA97024E9E9B6EFDEB5847F3E917786A241D146F58') {throw 'LocalAI.exe is missing or changed. Check Git LFS.'};" ^
  "if ([IO.File]::Exists($dest)) {if ((FileDigest $dest) -ne $hash) {throw 'Existing model differs. No changes made.'}; exit 0};" ^
  "$total=0L; $parts=foreach ($i in 1..5) {$item=[IO.FileInfo]::new(('model-parts\qwen3-4b.gguf.{0:D3}' -f $i)); $total+=$item.Length; $item};" ^
  "if ($total -ne 2620774592) {throw 'Incomplete weights. Run git lfs pull.'};" ^
  "$tmp=$dest+'.'+[guid]::NewGuid().ToString('N')+'.tmp';" ^
  "$out=[IO.File]::Open($tmp,'CreateNew','Write','None');" ^
  "try {try {foreach ($p in $parts) {$s=$p.OpenRead(); try {$s.CopyTo($out,4194304)} finally {$s.Dispose()}}} finally {$out.Dispose()};" ^
  "if ((FileDigest $tmp) -ne $hash) {throw 'Invalid model SHA256. Check Git LFS.'}; [IO.File]::Move($tmp,$dest)} finally {if ([IO.File]::Exists($tmp)) {[IO.File]::Delete($tmp)}}"
if errorlevel 1 (
  echo Failed. See README.md. Check Git LFS and free space.
  popd
  if /i not "%~1"=="--quiet" pause
  exit /b 1
)
echo Ready. Open LocalAI\LocalAI.exe.
popd
if /i not "%~1"=="--quiet" pause
exit /b 0
