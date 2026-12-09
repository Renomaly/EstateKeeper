<#
.SYNOPSIS
  Publishes a packaged plugin to the shared Renomaly/Renomaly-Plugins custom repository.

.DESCRIPTION
  Uploads the zip to the plugin's own release on Renomaly-Plugins (tag = lowercase
  plugin name), then updates the plugin's entry in pluginmaster.json so Dalamud sees
  the new version. Needs GH_TOKEN with Contents: read and write on Renomaly-Plugins.

  -Channel stable  : everyone gets the build (latest.zip).
  -Channel testing : only people who opted in to testing versions get it (testing.zip);
                     the stable version stays as it was.
#>
param(
    [Parameter(Mandatory)] [string] $Zip,
    [Parameter(Mandatory)] [string] $Manifest,
    [string] $Icon,
    [string] $Repo = 'Renomaly/Renomaly-Plugins',
    [ValidateSet('stable', 'testing')] [string] $Channel = 'stable'
)

$ErrorActionPreference = 'Stop'

# Runs a native command and stops the script if it fails.
function Invoke-Checked {
    & $args[0] @($args | Select-Object -Skip 1)
    if ($LASTEXITCODE -ne 0) { throw "$($args[0]) failed with exit code $LASTEXITCODE" }
}

if ($Icon) { $Icon = (Resolve-Path $Icon).Path }
$plugin = Get-Content $Manifest -Raw | ConvertFrom-Json
$name = $plugin.InternalName
$tag = $name.ToLowerInvariant()
$assetName = if ($Channel -eq 'testing') { 'testing.zip' } else { 'latest.zip' }
$download = "https://github.com/$Repo/releases/download/$tag/$assetName"
$version = $plugin.AssemblyVersion

# The zip is uploaded before the plugin list points at it, so Dalamud never sees a version
# it cannot download. A brand-new, empty repository cannot hold a release yet; then the
# upload waits until after the first commit.
$upload = Join-Path ([IO.Path]::GetTempPath()) $assetName
Copy-Item $Zip $upload -Force
function Publish-Zip {
    gh release view $tag --repo $Repo *> $null
    if ($LASTEXITCODE -ne 0) {
        Invoke-Checked gh release create $tag --repo $Repo --title $name --latest=false --notes "Latest $name builds. Install through the custom plugin repository; see the README."
    }
    Invoke-Checked gh release upload $tag $upload --repo $Repo --clobber
}
$uploaded = $false
gh api "repos/$Repo/commits?per_page=1" *> $null
if ($LASTEXITCODE -eq 0) { Publish-Zip; $uploaded = $true }

# 1. pluginmaster.json gets this plugin's entry, replacing the old one and keeping the others.
$work = Join-Path ([IO.Path]::GetTempPath()) 'plugin-repo'
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
Invoke-Checked git clone --quiet --depth 1 "https://x-access-token:$($env:GH_TOKEN)@github.com/$Repo.git" $work
Push-Location $work
try {
    git config user.name 'Renomaly'
    git config user.email '216412033+Renomaly@users.noreply.github.com'

    for ($attempt = 1; $attempt -le 3; $attempt++) {
        if ($Icon) {
            New-Item -ItemType Directory -Force icons | Out-Null
            Copy-Item $Icon "icons/$tag.png" -Force
            Invoke-Checked git add "icons/$tag.png"
        }

        # A freshly created repository may not have a plugin list yet.
        $existing = if (Test-Path pluginmaster.json) { @(Get-Content pluginmaster.json -Raw | ConvertFrom-Json) } else { @() }
        $entries = $existing | Where-Object { $_.InternalName -ne $name }
        $previous = $existing | Where-Object { $_.InternalName -eq $name } | Select-Object -First 1
        if ($Channel -eq 'testing' -and -not $previous) { throw "Publish a stable version of $name before a testing one." }

        # Another build may have published a newer version meanwhile (say a stable release next to this testing build).
        # Never move the listing backwards.
        $listed = @($previous.AssemblyVersion, $previous.TestingAssemblyVersion) | Where-Object { $_ } | ForEach-Object { [version]$_ }
        $newest = $listed | Sort-Object -Descending | Select-Object -First 1
        if ($newest -and [version]$version -lt $newest) {
            Write-Host "$name $newest is already listed; not publishing older $version to $Channel"
            return
        }

        $entry = [ordered]@{}
        if ($Channel -eq 'testing') {
            # Keep the stable listing as it is and add the testing build next to it.
            foreach ($property in $previous.PSObject.Properties) { $entry[$property.Name] = $property.Value }
            $entry['TestingAssemblyVersion'] = $version
            $entry['TestingDalamudApiLevel'] = $plugin.DalamudApiLevel
            $entry['DownloadLinkTesting'] = $download
        }
        else {
            foreach ($property in $plugin.PSObject.Properties) { $entry[$property.Name] = $property.Value }
            $entry['IsHide'] = $false
            $entry['IsTestingExclusive'] = $false
            $entry['DownloadLinkInstall'] = $download
            $entry['DownloadLinkUpdate'] = $download
            # The stable build is now the newest, so testers get it too.
            $entry['TestingAssemblyVersion'] = $version
            $entry['TestingDalamudApiLevel'] = $plugin.DalamudApiLevel
            $entry['DownloadLinkTesting'] = $download
        }
        if ($Icon) { $entry['IconUrl'] = "https://raw.githubusercontent.com/$Repo/main/icons/$tag.png" }
        $entry['LastUpdate'] = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()

        $all = @($entries) + [pscustomobject]$entry | Sort-Object InternalName
        ConvertTo-Json -InputObject @($all) -Depth 8 | Set-Content pluginmaster.json -Encoding utf8NoBOM

        Invoke-Checked git add pluginmaster.json
        git diff --cached --quiet
        if ($LASTEXITCODE -eq 0) {
            Write-Host 'pluginmaster.json already up to date'
        }
        else {
            Invoke-Checked git commit --quiet -m "Update $name to $version ($Channel)"
            git push --quiet origin HEAD
            if ($LASTEXITCODE -ne 0) {
                # Lost a race with another publish: start again from what is there now.
                if ($attempt -ge 3) { throw "git push failed after $attempt attempts" }
                Invoke-Checked git fetch --quiet --depth 1 origin main
                Invoke-Checked git reset --quiet --hard origin/main
                continue
            }

            Write-Host "Published $name $version to $Channel"
        }

        break
    }
}
finally {
    Pop-Location
}

if (-not $uploaded) { Publish-Zip }
