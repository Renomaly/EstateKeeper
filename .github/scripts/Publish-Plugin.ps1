<#
.SYNOPSIS
  Publishes a packaged plugin to the shared Renomaly/Renomaly-Plugins custom repository.

.DESCRIPTION
  Uploads the zip as a GitHub Release asset on the plugin's own repository (-ReleaseRepo, using
  RELEASE_TOKEN), then updates the plugin's entry in pluginmaster.json on Renomaly-Plugins (using
  GH_TOKEN) so Dalamud sees the new version and how many times it has been downloaded.

  -Channel stable  : everyone gets the build. Each stable version gets its own release, v<version>.
  -Channel testing : only people who opted in to testing versions get it. One rolling release,
                     "testing", is replaced each time; downloads of the builds it replaced are
                     carried forward in its notes, so the total never goes down.
#>
param(
    [Parameter(Mandatory)] [string] $Zip,
    [Parameter(Mandatory)] [string] $Manifest,
    [string] $Icon,
    [string] $Repo = 'Renomaly/Renomaly-Plugins',
    [Parameter(Mandatory)] [string] $ReleaseRepo,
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
$version = $plugin.AssemblyVersion
$releaseTag = if ($Channel -eq 'testing') { 'testing' } else { "v$version" }
$assetName = "$name.zip"
$download = "https://github.com/$ReleaseRepo/releases/download/$releaseTag/$assetName"
$carriedMarker = 'carried-downloads:'

# Runs a block with the token for the plugin's own repository, where the releases live.
function Use-ReleaseToken([scriptblock] $Block) {
    $saved = $env:GH_TOKEN
    $env:GH_TOKEN = $env:RELEASE_TOKEN
    try { & $Block } finally { $env:GH_TOKEN = $saved }
}

# The zip is uploaded before the plugin list points at it, so Dalamud never sees a version it cannot download.
$upload = Join-Path ([IO.Path]::GetTempPath()) $assetName
Copy-Item $Zip $upload -Force
Use-ReleaseToken {
    if ($Channel -eq 'testing') {
        # One rolling release: move its tag to this build, keep a running count of replaced downloads, swap the zip.
        Invoke-Checked git tag -f testing
        Invoke-Checked git push -f --quiet origin refs/tags/testing
        $carried = 0
        gh release view testing --repo $ReleaseRepo *> $null
        if ($LASTEXITCODE -eq 0) {
            $release = gh api "repos/$ReleaseRepo/releases/tags/testing" | ConvertFrom-Json
            if ($release.body -match "$carriedMarker\s*(\d+)") { $carried = [long]$Matches[1] }
            $carried += ($release.assets | Measure-Object download_count -Sum).Sum
        }
        else {
            Invoke-Checked gh release create testing --repo $ReleaseRepo --prerelease --latest=false --title "$name testing" --notes "rolling"
        }
        $notes = "The newest $name testing build ($version). Install through the custom plugin repository and turn on testing versions; this release is replaced with every build.`n`n<!-- $carriedMarker $carried -->"
        Invoke-Checked gh release edit testing --repo $ReleaseRepo --title "$name testing ($version)" --prerelease --notes $notes
        Invoke-Checked gh release upload testing $upload --repo $ReleaseRepo --clobber
    }
    else {
        gh release view $releaseTag --repo $ReleaseRepo *> $null
        if ($LASTEXITCODE -ne 0) {
            Invoke-Checked gh release create $releaseTag --repo $ReleaseRepo --target $env:GITHUB_SHA --latest --title "$name $version" --notes "$name $version. Install or update through the custom plugin repository; see the README. What's new is shown in the plugin."
        }
        Invoke-Checked gh release upload $releaseTag $upload --repo $ReleaseRepo --clobber
    }
}

# Every download so far: all release zips on the plugin's repository, what the rolling testing release replaced,
# and the zips from before releases moved there (on the plugin list's own repository).
function Get-DownloadCount {
    $fromReleases = Use-ReleaseToken {
        $sum = 0
        $page = 1
        while ($true) {
            $releases = @(gh api "repos/$ReleaseRepo/releases?per_page=100&page=$page" | ConvertFrom-Json)
            foreach ($release in $releases) {
                $sum += [long](($release.assets | Measure-Object download_count -Sum).Sum)
                if ($release.body -match "$carriedMarker\s*(\d+)") { $sum += [long]$Matches[1] }
            }
            if ($releases.Count -lt 100) { break }
            $page++
        }
        $sum
    }
    $legacy = 0
    gh release view $tag --repo $Repo *> $null
    if ($LASTEXITCODE -eq 0) {
        $old = gh api "repos/$Repo/releases/tags/$tag" | ConvertFrom-Json
        $legacy = [long](($old.assets | Measure-Object download_count -Sum).Sum)
    }
    return [long]$fromReleases + $legacy
}
$downloads = Get-DownloadCount
Write-Host "$name has been downloaded $downloads times"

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
        $entry['DownloadCount'] = $downloads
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

