[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Source,[Parameter(Mandatory=$true)][string]$Output)
$ErrorActionPreference='Stop'
$Source=[IO.Path]::GetFullPath($Source);$Output=[IO.Path]::GetFullPath($Output)
if([IO.Directory]::Exists($Output)){throw 'Preserve prior evidence.'}
[void][IO.Directory]::CreateDirectory($Output)
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $Output 'voice-journal-tests.exe'
$sources=@(Get-Content -LiteralPath (Join-Path $Source '.release/package-v0.33.txt') | Where-Object {$_ -match '^[A-Za-z][A-Za-z0-9_]*\.cs$'} | ForEach-Object { Join-Path $Source $_ })
& $csc /nologo /utf8output /target:exe /main:VoiceJournalTests /platform:x64 /warn:4 /warnaserror+ /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ('/out:'+$exe) @sources ('/resource:'+(Join-Path $Source 'assets/ink/engineer-radio.png')+',F1RU.EngineerRadio.png') (Join-Path $PSScriptRoot 'voice_journal_tests.cs')
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
& $exe $Source (Join-Path $Output 'fixtures')
exit $LASTEXITCODE
