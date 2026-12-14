param([string]$ModelRoot='LocalAI',[string]$OutputPath='model-parts')
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$hash='3d0b790534fe4b79525fc3692950408dca41171676ed7e21db57af5c65ef6ab6'
$file=Get-Item -LiteralPath "$ModelRoot/models/blobs/sha256-$hash"
if($file.Length -ne 1359279776 -or (Get-FileHash -LiteralPath $file.FullName).Hash -ne $hash){throw 'Неверная контрольная сумма Qwen3 1.7B'}
$dir=New-Item -ItemType Directory -Force $OutputPath
$buf=[byte[]]::new(4MB)
$source=$file.OpenRead()
try{
    for($i=1;$source.Position -lt $source.Length;$i++){
        $path=Join-Path $dir.FullName ('qwen3-1.7b.gguf.{0:D3}' -f $i)
        $output=[IO.File]::Open("$path.tmp",'CreateNew','Write','None')
        try{
            while($output.Length -lt 48MB){
                $n=$source.Read($buf,0,[int][Math]::Min([long]$buf.Length,48MB-$output.Length))
                if(!$n){break}
                $output.Write($buf,0,$n)
            }
        }finally{$output.Dispose()}
        Move-Item -LiteralPath "$path.tmp" -Destination $path -Force
    }
}finally{$source.Dispose()}
