[CmdletBinding()]param([string]$SourceRoot)
$ErrorActionPreference='Stop'
if(!$SourceRoot){$SourceRoot=Join-Path $PSScriptRoot '..\..'}
$root=[IO.Path]::GetFullPath((Join-Path ([IO.Path]::GetTempPath()) ('f1ru-catalog-engine-'+[guid]::NewGuid().ToString('N'))));[IO.Directory]::CreateDirectory($root)|Out-Null
try{
 # Execute exact function definitions without invoking the Engine entry point. Fake file bytes
 # are never executed. Fake publisher outcomes are used only inside this isolated harness.
 $file=(Resolve-Path -LiteralPath (Join-Path $SourceRoot 'Engine.ps1')).Path
 $parse=$null;$ast=[Management.Automation.Language.Parser]::ParseFile($file,[ref]$null,[ref]$parse)
 if($parse){throw 'Engine parser errors'}
 $names=@('ClassicSteam127','BindCatalogProfile','AssertCatalogArchive','HoldCatalogInputs','Hex','Hash','Inside')
 foreach($n in $names){
  $def=@($ast.FindAll({param($node)$node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -ceq $n},$false))
  if($def.Count -ne 1){throw ('Missing function '+$n)}
  . ([scriptblock]::Create($def[0].Extent.Text))
 }
 $manifest=Get-Content -Encoding UTF8 -Raw -LiteralPath (Join-Path $SourceRoot 'manifest.base.json')|ConvertFrom-Json
 $base=@($manifest.native_profiles|Where-Object {$_.game_version -ceq '1.27' -and $_.platform -ceq 'ea'})[0]
 $steam=@($manifest.native_profiles|Where-Object {$_.game_version -ceq '1.27' -and $_.platform -ceq 'steam'})[0]
 $old=$base | ConvertTo-Json -Depth 24 -Compress
 $checks=0
 function Check([bool]$ok,[string]$message){if(!$ok){throw ('FAIL '+$message)};$script:checks++;Write-Output ('PASS '+$message)}
 function Reject([scriptblock]$action,[string]$message,[string]$reason){$failed=$false;try{& $action|Out-Null}catch{if($_.Exception.Message -notlike $reason){throw ('Unexpected rejection: '+$message+'; '+$_.Exception.Message)};$failed=$true};Check $failed $message}
 $classic='070df27be57f5bd00c3b80d2c30773047a9c781d6ede7fc75556c2df8cf8cdc2'
 Check (ClassicSteam127 $steam.exe_sha256 $classic) 'recognizes the exact historical classic Steam pair for diagnostic only'
 Check (!(ClassicSteam127 $base.exe_sha256 $classic)) 'EA must not be reported as the Steam classic variant'
 Check (!(ClassicSteam127 $steam.exe_sha256 $steam.dat_original)) 'standard stock remains outside classic diagnostic'
 Check (!(ClassicSteam127 $steam.exe_sha256 $steam.dat_installed)) 'ordinary installed translation remains outside classic diagnostic'
 Check (!(ClassicSteam127 $steam.exe_sha256 ('1'+$classic.Substring(1)))) 'unknown adjacent DAT digest is never guessed to be classic'
 $newExe='f'*64
 $stock='1'*64;$translated='2'*64;$row=@('ea',$base.exe_sha256,$newExe,$stock,$translated)
 $p=BindCatalogProfile $manifest.native_profiles $row $newExe $stock
 Check ($p.platform -ceq 'ea' -and $p.exe_sha256 -ceq $newExe -and @($p.protected.'F1_25.exe').Count -eq 1 -and @($p.protected.'F1_25.exe')[0] -ceq $newExe) 'signed pair uses named exact template'
 Check ($p.dat_original -ceq $stock -and $p.dat_installed -ceq $translated -and $p.accepted_dat.Count -eq 0 -and $p.backup_dir -ceq ('.f1ru-v25-'+$stock)) 'backup and both states bound to full digests'
 Check (($base|ConvertTo-Json -Depth 24 -Compress) -ceq $old) 'built-in source never edited'
 foreach($f in @('patches','stock_files','install_files','protected_signatures')){Check (($p.$f|ConvertTo-Json -Depth 24 -Compress) -ceq ($base.$f|ConvertTo-Json -Depth 24 -Compress)) ('unchanged '+$f)}
 foreach($n in @('EAAntiCheat.cfg','EAAntiCheat.GameServiceLauncher.exe')){Check (($p.protected.$n -join ';') -ceq ($base.protected.$n -join ';')) ('unchanged '+$n)}
 Check ((BindCatalogProfile $manifest.native_profiles $row $newExe $translated).dat_installed -ceq $translated) 'installed archive can restore offline'
 $same=@('ea',$base.exe_sha256,$base.exe_sha256,$stock,$translated)
 Check ((BindCatalogProfile $manifest.native_profiles $same $base.exe_sha256 $stock).dat_original -ceq $stock) 'same executable with new catalog-approved DAT'
 Reject {BindCatalogProfile $manifest.native_profiles @('ea',$base.exe_sha256,$steam.exe_sha256,$stock,$translated) $steam.exe_sha256 $stock} 'cross-platform reassignment rejected' '*переопределить*'
 Reject {BindCatalogProfile $manifest.native_profiles @('steam',$base.exe_sha256,$newExe,$stock,$translated) $newExe $stock} 'wrong platform rejected' '*новый лаунчер*'
 Reject {BindCatalogProfile $manifest.native_profiles $row $newExe ('3'*64)} 'uncertified DAT refused' '*пара файлов*'
 Reject {BindCatalogProfile $manifest.native_profiles $row ('e'*64) $stock} 'uncertified EXE refused' '*пара файлов*'
 Reject {BindCatalogProfile $manifest.native_profiles @('ea',$base.exe_sha256,$newExe,$stock,$stock) $newExe $stock} 'identical original and installed refused' '*пара файлов*'
 Reject {BindCatalogProfile $manifest.native_profiles ($row+@('path')) $newExe $stock} 'extra fields rejected' '*пара файлов*'
 Reject {BindCatalogProfile $manifest.native_profiles @('ea','../../bad',$newExe,$stock,$translated) $newExe $stock} 'dynamic path rejected' '*идентификатор*'
 $legacy=$manifest.native_profiles[0]
 Reject {BindCatalogProfile $manifest.native_profiles @('ea',$legacy.exe_sha256,$newExe,$stock,$translated) $newExe $stock} 'legacy/micro template refused' '*новый лаунчер*'
 Reject {BindCatalogProfile ($manifest.native_profiles+@($base)) $row $newExe $stock} 'ambiguous base rejected' '*переопределить*'
 function BytesHash([byte[]]$b){$h=[Security.Cryptography.SHA256]::Create();try{return [BitConverter]::ToString($h.ComputeHash($b)).Replace('-','').ToLowerInvariant()}finally{$h.Dispose()}}
 $nbytes=1048623;$start=New-Object byte[] $nbytes;$start[1]=21;$start[1048577]=72;$finish=$start.Clone();$finish[1]=20;$finish[1048577]=87
 $op=[PSCustomObject]@{dat_original=BytesHash $start;dat_installed=BytesHash $finish;patches=@([PSCustomObject]@{offset=1;before='15';after='14'},[PSCustomObject]@{offset=1048577;before='48';after='57'})}
 $archive=Join-Path $root 'fixture.dat';[IO.File]::WriteAllBytes($archive,$start);AssertCatalogArchive $op $op.dat_original $archive;Check ((Hash $archive) -ceq $op.dat_original) 'projection stock->installed across 1MiB leaves input intact'
 [IO.File]::WriteAllBytes($archive,$finish);AssertCatalogArchive $op $op.dat_installed $archive;Check ((Hash $archive) -ceq $op.dat_installed) 'projection installed->stock leaves input intact'
 $finish[1]=2;[IO.File]::WriteAllBytes($archive,$finish)
 Reject {AssertCatalogArchive $op $op.dat_installed $archive} 'unknown patch anchor refused' '*байты языкового*'
 [IO.File]::WriteAllBytes($archive,$start);$op.dat_installed='3'*64
 Reject {AssertCatalogArchive $op $op.dat_original $archive} 'wrong signed projected archive rejected' '*контрольная сумма*'
 Check ((Hash $archive) -ceq $op.dat_original) 'negative projected-hash checks did not modify input'
 $empty=New-Object byte[] 0;[IO.File]::WriteAllBytes($archive,$empty)
 Reject {AssertCatalogArchive $op $op.dat_original $archive} 'empty data archive rejected' '*размер*'
 $guard=$p.protected;foreach($n in $guard.psobject.Properties.Name){$path=Join-Path $root $n;[IO.File]::WriteAllText($path,'Not executable: '+$n);$guard.$n=@((Hash $path))}
 $script:signed=$true;$script:signCalls=0
 function ValidPublisher([string]$file,[string]$org){if($org -cne 'Electronic Arts, Inc.' -or [IO.Path]::GetFileName($file) -cne 'F1_25.exe'){throw 'unexpected signature target'};$script:signCalls++;return $script:signed}
 function DoGuard{$leases=New-Object 'System.Collections.Generic.List[System.IDisposable]';try{HoldCatalogInputs $p $leases;Check ($leases.Count -eq 3) 'all three protected inputs held for reading';foreach($n in $guard.psobject.Properties.Name){$locked=$false;try{$f=[IO.File]::Open((Join-Path $root $n),'Open','ReadWrite','ReadWrite');$f.Dispose()}catch [IO.IOException]{$locked=$true};Check $locked ('write denied while verifying '+$n)}}finally{foreach($lease in $leases){$lease.Dispose()}}}
 DoGuard;Check ($script:signCalls -eq 1) 'game EXE signer independently checked'
 $script:signed=$false;Reject {DoGuard} 'untrusted publisher refused' '*подпись*'
 $script:signed=$true;$guard.'EAAntiCheat.cfg'=@(('a'*64));$calls=$script:signCalls
 Reject {DoGuard} 'unknown protection file rejected before any mutation' '*исходный файл сохранён*'
 Check ($script:signCalls -eq $calls) 'valid publisher cannot waive protection pin'
 Write-Output ('CATALOG_ENGINE_PASS checks='+$checks+' game_writes=0 registry_writes=0 network_calls=0 signature_test_double=true')
}finally{
 $prefix=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')+'\f1ru-catalog-engine-'
 if(!([IO.Path]::GetFullPath($root).StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase))){throw 'Unexpected test root'}
 foreach($n in @('F1_25.exe','EAAntiCheat.GameServiceLauncher.exe','EAAntiCheat.cfg','fixture.dat')){[IO.File]::Delete((Join-Path $root $n))}
 [IO.Directory]::Delete($root,$false)
}