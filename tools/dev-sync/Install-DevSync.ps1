<#
.SYNOPSIS
  Sets up the EstateKeeper Dev channel on this PC: a background task that keeps a Dalamud dev plugin folder up to date
  with the newest private Dev build. Run it again with -Branch to follow another branch (the token is kept).

.DESCRIPTION
  1. Asks once for a GitHub fine-grained token with read-only access to Renomaly/EstateKeeper's Actions, checks it works,
     and stores it encrypted for this Windows user (DPAPI). Nothing else is stored.
  2. Copies the sync script to %LOCALAPPDATA%\EstateKeeperDevSync and registers a scheduled task that starts it hidden
     at logon, for this user only, without admin rights.
  3. Runs one sync now and tells you the DLL path to add in Dalamud (once).
#>
param(
    # Branch to follow. '*' follows the newest Dev build from any branch or PR.
    [string] $Branch = '*',
    # The Dalamud dev plugin folder. Must be named EstateKeeperDev.
    [string] $Target = (Join-Path $env:USERPROFILE 'source\repos\EstateKeeperDev'),
    # Ask for a new token even if one is stored.
    [switch] $NewToken
)

$ErrorActionPreference = 'Stop'
$TaskName = 'EstateKeeper Dev sync'
$Home_ = Join-Path $env:LOCALAPPDATA 'EstateKeeperDevSync'
$TokenFile = Join-Path $Home_ 'token.xml'
if ((Split-Path -Leaf $Target) -ne 'EstateKeeperDev') { throw 'The dev plugin folder must be named EstateKeeperDev.' }
New-Item -ItemType Directory -Force $Home_ | Out-Null

if ($NewToken -or -not (Test-Path $TokenFile)) {
    Write-Host 'Create a fine-grained token at https://github.com/settings/personal-access-tokens/new'
    Write-Host '  Repository access: Only select repositories -> Renomaly/EstateKeeper'
    Write-Host '  Permissions: Actions -> Read-only (nothing else). Pick an expiry you are happy with.'
    $secure = Read-Host -AsSecureString 'Paste the token (it is not shown)'
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
    $headers = @{ Authorization = "Bearer $plain"; Accept = 'application/vnd.github+json'; 'User-Agent' = 'EstateKeeperDevSync' }
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $null = Invoke-RestMethod -UseBasicParsing -Headers $headers -Uri 'https://api.github.com/repos/Renomaly/EstateKeeper/actions/artifacts?per_page=1'
    $plain = $null
    $secure | Export-Clixml $TokenFile
    Write-Host 'Token works and is stored encrypted for your Windows user.'
}

[ordered]@{ branch = $Branch; target = $Target } | ConvertTo-Json | Set-Content (Join-Path $Home_ 'config.json')
Copy-Item -Force (Join-Path $PSScriptRoot 'Sync-DevBuild.ps1') (Join-Path $Home_ 'Sync-DevBuild.ps1')
New-Item -ItemType Directory -Force $Target | Out-Null

$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$(Join-Path $Home_ 'Sync-DevBuild.ps1')`""
$trigger = New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME"
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Settings $settings -Description 'Keeps the EstateKeeper Dev plugin folder up to date with the newest private Dev build.' -Force | Out-Null
Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
Start-ScheduledTask -TaskName $TaskName

Write-Host ''
Write-Host "Following branch: $Branch"
Write-Host "Dev plugin folder: $Target"
Write-Host 'One-time Dalamud step: /xlsettings -> Experimental -> Dev Plugin Locations, add'
Write-Host "  $(Join-Path $Target 'EstateKeeperDev.dll')"
Write-Host 'then in /xlplugins -> Dev Tools, enable EstateKeeper Dev and turn on automatic reloading.'
Write-Host "Log: $(Join-Path $Home_ 'sync.log')"
