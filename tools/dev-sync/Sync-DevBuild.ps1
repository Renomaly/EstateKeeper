<#
.SYNOPSIS
  Keeps a Dalamud dev plugin folder up to date with the newest private EstateKeeper Dev build from GitHub Actions.

.DESCRIPTION
  Runs in the background (started at logon by Install-DevSync.ps1). Every -IntervalSeconds it asks GitHub for the newest
  "EstateKeeperDev" build artifact of the chosen branch ("*" = any branch). When there is a newer one it downloads it,
  checks it is an EstateKeeper Dev build (never the published plugin or the QA build), and copies it into the dev plugin
  folder. Dalamud sees the new DLL and reloads EstateKeeper Dev by itself.

  Reads only: the GitHub token needs nothing but read access to EstateKeeper's Actions. Writes only: the dev plugin
  folder and this tool's own folder in %LOCALAPPDATA%. Works in Windows PowerShell 5.1; nothing to install.

  Stop it with: Stop-ScheduledTask -TaskName 'EstateKeeper Dev sync'   (or Uninstall-DevSync.ps1)
#>
param(
    [switch] $Once,
    [int] $IntervalSeconds = 60
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$Repo = 'Renomaly/EstateKeeper'
$ArtifactName = 'EstateKeeperDev'
$Home_ = Join-Path $env:LOCALAPPDATA 'EstateKeeperDevSync'
$ConfigFile = Join-Path $Home_ 'config.json'
$TokenFile = Join-Path $Home_ 'token.xml'
$StateFile = Join-Path $Home_ 'state.json'
$LogFile = Join-Path $Home_ 'sync.log'
# Only these files are ever copied into the dev plugin folder.
$Allowed = '^(EstateKeeperDev\.dll|EstateKeeperDev\.json|EstateKeeperDev\.deps\.json|EstateKeeper\.Core\.dll|provenance\.json|history[\\/][a-z0-9-]+\.csv\.gz|images[\\/]([a-z0-9-]+[\\/])*[a-z0-9-]+\.png|sounds[\\/][a-z0-9-]+\.wav)$'

function Write-Log([string] $Text) {
    $line = "$((Get-Date).ToString('yyyy-MM-dd HH:mm:ss')) $Text"
    Write-Host $line
    if ((Test-Path $LogFile) -and (Get-Item $LogFile).Length -gt 512KB) { Move-Item -Force $LogFile "$LogFile.old" }
    Add-Content -Path $LogFile -Value $line
}

function Get-Token {
    # DPAPI: the file can only be decrypted by this Windows user on this PC.
    $secure = Import-Clixml $TokenFile
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
}

function Invoke-GitHub([string] $Uri, [string] $OutFile) {
    $headers = @{ Authorization = "Bearer $(Get-Token)"; Accept = 'application/vnd.github+json'; 'X-GitHub-Api-Version' = '2022-11-28'; 'User-Agent' = 'EstateKeeperDevSync' }
    if ($OutFile) { Invoke-WebRequest -UseBasicParsing -Headers $headers -Uri $Uri -OutFile $OutFile | Out-Null; return }
    return Invoke-RestMethod -UseBasicParsing -Headers $headers -Uri $Uri
}

function Sync-Once {
    $config = Get-Content $ConfigFile -Raw | ConvertFrom-Json
    $target = [string] $config.target
    $branch = [string] $config.branch
    if ((Split-Path -Leaf $target) -ne 'EstateKeeperDev') { throw "The dev plugin folder must be named EstateKeeperDev (is '$target')" }

    $list = Invoke-GitHub "https://api.github.com/repos/$Repo/actions/artifacts?name=$ArtifactName&per_page=50"
    $candidates = @($list.artifacts | Where-Object { -not $_.expired -and ($branch -eq '*' -or $_.workflow_run.head_branch -eq $branch) } |
        Sort-Object { [DateTime] $_.created_at } -Descending)
    if ($candidates.Count -eq 0) { return "no build yet for branch '$branch'" }
    $newest = $candidates[0]

    $state = if (Test-Path $StateFile) { Get-Content $StateFile -Raw | ConvertFrom-Json } else { $null }
    if ($state -and $state.artifactId -eq $newest.id -and (Test-Path (Join-Path $target 'EstateKeeperDev.dll'))) { return $null }

    $work = Join-Path $Home_ ('download-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory $work | Out-Null
    try {
        $zip = Join-Path $work 'build.zip'
        Invoke-GitHub $newest.archive_download_url $zip
        $files = Join-Path $work 'files'
        Expand-Archive -Path $zip -DestinationPath $files

        # Refuse anything that isn't an EstateKeeper Dev build.
        $manifest = Get-Content (Join-Path $files 'EstateKeeperDev.json') -Raw | ConvertFrom-Json
        if ($manifest.InternalName -ne 'EstateKeeperDev') { throw "Build's InternalName is '$($manifest.InternalName)', not EstateKeeperDev" }
        $provenance = Get-Content (Join-Path $files 'provenance.json') -Raw | ConvertFrom-Json
        $dllHash = (Get-FileHash -Algorithm SHA256 (Join-Path $files 'EstateKeeperDev.dll')).Hash.ToLowerInvariant()
        if ($dllHash -ne $provenance.dllSha256) { throw "EstateKeeperDev.dll hash $dllHash doesn't match the build record" }
        $all = @(Get-ChildItem -Recurse -File $files | ForEach-Object { $_.FullName.Substring($files.Length + 1) })
        $unexpected = @($all | Where-Object { $_ -notmatch $Allowed })
        if ($unexpected.Count) { throw "Unexpected files in the build: $($unexpected -join ', ')" }

        # Everything else first, the plugin DLL last, so Dalamud reloads once with all the pieces in place.
        New-Item -ItemType Directory -Force $target | Out-Null
        foreach ($relative in @($all | Where-Object { $_ -ne 'EstateKeeperDev.dll' }) + @('EstateKeeperDev.dll')) {
            $to = Join-Path $target $relative
            New-Item -ItemType Directory -Force (Split-Path -Parent $to) | Out-Null
            Copy-Item -Force (Join-Path $files $relative) $to
        }

        [ordered]@{ artifactId = $newest.id; branch = $provenance.branch; commit = $provenance.commit; pullRequest = $provenance.pullRequest; run = $provenance.run; syncedAt = (Get-Date).ToString('o') } |
            ConvertTo-Json | Set-Content $StateFile
        $pr = if ($provenance.pullRequest) { " (PR $($provenance.pullRequest))" } else { '' }
        return "installed $($provenance.branch)$pr at $($provenance.commit.Substring(0, 7)), version $($provenance.version)"
    }
    finally { Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue }
}

if (-not (Test-Path $ConfigFile) -or -not (Test-Path $TokenFile)) { throw 'Not set up yet. Run Install-DevSync.ps1 first.' }
Write-Log 'Dev sync started'
while ($true) {
    try {
        $result = Sync-Once
        if ($result) { Write-Log $result }
    }
    catch { Write-Log "error: $($_.Exception.Message)" }
    if ($Once) { break }
    Start-Sleep -Seconds $IntervalSeconds
}
