<#
.SYNOPSIS
  Removes the EstateKeeper Dev sync task and its stored token. Leaves the dev plugin folder and all plugin data alone.
#>
$ErrorActionPreference = 'Stop'
$TaskName = 'EstateKeeper Dev sync'
$Home_ = Join-Path $env:LOCALAPPDATA 'EstateKeeperDevSync'
if (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue) {
    Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
}
foreach ($file in 'token.xml', 'config.json', 'state.json', 'Sync-DevBuild.ps1') {
    Remove-Item -Force (Join-Path $Home_ $file) -ErrorAction SilentlyContinue
}
Write-Host 'Dev sync removed. Revoke the token at https://github.com/settings/personal-access-tokens if you no longer need it.'
