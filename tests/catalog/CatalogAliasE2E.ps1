# Optional end-to-end test, not a publisher. Real stock inputs are read once and only copied.
# The negative and positive catalog are ephemeral and never trusted by the shipping binary.
[CmdletBinding()]param([Parameter(Mandatory=$true)][string]$EvidenceJson,[Parameter(Mandatory=$true)][string]$Output,[string]$SourceRoot)
$ErrorActionPreference='Stop'
if(!$SourceRoot){$SourceRoot=Join-Path $PSScriptRoot '..\..'}
$source=(Resolve-Path -LiteralPath $SourceRoot).Path;$evidence=Get-Content -LiteralPath $EvidenceJson -Raw -Encoding UTF8|ConvertFrom-Json
$out=[IO.Path]::GetFullPath($Output);if([IO.File]::Exists($out)){throw 'Choose a new output file'}
$testId=[guid]::NewGuid().ToString('N');$temp=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\');$testHome=Join-Path $temp ('f1ru-catalog-e2e-'+$testId)
$game=Join-Path $testHome 'test-game-ea';$seed=Join-Path $testHome 'updates\catalog-seed.signed'
$names=@('F1_25.exe','game.dat','EAAntiCheat.GameServiceLauncher.exe','EAAntiCheat.cfg','2025_asset_groups\ui_package\fonts_japanese.erp','2025_asset_groups\ui_package\fonts_efigs_r_p.erp')
$utf8=New-Object Text.UTF8Encoding($false)
function Digest([string]$path){$v=Get-FileHash -Algorithm SHA256 -LiteralPath $path;return $v.Hash.ToLowerInvariant()}
function Within([string]$child,[string]$expected){$path=[IO.Path]::GetFullPath($child);if(!$path.StartsWith($expected.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Fixture escaped its directory'};return $path}
function CopyFile([string]$from,[string]$to){
 $dest=Within $to $testHome
 [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))|Out-Null;[IO.File]::Copy($from,$dest,$false)
}
function WriteTestEnvelope([string]$dest,[int]$sequence,[string[]]$rows) {
 $payload="F1RU-CATALOG-1`nsequence="+$sequence+"`n"+($rows -join "`n")+"`n"
 $bytes=[Text.Encoding]::ASCII.GetBytes($payload)
 $sig=$rsa.SignData($bytes,'SHA256');[IO.File]::WriteAllText($dest,"F1RU-CATALOG-SIG-1`n"+[Convert]::ToBase64String($sig)+"`n"+$payload,[Text.Encoding]::ASCII)
}
$records=New-Object 'System.Collections.Generic.List[object]'
function RunCase([string]$name,[string]$action,[string]$variant,[int]$expected,[string]$marker){
 $ps=Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
 $log=(& $ps -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $testHome 'Engine.ps1') -GamePath $game -TestMode -Action $action -Translation $variant|Out-String)
 $code=$LASTEXITCODE;$records.Add(@{case=$name;action=$action;variant=$variant;exitStatus=$code;output=$log.Trim()})
 if($code -ne $expected -or !$log.Contains($marker) -or ($expected -eq 0 -and !$log.Contains('CATALOG_PROFILE platform=ea template=1.27 source=signed'))){throw ('Case failed: '+$name+'; '+$log)}
 Write-Output ($name+' exit='+$code+' expected='+$expected)
}
if([IO.Directory]::Exists($testHome)){throw 'Fixture already exists'}
[IO.Directory]::CreateDirectory($game)|Out-Null;[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($seed))|Out-Null
$rsa=$null
try{
 $csp=New-Object Security.Cryptography.CspParameters(24);$csp.Flags=[Security.Cryptography.CspProviderFlags]::CreateEphemeralKey
 $rsa=New-Object Security.Cryptography.RSACryptoServiceProvider(2048,$csp);$rsa.PersistKeyInCsp=$false
 foreach($n in $names){$inputFile=$evidence.inputs.$n;if(!$inputFile -or (Digest $inputFile.path) -cne $inputFile.sha256){throw ('Fixture input hash mismatch: '+$n)};CopyFile $inputFile.path (Join-Path $game $n)}
 foreach($n in @('Engine.ps1','Compatibility.cs')){CopyFile (Join-Path $source $n) (Join-Path $testHome $n)}
 CopyFile (Join-Path $source 'manifest.base.json') (Join-Path $testHome 'manifest.json');$m=Get-Content (Join-Path $testHome 'manifest.json') -Encoding UTF8 -Raw|ConvertFrom-Json
 foreach($n in $m.payload.PSObject.Properties.Name){if($n -cnotmatch '\A[A-Za-z0-9._-]+\z'){throw 'Unexpected payload path'};CopyFile (Join-Path $source ('payload\'+$n)) (Join-Path $testHome ('payload\'+$n))}
 $feed=[IO.File]::ReadAllText((Join-Path $source 'CatalogFeed.cs'))
 if(!$feed.Contains('return LocalRefreshAt(SeedAt(home),CacheRoot(),Modulus);') -or !$feed.Contains('"inbox.signed"') -or $feed.Contains('__CATALOG_RSA_MODULUS__')){throw 'Expected final pinned local-only inbox verifier'}
 $pinnedFeed=$feed
 # Only the public verification key and cache location change in the test copy.
 $fm='const string Modulus="[^"]+";';$fc='static string CacheRoot\(\)\{[^}]+\}'
 if([regex]::Matches($feed,$fm).Count -ne 1 -or [regex]::Matches($feed,$fc).Count -ne 1){throw 'Fixture seam mismatch'}
 $feed=[regex]::Replace($feed,$fm,'const string Modulus="'+[Convert]::ToBase64String($rsa.ExportParameters($false).Modulus)+'";')
 $feed=[regex]::Replace($feed,$fc,'static string CacheRoot(){return @"'+(Join-Path $testHome 'cache')+'";}')
 [IO.File]::WriteAllText((Join-Path $testHome 'CatalogFeed.cs'),$feed,(New-Object Text.UTF8Encoding($true)))
 $shipTest=Join-Path $testHome 'shipping-pub-test';$shipCache=Join-Path $shipTest 'cache';$cache=Join-Path $testHome 'cache'
 [IO.Directory]::CreateDirectory($shipCache)|Out-Null;[IO.Directory]::CreateDirectory($cache)|Out-Null
 $pinnedFeed=[regex]::Replace($pinnedFeed,$fc,'static string CacheRoot(){return @"'+$shipCache+'";}')
 [IO.File]::WriteAllText((Join-Path $shipTest 'CatalogFeed.cs'),$pinnedFeed,(New-Object Text.UTF8Encoding($true)))
 CopyFile (Join-Path $source 'updates/catalog-seed.signed') (Join-Path $shipTest 'updates/catalog-seed.signed')
 $inbox=Join-Path $cache 'inbox.signed';$current=Join-Path $cache 'current.signed'
 $refreshScript=Join-Path $testHome 'refresh-fixture.ps1'
 [IO.File]::WriteAllText($refreshScript,'param([string]$LocalHome);$ErrorActionPreference="Stop";[Console]::OutputEncoding=New-Object Text.UTF8Encoding($false);Add-Type -Path (Join-Path $LocalHome "CatalogFeed.cs");[CatalogFeed]::Refresh($LocalHome)',(New-Object Text.UTF8Encoding($true)))
 function RefreshCase([string]$n,[string]$working,[string]$expected){
  $ps=Join-Path $env:WINDIR 'System32/WindowsPowerShell/v1.0/powershell.exe'
  $log=(& $ps -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $refreshScript -LocalHome $working | Out-String).Trim()
  $rc=$LASTEXITCODE;if($rc -ne 0 -or $log -notlike $expected){throw ($n+': '+$log)}
  $records.Add(@{case=$n;action='local signed inbox refresh';exitStatus=$rc;output=$log});Write-Output ($n+' '+$log)
 }
 $p=@($m.native_profiles|Where-Object {$_.platform -ceq 'ea' -and $_.game_version -ceq '1.27'})[0]
 $dat=Join-Path $game 'game.dat';if((Digest $dat) -cne $p.dat_original -or (Digest (Join-Path $game 'F1_25.exe')) -cne $p.exe_sha256){throw 'Need EA app 1.27 fixture'}
 $stream=[IO.File]::Open($dat,'Append','Write','None');try{$tail=[Text.Encoding]::ASCII.GetBytes('F1RU ISOLATED CATALOG TEST ONLY');$stream.Write($tail,0,$tail.Length)}finally{$stream.Dispose()}
 $stock=Digest $dat;$counterpart=Join-Path $testHome 'counterpart.dat';[IO.File]::Copy($dat,$counterpart)
 $stream=[IO.File]::Open($counterpart,'Open','ReadWrite','None');try{foreach($patch in $p.patches){$stream.Position=[long]$patch.offset;for($i=0;$i -lt $patch.before.Length;$i+=2){if($stream.ReadByte() -ne [Convert]::ToByte($patch.before.Substring($i,2),16)){throw 'Fixture patch anchor changed'}};$stream.Position=[long]$patch.offset;for($i=0;$i -lt $patch.after.Length;$i+=2){$stream.WriteByte([Convert]::ToByte($patch.after.Substring($i,2),16))}}}finally{$stream.Dispose()}
 $installed=Digest $counterpart;[IO.File]::Delete($counterpart)
 $beforeFiles=@(Get-ChildItem -LiteralPath $game -Force -Recurse|ForEach-Object FullName)
 $stockRow='ea|'+$p.exe_sha256+'|'+$p.exe_sha256+'|'+$p.dat_original+'|'+$p.dat_installed
 $aliasRow='ea|'+$p.exe_sha256+'|'+$p.exe_sha256+'|'+$stock+'|'+$installed
 WriteTestEnvelope $seed 1 @($stockRow);$seedHash=Digest $seed
 $miss='CATALOG_MISS exe_sha256='+$p.exe_sha256+' dat_sha256='+$stock
 RunCase 'baseline-no-alias' 'prepare' 'russian' 1 $miss
 if((Digest $dat) -cne $stock -or (Compare-Object $beforeFiles @(Get-ChildItem -LiteralPath $game -Force -Recurse|ForEach-Object FullName))){throw 'Baseline wrote fixture'}
 WriteTestEnvelope $inbox 2 @($stockRow,$aliasRow)
 CopyFile $inbox (Join-Path $shipCache 'inbox.signed')
 RefreshCase 'shipping-pin-rejects-test-key' $shipTest '*отклон*'
 if(Test-Path -LiteralPath (Join-Path $shipCache 'current.signed')){throw 'Shipping key accepted temporary signer'}
 RunCase 'unimported-inbox-is-not-trusted' 'prepare' 'russian' 1 $miss
 RefreshCase 'import-verified-cumulative-inbox' $testHome '*обновлён*2*'
 if((Digest $seed) -cne $seedHash -or (Digest $current) -cne (Digest $inbox)){throw 'Unexpected published cache contents'}
 [IO.File]::Delete($inbox)
 RefreshCase 'cached-revision-offline' $testHome '*ревизия 2*без сети*'
 RunCase 'catalog-prepare' 'prepare' 'russian' 0 'PREPARE PASS'
 if((Compare-Object $beforeFiles @(Get-ChildItem -LiteralPath $game -Force -Recurse|ForEach-Object FullName))){throw 'Prepare wrote fixture directory'}
 foreach($v in @('russian','original_names')){
  RunCase ('catalog-install-'+$v) 'install' $v 0 'INSTALL PASS'
  if((Digest $dat) -cne $installed){throw 'Patched DAT mismatch'}
  $lng=Join-Path $game 'localisation\2025_russian\language_eng.lng';$want=if($v -ceq 'russian'){$m.lng}else{$m.translation_variants.original_names.sha256}
  if((Digest $lng) -cne $want){throw 'Installed language mismatch'}
  $state=Get-Content -Encoding UTF8 -Raw (Join-Path $game ('.f1ru-v25-'+$stock+'\state.json'))|ConvertFrom-Json
  if($null -ne $state.game_version -or $state.template_game_version -cne '1.27'){throw 'Template incorrectly presented as actual game version'}
  RunCase ('catalog-restore-'+$v) 'restore' $v 0 'RESTORE PASS'
  if((Digest $dat) -cne $stock -or (Test-Path -LiteralPath $lng)){throw 'Restore failed'}
 }
 foreach($n in $names){if($n -cne 'game.dat' -and (Digest (Join-Path $game $n)) -cne $evidence.inputs.$n.sha256){throw 'Original immutable fixture member changed'}
  if((Digest $evidence.inputs.$n.path) -cne $evidence.inputs.$n.sha256){throw 'Original input file changed'}}
 $result=[ordered]@{status='PASS';scope='real signed EA 1.27 EXE, EA DAT with synthetic test-only trailer, stock inputs from supplied reference list; isolated copies, ephemeral key and test-only cache; no actual user build certified';stockAlias=$stock;installedAlias=$installed;gameLaunched=$false;installedGameWrites=0;networkCallsByCatalog=0;productionSigning=$false;shippingVerifierSha256=Digest (Join-Path $source 'CatalogFeed.cs');fixtureVerifierSha256=Digest (Join-Path $testHome 'CatalogFeed.cs');fixtureSeedSha256=$seedHash;fixtureCacheSha256=Digest $current;runtimeEngineSha256=Digest (Join-Path $testHome 'Engine.ps1');cases=@($records.ToArray())}
 [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($out))|Out-Null;[IO.File]::WriteAllText($out,($result|ConvertTo-Json -Depth 8),$utf8)
 Write-Output ('CATALOG_ALIAS_E2E_PASS cases='+$records.Count+' both_translations=true stock_roundtrip=true signature=real_ea production_signing=false')
}finally{
 if($rsa){$rsa.Dispose()}
 $full=[IO.Path]::GetFullPath($testHome);if($full -cne (Join-Path $temp ('f1ru-catalog-e2e-'+$testId)) -or !$full.StartsWith($temp+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Invalid cleanup root'}
 if([IO.Directory]::Exists($full)){
  $bad=Get-ChildItem -LiteralPath $full -Force -Recurse -Attributes ReparsePoint -ErrorAction Stop
  if($bad -or ((Get-Item -LiteralPath $full -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Unexpected reparse point; preserving isolated fixture'}
  Remove-Item -LiteralPath $full -Force -Recurse
 }
}