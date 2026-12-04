# Read game files, never execute them. All writes made by Engine happen in a fresh staging directory.
function RegisteredFolder([string]$directory,[string]$platform){
 if($platform -eq 'ea'){
  foreach($view in @('Registry32','Registry64')){$root=[Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine',$view);try{
   $apps=$root.OpenSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall');if(!$apps){continue};try{
    foreach($name in $apps.GetSubKeyNames()|Select-Object -First 2048){$app=$apps.OpenSubKey($name);if(!$app){continue};try{
     $display=[string]$app.GetValue('DisplayName','');$loc=[string]$app.GetValue('InstallLocation','')
     if($display -match '^F1(?:\s|[®™])*25(?:\s|$)' -and ![string]::IsNullOrWhiteSpace($loc) -and [IO.Path]::IsPathRooted($loc) -and [IO.Path]::GetFullPath($loc).TrimEnd('\') -ieq $directory){return $true}
    }finally{$app.Dispose()}}
   }finally{$apps.Dispose()}
  }finally{$root.Dispose()}}
  return $false
 }
 LoadAuthorityFinder
 $p=[IO.Directory]::GetParent($directory);if(!$p -or $p.Name -ine 'common' -or !$p.Parent -or $p.Parent.Name -ine 'steamapps'){return $false}
 $acf=Join-Path $p.Parent.FullName 'appmanifest_3059520.acf';NoLinks $acf
 if(![IO.File]::Exists($acf) -or (Get-Item -LiteralPath $acf).Length -gt 1048576){return $false}
 return [CatalogAuthorityFolders]::IsSteam($directory,[IO.File]::ReadAllText($acf))
}
function LoadAuthorityFinder{
 # Reuse the launcher's bounded Valve KeyValues parser, then require a matching client appmanifest.
 if(!('CatalogAuthorityFolders' -as [type])){
  $finderPath=Join-Path $source 'GameLocation.cs'
  $type=[IO.File]::ReadAllText($finderPath)+[Environment]::NewLine+@'
public static class CatalogAuthorityFolders {
 public static string[] Discover() {
  var result=new System.Collections.Generic.List<string>();
  foreach(var h in GameLocation.Find("","").Candidates)if(h.Source==GameLocation.SteamSource||h.Source==GameLocation.EaSource)result.Add(h.Path);
  return result.ToArray();
 }
 public static bool IsSteam(string p, string acf) {
  var hits=GameLocation.Find("","").Candidates;
  string leaf=GameLocation.ParseInstallDirectory(acf);
  foreach(var h in hits) if(h.Source==GameLocation.SteamSource &&
   System.String.Equals(h.Path,p,System.StringComparison.OrdinalIgnoreCase) &&
   System.String.Equals(System.IO.Path.GetFileName(p),leaf,System.StringComparison.OrdinalIgnoreCase))return true;
  return false;
 }
}
'@
  Add-Type -TypeDefinition $type -ErrorAction Stop
 }
}
function RequireEaSignature([string]$file){
 $s=Microsoft.PowerShell.Security\Get-AuthenticodeSignature -LiteralPath $file
 Need ($s.Status -eq 'Valid' -and $null -ne $s.SignerCertificate -and $s.SignerCertificate.Subject -match '(?:^|,\s*)O="Electronic Arts, Inc\."(?:,|$)') 'Valid Electronic Arts signature required'
}
function KnownLocalClassic([string]$platform,[string]$exe,[string]$dat,[bool]$registered){
 # Detection only. F1 25 Steam 1.27, previously verified classic-font output (2026-11-17).
 # This identity is never a stock digest, a candidate row or permission to write.
 return ($registered -and $platform -ceq 'steam' -and $exe -ceq '46009bd31f49d93a92d73cbd0b66131d2b37964a92da7293168d3c3a872d9389' -and $dat -ceq '070df27be57f5bd00c3b80d2c30773047a9c781d6ede7fc75556c2df8cf8cdc2')
}
function InspectStock([string]$inputDir,[bool]$registered){
 Need (![string]::IsNullOrWhiteSpace($inputDir) -and [IO.Path]::IsPathRooted($inputDir)) 'Specify the full path of the installed F1 25 game';$directory=[IO.Path]::GetFullPath($inputDir).TrimEnd('\');NoLinks $directory
 $exePath=Join-Path $directory 'F1_25.exe';$datPath=Join-Path $directory 'game.dat';foreach($f in @($exePath,$datPath)){NoLinks $f;Need ([IO.File]::Exists($f)) 'Missing game file'}
 $v=[Diagnostics.FileVersionInfo]::GetVersionInfo($exePath);$platform=switch -CaseSensitive ($v.OriginalFilename){'F1_2025_win64_steam_master_dx12_clang_unity.exe'{'steam'}'F1_2025_win64_origin_master_dx12_clang_unity.exe'{'ea'}default{throw 'Unknown EA binary product/platform identity'}}
 Need ($v.CompanyName -ceq 'Electronic Arts' -and $v.ProductName -ceq ('F1'+[char]0xae+' 25') -and $v.FileDescription -ceq ('F1'+[char]0xae+' 25 Executable')) 'Unexpected signed product metadata'
 if($registered){Need (RegisteredFolder $directory $platform) 'The selected directory is not a registered Steam/EA app installation on this maintainer machine'}
 RequireEaSignature $exePath;$x=Sha $exePath;$d=Sha $datPath
 $classic=KnownLocalClassic $platform $x $d $registered
 $matches=@($manifest.native_profiles|Where-Object {$_.game_version -ceq '1.27' -and $_.platform -ceq $platform -and ($_.dat_original -ceq $d -or ($registered -and $_.exe_sha256 -ceq $x -and ($_.dat_installed -ceq $d -or $classic)))})
 Need ($matches.Count -eq 1) 'Stock game.dat changed or already translated: do not sign. Restore an official clean copy or review the new layout.'
 $p=$matches[0];$immutable=@{'F1_25.exe'=$x;'game.dat'=$d}
 foreach($f in $p.protected.PSObject.Properties){
  if($f.Name -ceq 'F1_25.exe'){continue};$path=Join-Path $directory $f.Name;NoLinks $path;$h=Sha $path
  Need (@($f.Value) -ccontains $h) ('Protected component requires manual review: '+$f.Name);if($f.Name -ceq 'EAAntiCheat.GameServiceLauncher.exe'){RequireEaSignature $path};$immutable[$f.Name]=$h
 }
 foreach($f in $p.stock_files.PSObject.Properties){$path=Join-Path $directory $f.Name;NoLinks $path;$h=Sha $path;Need ($h -ceq $f.Value) ('Stock resource mismatch: '+$f.Name);$immutable[$f.Name]=$h}
 # Deliberately don't accept player reports, updater DLLs, executable paths in a catalog, or partial hash matches.
 $disposition=if($classic){'KNOWN_LOCAL_FONT'}elseif($p.dat_installed -ceq $d){'KNOWN_LOCALIZED'}else{'STOCK'}
 return [pscustomobject]@{platform=$platform;templateExe=$p.exe_sha256;exe=$x;stockDat=$p.dat_original;installedDat=$p.dat_installed;observedDat=$d;alreadyLocalized=($disposition -ne 'STOCK');disposition=$disposition;directory=$directory;snapshot=$immutable;profile=$p}
}
function ConfirmRoundTrip($proposal,[string]$row){
 $tmpRoot=Join-Path ([IO.Path]::GetFullPath([IO.Path]::GetTempPath())) 'F1RU-Catalog-Validation';NoLinks $tmpRoot;[void][IO.Directory]::CreateDirectory($tmpRoot)
 $job=[IO.Path]::Combine($tmpRoot,('trial-'+[guid]::NewGuid().ToString('N')));Need (![IO.Directory]::Exists($job)) 'Busy validation workspace';[void][IO.Directory]::CreateDirectory($job)
 $game=Join-Path $job 'test-game-review';$localCache=Join-Path $job 'test-cache';$steps=0
 $testKey=New-Object Security.Cryptography.RSACryptoServiceProvider(3072);$testKey.PersistKeyInCsp=$false
 try{
  [void][IO.Directory]::CreateDirectory($game);[void][IO.Directory]::CreateDirectory((Join-Path $job 'updates'))
  foreach($name in $proposal.snapshot.Keys){
   $from=Join-Path $proposal.directory $name;$to=Join-Path $game $name;NoLinks $from;[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to));[IO.File]::Copy($from,$to)
   Need ((Sha $to) -ceq $proposal.snapshot[$name]) 'Input changed during snapshot; reject candidate'
  }
  RequireEaSignature (Join-Path $game 'F1_25.exe')
  foreach($name in @('Engine.ps1','Compatibility.cs')){[IO.File]::Copy((Join-Path $source $name),(Join-Path $job $name))}
  [IO.File]::Copy($manifestFile,(Join-Path $job 'manifest.json'));[void][IO.Directory]::CreateDirectory((Join-Path $job 'payload'))
  foreach($f in $manifest.payload.PSObject.Properties){
   $p=Join-Path $source ('payload/'+$f.Name);$dest=Join-Path $job ('payload/'+$f.Name);[IO.File]::Copy($p,$dest);Need ((Sha $dest) -ceq $f.Value) 'Review payload does not match trusted base'
  }
  # Only the trust anchor and cache root are isolated; the actual engine, cryptographic parser,
  # template, original file bytes, transaction/rollback paths and signing implementation are exercised.
  $cs=[IO.File]::ReadAllText((Join-Path $source 'CatalogFeed.cs'));$keyPattern='const string Modulus="[A-Za-z0-9+/=]+";'
  if($Action -eq 'TestSnapshot'){$keyPattern='const string Modulus="(?:[A-Za-z0-9+/=]+|__CATALOG_RSA_MODULUS__)";'}
  $cachePattern='return MatchAt\(SeedAt\(home\),CacheRoot\(\),Modulus,exe,dat\);'
  Need ([regex]::Matches($cs,$keyPattern).Count -eq 1 -and [regex]::Matches($cs,$cachePattern).Count -eq 1) 'Review harness rejected: catalog code layout changed'
  $testMod=[Convert]::ToBase64String($testKey.ExportParameters($false).Modulus)
  $cs=[regex]::Replace($cs,$keyPattern,('const string Modulus="'+$testMod+'";'));$cs=[regex]::Replace($cs,$cachePattern,('return MatchAt(SeedAt(home),@"'+$localCache.Replace('"','""').Replace('$','$$')+'",Modulus,exe,dat);'))
  [IO.File]::WriteAllText((Join-Path $job 'CatalogFeed.cs'),$cs,(New-Object Text.UTF8Encoding($true)))
  $seedRows=@(TrustedRows);$useAlias=$seedRows -cnotcontains $row;if($useAlias){$seedRows+=@($row)}
  [IO.File]::WriteAllBytes((Join-Path $job 'updates/catalog-seed.signed'),(Signed $testKey 1 $seedRows))
  $ps=[IO.Path]::Combine($env:WINDIR,'System32','WindowsPowerShell','v1.0','powershell.exe')
  foreach($variant in @('russian','original_names')){foreach($verb in @('prepare','install','restore')){
   $logs=@(& $ps -NoProfile -NonInteractive -File (Join-Path $job 'Engine.ps1') -Action $verb -GamePath $game -Translation $variant -TestMode 2>&1)
   Need ($LASTEXITCODE -eq 0 -and ($logs -join "`n") -match ('(?m)^'+$verb.ToUpperInvariant()+' PASS;')) ('Isolated test failed: '+$verb+' '+$variant+' / '+($logs -join ' '))
   if($useAlias){Need ($logs -ccontains ('CATALOG_PROFILE platform='+$proposal.platform+' template=1.27 source=signed')) 'Unreviewed fallback selected instead of exact signed catalog'}
   $want=if($verb -eq 'install'){$proposal.installedDat}else{$proposal.stockDat}
   Need ((Sha (Join-Path $game 'game.dat')) -ceq $want) 'Unexpected game.dat after isolated step'
   foreach($k in $proposal.snapshot.Keys){if($k -cne 'game.dat'){Need ((Sha (Join-Path $game $k)) -ceq $proposal.snapshot[$k]) ('Read-only reference changed: '+$k)}}
   foreach($f in $proposal.profile.install_files){$target=Join-Path $game $f.target
    if($verb -eq 'install'){
     $expect=if($f.payload -eq 'language.lng' -and $variant -eq 'original_names'){$manifest.translation_variants.original_names.sha256}else{$f.sha256}
     Need ((Sha $target) -ceq $expect) 'Incorrect installed translation resource'
    }else{Need (![IO.File]::Exists($target)) 'Added file left behind after restore'}
   }
   $steps++;Write-Output ('ROUNDTRIP_STEP '+$variant+' '+$verb+' PASS')
  }}
  foreach($k in $proposal.snapshot.Keys){$from=Join-Path $proposal.directory $k;NoLinks $from;Need ((Sha $from) -ceq $proposal.snapshot[$k]) 'Maintainer installation changed during review, refusing admission'}
  Write-Output ('ROUNDTRIP_PASS steps='+$steps+' game_writes=0 alias='+$useAlias)
 }finally{
  $testKey.Dispose()
  $resolved=[IO.Path]::GetFullPath($job);Need (([IO.Path]::GetDirectoryName($resolved) -ieq [IO.Path]::GetFullPath($tmpRoot)) -and ([IO.Path]::GetFileName($resolved) -cmatch '^trial-[0-9a-f]{32}$')) 'Refusing unexpected cleanup path'
  NoLinks $resolved
  if([IO.Directory]::Exists($resolved)){Remove-Item -LiteralPath $resolved -Recurse -Force}
 }
}
