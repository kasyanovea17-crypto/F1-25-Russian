[CmdletBinding()]
param()
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
$source=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$manage=Join-Path $PSScriptRoot 'Manage-Catalog.ps1'
$ps=Join-Path $env:WINDIR 'System32/WindowsPowerShell/v1.0/powershell.exe'
$base=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Karsvein/F1RU'
$inbox=Join-Path $base 'catalog-preview-v1/inbox.signed'
$head=Join-Path $base 'catalog-authority-v1/head.signed'
if(![IO.File]::Exists($head)){
 # A player machine never initializes an authority or signs hashes. The embedded seed remains sufficient offline.
 Add-Type -Path (Join-Path $source 'CatalogFeed.cs')
 $null=[CatalogFeed]::Refresh($source)
 Write-Output 'PLAYER_ONLY: embedded verified catalog or latest local update is used; no signing authority was created.'
 exit 0
}
# Export first as well as after promotion. This makes delivery recoverable after power loss or a missing game.
& $ps -NoProfile -NonInteractive -File $manage -Action Export -Output $inbox;if($LASTEXITCODE -ne 0){throw 'Could not deliver the verified local catalog. Authority and previous inbox were preserved.'}
. (Join-Path $PSScriptRoot 'Validate-Installation.ps1');LoadAuthorityFinder
$list=@([CatalogAuthorityFolders]::Discover());$approved=0;$held=0;$classic=0
foreach($directory in $list){
 $status=@(& $ps -NoProfile -NonInteractive -File $manage -Action Promote -GamePath $directory -Output $inbox);$code=$LASTEXITCODE;$status|Write-Output
 if($code -ne 0){$held++;continue}
 if(@($status -cmatch '^KNOWN_LOCAL_FONT ').Count){$classic++;Write-Output 'Обнаружен классический шрифт русификатора. Это не обновление игры. Ничего менять не нужно; подписанный список сохранён.';continue}
 $approved++
}
Write-Output ('LOCAL_CATALOG_READY discovered='+$list.Count+' validated='+$approved+' known_local_font='+$classic+' held_for_review='+$held+' game_writes=0 github_calls=0')
if($held -gt 0){exit 2}
exit 0
