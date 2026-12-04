# This optional integration check runs Engine actions exclusively against a new TEMP copy.
[CmdletBinding()]param([Parameter(Mandatory=$true)][string]$SourceGame,[Parameter(Mandatory=$true)][string]$Output)
$ErrorActionPreference='Stop'
$source=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$real=(Resolve-Path -LiteralPath $SourceGame).Path.TrimEnd('\')
$out=[IO.Path]::GetFullPath($Output)
if($out.StartsWith($real+'\',[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $out)){throw 'Choose a new output outside the game'}
$expected=@{'F1_25.exe'='46009bd31f49d93a92d73cbd0b66131d2b37964a92da7293168d3c3a872d9389';'game.dat'='070df27be57f5bd00c3b80d2c30773047a9c781d6ede7fc75556c2df8cf8cdc2'}
function Digest([string]$p){return (Get-FileHash -Algorithm SHA256 -LiteralPath $p).Hash.ToLowerInvariant()}
function AssertFiles([string]$base){foreach($n in $expected.Keys){if((Digest (Join-Path $base $n)) -cne $expected[$n]){throw ('Not the expected Steam classic pair: '+$n)}}}
AssertFiles $real
$tag=[guid]::NewGuid().ToString('N');$temp=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$working=Join-Path $temp ('f1ru-classic-test-'+$tag);$game=Join-Path $working 'test-game-classic'
if([IO.Directory]::Exists($working) -or $working.StartsWith($real+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe TEMP directory'}
[IO.Directory]::CreateDirectory($game)|Out-Null
try{
 [IO.File]::Copy((Join-Path $source 'manifest.base.json'),(Join-Path $working 'manifest.json'))
 [IO.File]::Copy((Join-Path $source 'Engine.ps1'),(Join-Path $working 'Engine.ps1'))
 foreach($n in $expected.Keys){[IO.File]::Copy((Join-Path $real $n),(Join-Path $game $n))}
 # Deliberately do not install the catalog helper, seed, AC, or localization payload:
 # an exact diagnostic must finish before any of these are needed, for every action.
 $expectedText='ОШИБКА: [CLASSIC_FONT] game.dat соответствует варианту «Классический · v0.28» для Steam 1.27. Для сохранения шрифта менять файлы не требуется.'
 $evidence=New-Object 'System.Collections.Generic.List[object]'
 $ps=Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
 foreach($action in @('prepare','install','restore')){
  $lines=@(& $ps -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $working 'Engine.ps1') -GamePath $game -TestMode -Action $action)
  $code=$LASTEXITCODE
  $want=1;$text=$expectedText
  if($action -eq 'prepare'){$want=0;$text='FONT_CHECK_OK Классический шрифт v0.28 обнаружен. Для сохранения шрифта повторная установка не нужна. Файлы не изменены. Перевод и озвучка не проверялись.'}
  if($code -ne $want -or $lines.Count -ne 2 -or $lines[0] -cne ('LOCAL_STATE classic_font exe_sha256='+$expected['F1_25.exe']+' dat_sha256='+$expected['game.dat']) -or $lines[1] -cne $text){throw ('Unexpected '+$action+' result: '+($lines -join '; '))}
  $evidence.Add(@{name=$action;expectedExit=$want;actualExit=$code;output=$lines})
 }
 $entries=@([IO.Directory]::GetFileSystemEntries($game));if($entries.Count -ne 2){throw 'Engine wrote unexpected files or backup directory'}
 AssertFiles $game;$evidence.Add(@{name='fixture-inventory-and-digests-unchanged';entries=$entries.Count;valid=$true})
 AssertFiles $real;$evidence.Add(@{name='input-files-unchanged';valid=$true})
 $report=@{status='PASS';checks=$evidence.Count;engineSha256=Digest (Join-Path $working 'Engine.ps1');installedGameWrites=0;gameLaunched=$false;networkCallsByCatalog=0;profilesAccepted=0;cases=@($evidence.ToArray())}
 [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($out))|Out-Null
 [IO.File]::WriteAllText($out,($report|ConvertTo-Json -Depth 6),(New-Object Text.UTF8Encoding($false)))
 Write-Output ('CLASSIC_STATE_E2E_PASS checks='+$evidence.Count+' prepare_install_restore=diagnostic_only game_writes=0 fixture_writes_by_engine=0')
}finally{
 if([IO.Path]::GetFullPath($working) -cne (Join-Path $temp ('f1ru-classic-test-'+$tag))){throw 'Invalid cleanup root'}
 foreach($n in $expected.Keys){[IO.File]::Delete((Join-Path $game $n))}
 [IO.Directory]::Delete($game,$false)
 foreach($n in @('Engine.ps1','manifest.json')){[IO.File]::Delete((Join-Path $working $n))}
 [IO.Directory]::Delete($working,$false)
}