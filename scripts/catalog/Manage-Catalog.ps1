[CmdletBinding()]
param(
 [Parameter(Mandatory=$true)][ValidateSet('Initialize','Inspect','Promote','Export','TestSnapshot')][string]$Action,
 [string]$GamePath,[string]$Output
)
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
foreach($mod in @('Utility','Management','Security')){Import-Module (Join-Path $PSHOME ("Modules/Microsoft.PowerShell."+$mod+"/Microsoft.PowerShell."+$mod+".psd1")) -ErrorAction Stop}
$source=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$manifestFile=Join-Path $source 'manifest.base.json'
$stateDir=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Karsvein/F1RU/catalog-authority-v1'
$ledgerFile=Join-Path $stateDir 'head.signed'
$ascii=[Text.Encoding]::ASCII
$container='F1RU.CompatibilityCatalog.v1'
function Need([bool]$ok,[string]$why){if(!$ok){throw $why}}
function Sha([string]$file){(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()}
function NoLinks([string]$path){
 $p=[IO.Path]::GetFullPath($path);Need ($p -match '^[a-zA-Z]:\\') 'Expected a local drive'
 while($p){if((Test-Path -LiteralPath $p) -and (([IO.File]::GetAttributes($p) -band [IO.FileAttributes]::ReparsePoint) -ne 0)){throw 'Linked paths not accepted'};$p=[IO.Path]::GetDirectoryName($p)}
}
function Key([bool]$create){
 $k=New-Object Security.Cryptography.CspParameters(24,'Microsoft Enhanced RSA and AES Cryptographic Provider',$container)
 $k.KeyNumber=2;$k.Flags=[Security.Cryptography.CspProviderFlags]::NoPrompt
 if($create){$k.Flags=$k.Flags -bor [Security.Cryptography.CspProviderFlags]::UseNonExportableKey}else{$k.Flags=$k.Flags -bor [Security.Cryptography.CspProviderFlags]::UseExistingKey}
 $rsa=New-Object Security.Cryptography.RSACryptoServiceProvider(3072,$k);$rsa.PersistKeyInCsp=$true
 Need ($rsa.KeySize -eq 3072 -and !$rsa.CspKeyContainerInfo.Exportable) 'Expected an existing non-exportable 3072-bit signing key in the current Windows account'
 return $rsa
}
function Signed($rsa,[int]$seq,[string[]]$rows){
 Need ($seq -ge 1 -and $rows.Count -ge 1 -and $rows.Count -le 128) 'Catalog capacity or sequence exhausted'
 $bytes=$ascii.GetBytes("F1RU-CATALOG-1`nsequence=$seq`n"+(($rows -join "`n")+"`n"))
 $sig=$rsa.SignData($bytes,'SHA256')
 return ,$ascii.GetBytes("F1RU-CATALOG-SIG-1`n"+[Convert]::ToBase64String($sig)+"`n"+$ascii.GetString($bytes))
}
function ReadSigned([byte[]]$raw,$rsa){
 Need ($raw.Length -gt 0 -and $raw.Length -le 65536) 'Invalid catalog size'
 foreach($b in $raw){Need ($b -eq 10 -or ($b -ge 32 -and $b -le 126)) 'Invalid catalog encoding'}
 $parts=$ascii.GetString($raw) -csplit "`n",3
 Need ($parts.Count -eq 3 -and $parts[0] -ceq 'F1RU-CATALOG-SIG-1') 'Unknown catalog envelope'
 $sig=[Convert]::FromBase64String($parts[1]);Need ([Convert]::ToBase64String($sig) -ceq $parts[1] -and $rsa.VerifyData($ascii.GetBytes($parts[2]),'SHA256',$sig)) 'Invalid catalog signature'
 $lines=$parts[2] -csplit "`n";Need ($lines.Count -ge 4 -and $lines.Count -le 131 -and $lines[0] -ceq 'F1RU-CATALOG-1' -and $lines[-1] -ceq '' -and $lines[1] -cmatch '^sequence=([1-9][0-9]{0,9})$') 'Invalid catalog payload'
 $seq=[int]($lines[1].Substring(9));$rows=@($lines[2..($lines.Length-2)])
 $seen=@{};foreach($row in $rows){Need ($row -cmatch '^(ea|steam)(\|[0-9a-f]{64}){4}$') 'Malformed catalog record';$fields=$row.Split('|');Need ($fields[3] -cne $fields[4]) 'Stock and installed digest are identical';foreach($digest in $fields[3..4]){$i=$fields[2]+':'+$digest;Need (!$seen.ContainsKey($i)) 'Ambiguous catalog record';$seen[$i]=$true}}
 return @{sequence=$seq;rows=$rows}
}
function Atomic([string]$path,[byte[]]$bytes){
 $path=[IO.Path]::GetFullPath($path);NoLinks $path;$dir=[IO.Path]::GetDirectoryName($path);[void][IO.Directory]::CreateDirectory($dir);NoLinks $path
 $tmp=[IO.Path]::Combine($dir,('catalog-'+[guid]::NewGuid().ToString('N')+'.tmp'))
 try{$fs=[IO.File]::Open($tmp,'CreateNew','Write','None');try{$fs.Write($bytes,0,$bytes.Length);$fs.Flush($true)}finally{$fs.Dispose()}
 if([IO.File]::Exists($path)){$backup=$tmp+'.old';[IO.File]::Replace($tmp,$path,$backup);[IO.File]::Delete($backup)}else{[IO.File]::Move($tmp,$path)}
 }finally{if([IO.File]::Exists($tmp)){[IO.File]::Delete($tmp)}}
}
function TrustedRows{
 $base=@($manifest.native_profiles|Where-Object {$_.game_version -eq '1.27' -and $_.platform -in @('ea','steam')}|Sort-Object platform)
 Need ($base.Count -eq 2) 'Two exact platform templates required'
 foreach($p in $base){$p.platform+'|'+$p.exe_sha256+'|'+$p.exe_sha256+'|'+$p.dat_original+'|'+$p.dat_installed}
}
function Slot([int]$seq){return (Join-Path $stateDir ('sequence-'+$seq.ToString('D4')+'.signed'))}
function RecordSigned([byte[]]$raw,[int]$seq){
 $file=Slot $seq;NoLinks $file
 # Never replace a sequence slot. If a complete append already exists, only identical signed bytes are allowed.
 if([IO.File]::Exists($file)){Need ((Get-Item -LiteralPath $file).Length -eq $raw.Length -and ([Convert]::ToBase64String([IO.File]::ReadAllBytes($file)) -ceq [Convert]::ToBase64String($raw))) 'Divergent signature at this sequence';return}
 $stage=Join-Path $stateDir ('sign-'+[guid]::NewGuid().ToString('N')+'.tmp')
 try{$f=[IO.File]::Open($stage,'CreateNew','Write','None');try{$f.Write($raw,0,$raw.Length);$f.Flush($true)}finally{$f.Dispose()};[IO.File]::Move($stage,$file)}
 finally{if([IO.File]::Exists($stage)){[IO.File]::Delete($stage)}}
}
function ReconcileHistory([byte[]]$current,$key,[string[]]$seedRows){
 $head=ReadSigned $current $key
 $slots=@([IO.Directory]::EnumerateFiles($stateDir,'sequence-*.signed')|Select-Object -First 129)
 if(!$slots.Count){Need ($head.sequence -eq 1 -and ($head.rows -join ',') -ceq ($seedRows -join ',')) 'Signed issuance history is missing';RecordSigned $current 1;return ,$current}
 Need ($slots.Count -le 127 -and $head.sequence -le $slots.Count) 'Signed issuance history is incomplete'
 $previous=$null;$bytes=$null
 for($n=1;$n -le $slots.Count;$n++){
  $f=Slot $n;NoLinks $f;Need ([IO.File]::Exists($f) -and (Get-Item -LiteralPath $f).Length -le 65536) 'Hole in signed issuance history'
  $bytes=[IO.File]::ReadAllBytes($f);$v=ReadSigned $bytes $key;Need ($v.sequence -eq $n) 'Invalid historical sequence'
  if($null -eq $previous){Need (($v.rows -join ',') -ceq ($seedRows -join ',')) 'History does not start at trusted seed'}
  else{Need ($v.rows.Count -eq ($previous.rows.Count+1)) 'Invalid signed history step';foreach($oldRow in $previous.rows){Need ($v.rows -ccontains $oldRow) 'History dropped a previously signed row'}}
  if($n -eq $head.sequence){Need ([Convert]::ToBase64String($bytes) -ceq [Convert]::ToBase64String($current)) 'History fork detected; signing blocked'}
  $previous=$v
 }
 if($head.sequence -lt $slots.Count){Atomic $ledgerFile $bytes}
 return ,$bytes
}
function PublishLocal([byte[]]$data,[string]$path,$key){
 if(!$path){return};$path=[IO.Path]::GetFullPath($path);Need ($path.EndsWith('.signed',[StringComparison]::OrdinalIgnoreCase) -and $path -ine $ledgerFile) 'Expected separate .signed output file';NoLinks $path
 $new=ReadSigned $data $key
 if([IO.File]::Exists($path)){Need ((Get-Item -LiteralPath $path).Length -le 65536) 'Output is not a small signed catalog';$oldBytes=[IO.File]::ReadAllBytes($path);$old=ReadSigned $oldBytes $key
  if([Convert]::ToBase64String($data) -ceq [Convert]::ToBase64String($oldBytes)){return}
  Need ($new.sequence -gt $old.sequence) 'Divergence: refuses to overwrite equal or newer output';foreach($s in $old.rows){Need ($new.rows -ccontains $s) 'Divergence: missing previous record'}
 };Atomic $path $data
}
NoLinks $manifestFile
Need ((Sha $manifestFile) -ceq '2732220bf621258ed0b3665d04cd937f3591842629d965055f7b5b820d249c02') 'The trusted r3 base manifest changed; maintainer review is required'
$manifest=Get-Content -LiteralPath $manifestFile -Raw -Encoding UTF8|ConvertFrom-Json
if($Action -in @('Inspect','Promote','TestSnapshot')){
 if($Output -and $GamePath){$g=[IO.Path]::GetFullPath($GamePath).TrimEnd('\')+'\';Need (![IO.Path]::GetFullPath($Output).StartsWith($g,[StringComparison]::OrdinalIgnoreCase)) 'Output must be outside the installed game'}
 . (Join-Path $PSScriptRoot 'Validate-Installation.ps1')
 $proposal=InspectStock $GamePath ($Action -ne 'TestSnapshot')
 if($Action -eq 'Inspect'){$proposal | Select-Object platform,templateExe,exe,stockDat,installedDat,observedDat,alreadyLocalized,disposition | ConvertTo-Json;return}
 if($Action -eq 'Promote' -and $proposal.disposition -ceq 'KNOWN_LOCAL_FONT'){Write-Output 'KNOWN_LOCAL_FONT steam=1.27 classic=true new_patch=false no_issuance=true';return}
 if($Action -eq 'TestSnapshot'){$row=($proposal.platform,$proposal.templateExe,$proposal.exe,$proposal.stockDat,$proposal.installedDat) -join '|';ConfirmRoundTrip $proposal $row;return}
}
NoLinks $stateDir;[void][IO.Directory]::CreateDirectory($stateDir);$lp=Join-Path $stateDir 'authority.lock';NoLinks $lp;$lock=[IO.File]::Open($lp,'OpenOrCreate','ReadWrite','None')
$rsa=$null
try{
 NoLinks $ledgerFile
 if($Action -eq 'Initialize' -and ![IO.File]::Exists($ledgerFile)){
  $existing=$null;try{$existing=Key $false}catch [Security.Cryptography.CryptographicException]{$e=$_.Exception;while($e.InnerException){$e=$e.InnerException};if($e.HResult -ne -2146893802){throw}}
  if($existing){$existing.Dispose();throw 'Existing signing key has no ledger. Recover the original signed head; never start a competing history.'}
  $helperPath=Join-Path $source 'CatalogFeed.cs'
  if([IO.File]::Exists($helperPath)){Need ([IO.File]::ReadAllText($helperPath).Contains('const string Modulus="__CATALOG_RSA_MODULUS__";')) 'Launcher already pins another authority; use the original publisher account.'}
  $rsa=Key $true
 }else{$rsa=Key $false}
 $modulus=[Convert]::ToBase64String($rsa.ExportParameters($false).Modulus)
 if($Action -in @('Promote','Export')){$helper=[IO.File]::ReadAllText((Join-Path $source 'CatalogFeed.cs'));Need ($helper.Contains('const string Modulus="'+$modulus+'";')) 'Authority is not pinned by this launcher'}
 $baseRows=@(TrustedRows)
 if(![IO.File]::Exists($ledgerFile)){
  Need ($Action -eq 'Initialize') 'Initialize trusted baseline first';$seed=Signed $rsa 1 $baseRows;[void](ReadSigned $seed $rsa);Atomic $ledgerFile $seed
 }
 Need ((Get-Item -LiteralPath $ledgerFile).Length -le 65536) 'Invalid maintainer ledger';$raw=ReconcileHistory ([IO.File]::ReadAllBytes($ledgerFile)) $rsa $baseRows;$head=ReadSigned $raw $rsa
 foreach($row in $baseRows){Need ($head.rows -ccontains $row) 'Baseline missing from maintainer ledger'}
 if($Action -eq 'Initialize'){$seed=Signed $rsa 1 $baseRows;PublishLocal $seed $Output $rsa;Write-Output ('PUBLIC_MODULUS='+$modulus);Write-Output 'CATALOG_SEED_PASS sequence=1 rows=2 private_key_exported=false';return}
 if($Action -eq 'Promote'){
  $row=($proposal.platform,$proposal.templateExe,$proposal.exe,$proposal.stockDat,$proposal.installedDat) -join '|'
  if($head.rows -cnotcontains $row){
   Need (!$proposal.alreadyLocalized) 'Only a verified stock reference can authorize a new profile'
   Need ($head.rows.Count -lt 128) 'Catalog full'
   foreach($item in $head.rows){$f=$item.Split('|');if($f[2] -ceq $proposal.exe){throw 'Previously approved executable: inconsistent or ambiguous platform/resource pair'}}
   ConfirmRoundTrip $proposal $row
   $next=[int]($head.sequence+1);$raw=Signed $rsa $next (@($head.rows)+@($row));$new=ReadSigned $raw $rsa;Need ($new.sequence -eq $next) 'Signing integrity failure';RecordSigned $raw $next;Atomic $ledgerFile $raw;$head=$new
  }else{Write-Output 'KNOWN: exact input already approved; catalog sequence unchanged'}
 }
 PublishLocal $raw $Output $rsa
 Write-Output ('CATALOG_HEAD_PASS sequence='+$head.sequence+' rows='+$head.rows.Count+' network_calls=0 game_writes=0')
}finally{if($rsa){$rsa.Dispose()};$lock.Dispose()}
