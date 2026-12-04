[CmdletBinding()]param()
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
# Isolate the pure signer/history functions. No network, installed game, publisher key, or live ledger.
$t=$null;$ee=$null;$p=Join-Path $PSScriptRoot 'Manage-Catalog.ps1'
$ast=[Management.Automation.Language.Parser]::ParseFile($p,[ref]$t,[ref]$ee);if($ee.Count){throw 'Source parser error'}
foreach($f in $ast.FindAll({param($e) $e -is [Management.Automation.Language.FunctionDefinitionAst]},$false)){
 if($f.Name -in 'Need','NoLinks','Signed','ReadSigned','Atomic','Slot','PublishLocal','RecordSigned','ReconcileHistory'){
  . ([ScriptBlock]::Create($f.Extent.Text))
 }
}
$n=0;function Assert([bool]$ok,[string]$msg){if(!$ok){throw "FAIL: $msg"};$script:n++}
function Deny($op,[string]$msg){$denied=$false;try{& $op|Out-Null}catch{$denied=$true};Assert $denied $msg}
$work=Join-Path ([IO.Path]::GetTempPath()) ('F1RU-Authority-Test-'+[guid]::NewGuid().ToString('N'));$stateDir=Join-Path $work 'ledger';$ledgerFile=Join-Path $stateDir 'head.signed'
$ascii=[Text.Encoding]::ASCII;$r=New-Object Security.Cryptography.RSACryptoServiceProvider(3072);$r.PersistKeyInCsp=$false
try{
 . (Join-Path $PSScriptRoot 'Validate-Installation.ps1')
 $fx='46009bd31f49d93a92d73cbd0b66131d2b37964a92da7293168d3c3a872d9389';$fd='070df27be57f5bd00c3b80d2c30773047a9c781d6ede7fc75556c2df8cf8cdc2'
 Assert (KnownLocalClassic 'steam' $fx $fd $true) 'exact registered classic pair recognized'
 Assert (!(KnownLocalClassic 'ea' $fx $fd $true)) 'cross platform classic rejected'
 Assert (!(KnownLocalClassic 'steam' ('1'*64) $fd $true)) 'unknown executable classic rejected'
 Assert (!(KnownLocalClassic 'steam' $fx ('1'*64) $true)) 'other DAT remains unknown'
 Assert (!(KnownLocalClassic 'steam' $fx $fd $false)) 'unregistered snapshot never grants a font classification'
 [void][IO.Directory]::CreateDirectory($stateDir)
 $a='steam|'+('a'*64)+'|'+('a'*64)+'|'+('b'*64)+'|'+('c'*64)
 $b='ea|'+('d'*64)+'|'+('d'*64)+'|'+('e'*64)+'|'+('f'*64)
 $c='ea|'+('d'*64)+'|'+('1'*64)+'|'+('e'*64)+'|'+('f'*64)
 $d='steam|'+('a'*64)+'|'+('2'*64)+'|'+('b'*64)+'|'+('c'*64)
 $seed=Signed $r 1 @($a,$b);$two=Signed $r 2 @($a,$b,$c);$fork=Signed $r 2 @($a,$b,$d)
 Assert ((ReadSigned $seed $r).sequence -eq 1) 'signed envelope valid'
 $temp=$seed.Clone();$temp[-2]=[byte][char]'9';Deny {ReadSigned $temp $r} 'tamper rejected'
 Deny {ReadSigned (Signed $r 1 @($a,$a)) $r} 'ambiguous tuples rejected'
 Atomic $ledgerFile $seed;$val=ReconcileHistory $seed $r @($a,$b)
 Assert ([IO.File]::Exists((Slot 1))) 'seed slot created'
 RecordSigned $two 2;Deny {RecordSigned $fork 2} 'same seq fork cannot be committed'
 $head=ReconcileHistory $seed $r @($a,$b)
 Assert ((ReadSigned $head $r).sequence -eq 2 -and (ReadSigned ([IO.File]::ReadAllBytes($ledgerFile)) $r).sequence -eq 2) 'append-before-head crash repaired'
 Deny {ReconcileHistory $fork $r @($a,$b)} 'replaced head fork rejected'
 $dest=Join-Path $work 'inbox.signed';PublishLocal $two $dest $r
 Deny {PublishLocal $fork $dest $r} 'destination fork rejected'
 Deny {PublishLocal $seed $dest $r} 'destination downgrade rejected'
 Assert ([Convert]::ToBase64String([IO.File]::ReadAllBytes($dest)) -ceq [Convert]::ToBase64String($two)) 'rejected write is inert'
 Deny {PublishLocal (Signed $r 3 @($a,$b,$d)) $dest $r} 'dropped row rejected'
 [IO.File]::Delete((Slot 1));Deny {ReconcileHistory $two $r @($a,$b)} 'incomplete history rejected'
 Write-Output ("CATALOG_AUTHORITY_TESTS_PASS checks="+$n+" production_key_used=false game_writes=0")
}finally{
 $r.Dispose();$canonical=[IO.Path]::GetFullPath($work);if([IO.Path]::GetDirectoryName($canonical) -ine [IO.Path]::GetTempPath().TrimEnd('\') -or [IO.Path]::GetFileName($canonical) -cnotmatch '^F1RU-Authority-Test-[0-9a-f]{32}$'){throw 'Unexpected test cleanup path'}
 NoLinks $canonical;Remove-Item -LiteralPath $canonical -Recurse -Force
}
