#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Work)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=(Resolve-Path -LiteralPath "$PSScriptRoot\..").ProviderPath
$tool=Join-Path $root 'scripts\components\Components.ps1'
$scratch=(New-Item -ItemType Directory -Path (Join-Path $Work ('producer-'+[guid]::NewGuid().ToString('N')))).FullName
$bankA=Join-Path $scratch 'en_engineer1_startup.nfs'
$bankB=Join-Path $scratch 'en_engineer1.nfs'
$font=Join-Path $scratch 'test.erp'
$folder=Join-Path $scratch 'ready'
$original=Join-Path $scratch 'builtin.erp'
$index=Join-Path $folder 'F1RU-components.signed'
$archive=[IO.Compression.ZipFile]::OpenRead((Join-Path $root 'assets\font-choice.zip'))
try{[IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('classic.erp'),$original)}
finally{$archive.Dispose()}
$bytes=[IO.File]::ReadAllBytes($original)
$bytes[-1]=$bytes[-1] -bxor 1
[IO.File]::WriteAllBytes($font,$bytes)
$bytes=[byte[]]::new(1080000)
[Text.Encoding]::ASCII.GetBytes('NeFS').CopyTo($bytes,0)
[IO.File]::WriteAllBytes($bankA,$bytes)
$bytes[9]=1
[IO.File]::WriteAllBytes($bankB,$bytes)
function Rejected([string]$name,[string]$why,[scriptblock]$run){
    try{& $run}catch{
        if($_.Exception.GetBaseException().Message -notmatch $why){throw}
        "REJECT $name"
        return
    }
    throw "Unexpected acceptance: $name"
}
Rejected 'need-history' 'exactly one history' {& $tool -Action Draft -Folder $folder -Classic $font}
Rejected 'r1-identical' 'previously released' {& $tool -Action Draft -First -Folder $folder -Classic $original}
Rejected 'missing-first-bank' 'both banks' {& $tool -Action Draft -First -Folder $folder -MainBank $bankB}
Rejected 'wrong-magic' 'Wrong classic font' {& $tool -Action Draft -First -Folder $folder -Classic $bankA}
Rejected 'same-bank' 'банки не могут совпадать' {& $tool -Action Draft -First -Folder $folder -MainBank $bankB -StartupBank $bankB}
$out=& $tool -Action Draft -First -Folder $folder -MainBank $bankB -StartupBank $bankA -Classic $font
if ($out -cne 'DRAFT_PASS records=2 objects=3 bytes=3457489 published=0'){throw "$out"}
$out
Rejected 'overwrite' 'fresh output directory' {& $tool -Action Draft -First -Folder $folder -Classic $font}
$raw=[IO.File]::ReadAllBytes((Join-Path $folder 'payload.txt'))
$lf=[string][char]10
$expected='F1RU-PACKS-1'+$lf+'classic|2|1297489|'+(Get-FileHash $font).Hash.ToLowerInvariant()+$lf+
          'voice|2|1080000|'+(Get-FileHash $bankA).Hash.ToLowerInvariant()+'|1080000|'+(Get-FileHash $bankB).Hash.ToLowerInvariant()+$lf
if ([Text.Encoding]::ASCII.GetString($raw) -cne $expected){throw 'Unexpected order or payload encoding.'}
foreach($file in (Get-ChildItem -LiteralPath $folder -Filter '*.f1ru')){
    if ($file.BaseName -cne (Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant()){throw 'Object readback failed.'}
}
$rsa=[Security.Cryptography.RSA]::Create(3072)
try{
    $sig=$rsa.SignData($raw,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
}finally{$rsa.Dispose()}
$detached=Join-Path $scratch 'wrong.sig'
[IO.File]::WriteAllBytes($detached,$sig)
Rejected 'untrusted-seal' 'подпись отклонена' {& $tool -Action Seal -First -Folder $folder -Signature $detached}
if(Test-Path -LiteralPath $index){throw 'An untrusted index was created.'}
$prefix=[Text.Encoding]::ASCII.GetBytes('F1RU-PACKS-SIG-1'+$lf+[Convert]::ToBase64String($sig)+$lf)
$prior=Join-Path $scratch 'untrusted.testdata'
[IO.File]::WriteAllBytes($prior,[byte[]]($prefix+$raw))
Rejected 'untrusted-history' 'подпись отклонена' {& $tool -Action Draft -Previous $prior -Folder "$scratch\next" -MainBank $bankB}
if(Test-Path -LiteralPath "$scratch\next"){throw 'An untrusted history created output.'}
'COMPONENT_PUBLISHER_PASS files=3 records=2 rejected=8 author_key_used=0 published=0'
