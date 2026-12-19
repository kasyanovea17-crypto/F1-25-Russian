#requires -Version 7.2
# Author-side packager. This is not part of the player payload. No HTTP or private key input.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Draft','Seal','Verify')][string]$Action,
    [Parameter(Mandatory)][string]$Folder,
    [switch]$First, [string]$Previous,
    [string]$Classic, [string]$Modern, [string]$StartupBank, [string]$MainBank,
    [string]$Signature
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if ([bool]$First -eq [bool]$Previous) {throw 'Choose exactly one history: -First or -Previous <signed index>.'}
if (($Action -eq 'Seal') -ne [bool]$Signature) {throw 'Only Seal needs a detached binary signature.'}
if (($Action -eq 'Draft') -ne [bool]($Classic -or $Modern -or $StartupBank -or $MainBank)) {
    throw 'Pass at least one changed resource to Draft, and none to Seal or Verify.'
}
$exe=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..\dist\F1_25_RU_v0.33.2\Launcher.exe')).ProviderPath
$lib=[Reflection.Assembly]::LoadFrom($exe)
$flags=[Reflection.BindingFlags]'Static,NonPublic,Public'
$type=$lib.GetType('PackFeed',$true)
$key=$type.GetField('Modulus',$flags).GetRawConstantValue()
$parse=$type.GetMethod('Parse',$flags)
$font=$lib.GetType('FontChoice',$true)
$voice=$lib.GetType('EngineerBanks',$true).GetField('Shipped',$flags).GetValue($null)
$bank1=$voice.GetType().GetField('Hash',[Reflection.BindingFlags]'Instance,Public,NonPublic').GetValue($voice)
$base=@{
    classic=$font.GetField('Classic',$flags).GetRawConstantValue()
    modern=$font.GetField('Modern',$flags).GetRawConstantValue()
    voice=($bank1 -join ':')
}
$ascii=[Text.Encoding]::ASCII
$lf=[string][char]10
$dir=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Folder)
$signed=Join-Path $dir 'F1RU-components.signed'
$payload=Join-Path $dir 'payload.txt'
function Plain([string]$path) {
    $f=Get-Item -LiteralPath $path -Force
    if ($f.PSIsContainer -or $f.Attributes -band [IO.FileAttributes]::ReparsePoint) {throw "Expected a plain file: $path"}
    return $f
}
function Small([string]$path,[int]$max=49152) {
    $file=Plain $path
    if($file.Length -lt 1 -or $file.Length -gt $max){throw "Unexpected file size: $path"}
    return ,([IO.File]::ReadAllBytes($file.FullName))
}
function Save-New([string]$path,[byte[]]$bytes) {
    $stream=[IO.File]::Open($path,'CreateNew','Write','None')
    try {$stream.Write($bytes,0,$bytes.Length);$stream.Flush($true)}finally{$stream.Dispose()}
}
function Envelope([byte[]]$bytes,[byte[]]$sig) {
    $header='F1RU-PACKS-SIG-1'+$lf+[Convert]::ToBase64String($sig)+$lf
    return ,([byte[]]($ascii.GetBytes($header)+$bytes))
}
function Parse-Signed([byte[]]$bytes,[string]$publicKey) {
    # The public key on the Seal/Verify/Previous paths is always the one in the built client.
    [void]$parse.Invoke($null,[object[]]@($bytes,$publicKey))
    return $ascii.GetString($bytes).Split([char]10,3)[2]
}
function Describe([string]$kind,[string]$path) {
    $f=Plain $path
    $handle=$f.OpenRead()
    try {
        $header=[byte[]]::new(8)
        if ($handle.Read($header,0,8) -ne 8){throw "Missing header: $path"}
        if ($kind -in 'classic','modern') {
            $n=if($kind -eq 'classic'){1297489}else{3848436}
            if($handle.Length -ne $n -or [BitConverter]::ToString($header) -cne '45-52-50-4B-03-00-00-00') {
                throw "Wrong $kind font: ERPK v3, $n bytes expected."
            }
        }else{
            $limit=if($kind -eq 'startup'){96MB}else{160MB}
            if($handle.Length -lt 1MB -or $handle.Length -gt $limit -or $ascii.GetString($header,0,4) -cne 'NeFS'){
                throw "Wrong $kind speech bank."
            }
        }
        $handle.Position=0
        $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($handle)).ToLowerInvariant()
        if(($kind -eq 'startup' -and $hash -ceq $bank1[1]) -or ($kind -eq 'main' -and $hash -ceq $bank1[0])){
            throw 'The original Russian banks are in the wrong order.'
        }
        return "$($handle.Length)|$hash"
    }finally{$handle.Dispose()}
}
$history='F1RU-PACKS-1'+$lf
if($Previous){$history=Parse-Signed (Small $Previous) $key}
$known=@{}
$next=@{modern=2;classic=2;voice=2}
$last=@{}
foreach($row in ($history.TrimEnd([char]10).Split([char]10) | Select-Object -Skip 1)){
    $p=$row.Split('|')
    $last[$p[0]]=$p
    $next[$p[0]]++
    for ($i=3;$i -lt $p.Length;$i+=2){$known[$p[$i]]=$true}
}
$materials=@{}
function Changed([string]$kind,[string]$path) {
    $obj=Describe $kind $path
    $materials[$obj.Split('|')[1]]=(Plain $path).FullName
    return $obj
}
if ($Action -eq 'Draft') {
    if (Test-Path -LiteralPath $dir){throw 'Use a fresh output directory.'}
    $body=$history
    foreach ($kind in 'classic','modern'){
        $file=if($kind -eq 'classic'){$Classic}else{$Modern}
        if(!$file){continue}
        $obj=Changed $kind $file
        $hash=$obj.Split('|')[1]
        if($hash -ceq $base[$kind] -or $known.ContainsKey($hash)){throw "Unchanged or previously released $kind."}
        $body+="$kind|$($next[$kind])|$obj"+$lf
    }
    if($StartupBank -or $MainBank){
        if(!$last.ContainsKey('voice') -and (!$StartupBank -or !$MainBank)){throw 'The initial voice index needs both banks.'}
        $a=if($StartupBank){Changed 'startup' $StartupBank}else{$last.voice[2..3] -join '|'}
        $b=if($MainBank){Changed 'main' $MainBank}else{$last.voice[4..5] -join '|'}
        if($a.Split('|')[1]+':'+$b.Split('|')[1] -ceq $base.voice){throw 'Both banks already shipped in r1.'}
        $body+="voice|$($next.voice)|$a|$b"+$lf
    }
    $raw=$ascii.GetBytes($body)
    # Syntax validation only. No test key, signature or signed index is written.
    $temp=[Security.Cryptography.RSA]::Create(2048)
    try{
        $randomPublic=[Convert]::ToBase64String($temp.ExportParameters($false).Modulus)
        $proof=$temp.SignData($raw,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $validated=Parse-Signed (Envelope $raw $proof) $randomPublic
        if($validated -cne $body){throw 'Payload verification failed.'}
    }finally{$temp.Dispose()}
    [void](New-Item -ItemType Directory -Path $dir -ErrorAction Stop)
}else{
    if((Get-Item -LiteralPath $dir).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected output link.'}
    $raw=Small $payload
    if($Action -eq 'Seal'){
        $n=[Convert]::FromBase64String($key).Length
        $sig=Small $Signature $n
        if($sig.Length -ne $n){throw "Expected $n signature bytes."}
        $bytes=Envelope $raw $sig
    }else{$bytes=Small $signed}
    $body=Parse-Signed $bytes $key
    if([Convert]::ToHexString($raw) -cne [Convert]::ToHexString($ascii.GetBytes($body))){throw 'The detached payload has changed.'}
}
if(!$body.StartsWith($history,[StringComparison]::Ordinal) -or $body.Length -le $history.Length){throw 'Not an extension of the signed history.'}
$delta=$body.Substring($history.Length).TrimEnd([char]10).Split([char]10)
$total=0L;$objects=0
foreach($row in $delta){
    $p=$row.Split('|')
    for($i=3;$i -lt $p.Length;$i+=2){
        $hash=$p[$i]
        if($known.ContainsKey($hash)){continue}
        $file=Join-Path $dir ($hash+'.f1ru')
        if($Action -eq 'Draft'){[IO.File]::Copy($materials[$hash],$file,$false)}
        $kind=if($p[0] -ne 'voice'){$p[0]}elseif($i -eq 3){'startup'}else{'main'}
        if ((Describe $kind $file) -cne ($p[$i-1]+'|'+$hash)){throw "Object changed: $file"}
        $known[$hash]=$true;$total+=[long]$p[$i-1];$objects++
    }
}
$unexpected=@(Get-ChildItem -LiteralPath $dir -Filter '*.f1ru' -File -Force)
if ($unexpected.Count -ne $objects){throw 'Unexpected objects in the distribution folder.'}
if($Action -eq 'Draft'){Save-New $payload $raw}
if($Action -eq 'Seal'){
    Save-New $signed $bytes
    if((Parse-Signed (Small $signed) $key) -cne $body){throw 'Readback failed.'}
}
"$($Action.ToUpperInvariant())_PASS records=$($delta.Length) objects=$objects bytes=$total published=0"
