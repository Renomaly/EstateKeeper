<#
.SYNOPSIS
  Publishes a packaged plugin to the shared Renomaly/Renomaly-Plugins custom repository.

.DESCRIPTION
  Uploads the zip as a GitHub Release asset on the plugin's own repository (-ReleaseRepo, using
  RELEASE_TOKEN), then updates the plugin's entry in pluginmaster.json on Renomaly-Plugins (using
  GH_TOKEN) so Dalamud sees the new version.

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
    [ValidateSet('stable', 'testing')] [string] $Channel = 'stable',
    # SHA-256 of the zip that passed validation in the Plugin build job. The publish refuses any other bytes.
    [Parameter(Mandatory)] [string] $ExpectedSha256,
    # The commit that was built and validated, recorded on the release.
    [Parameter(Mandatory)] [string] $Commit
)

$ErrorActionPreference = 'Stop'

# Runs a native command and stops the script if it fails.
function Invoke-Checked {
    & $args[0] @($args | Select-Object -Skip 1)
    if ($LASTEXITCODE -ne 0) { throw "$($args[0]) failed with exit code $LASTEXITCODE" }
}

if ($Icon) { $Icon = (Resolve-Path $Icon).Path }
$Zip = (Resolve-Path $Zip).Path

# The exact zip that passed the build checks, and nothing else, may go out.
$zipHash = (Get-FileHash -Algorithm SHA256 $Zip).Hash.ToLowerInvariant()
if ($zipHash -ne $ExpectedSha256.ToLowerInvariant()) { throw "Package hash $zipHash does not match the validated build $ExpectedSha256" }
$plugin = Get-Content $Manifest -Raw | ConvertFrom-Json
# Checked again here, not only in the build job, so this script can't publish a QA, Debug or test package.
& (Join-Path $PSScriptRoot 'Assert-PublicPackage.ps1') -Zip $Zip -InternalName 'EstateKeeper' -ExpectedVersion $plugin.AssemblyVersion
if ($plugin.InternalName -cne 'EstateKeeper') { throw "Refusing to publish '$($plugin.InternalName)'" }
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

# Whether this build is older than what the plugin list already offers on this channel. Builds can finish out of
# order (a slow run, a re-run, a stable release next to a testing build), and an older one must never replace a newer
# listing or the newer build's zip. A testing build is also too old when stable is already newer.
function Test-Superseded($Previous) {
    if (-not $Previous) { return $false }
    $fields = if ($Channel -eq 'testing') { @($Previous.AssemblyVersion, $Previous.TestingAssemblyVersion) } else { @($Previous.AssemblyVersion) }
    $newest = $fields | Where-Object { $_ } | ForEach-Object { [version]$_ } | Sort-Object -Descending | Select-Object -First 1
    if ($newest -and [version]$version -lt $newest) {
        Write-Host "$name $newest is already listed; not publishing older $version to $Channel"
        return $true
    }
    return $false
}

# Checked before anything is uploaded: the testing zip lives in one rolling release, so an older build uploading
# first would swap the zip behind a newer listing.
$work = Join-Path ([IO.Path]::GetTempPath()) 'plugin-repo'
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
Invoke-Checked git clone --quiet --depth 1 "https://x-access-token:$($env:GH_TOKEN)@github.com/$Repo.git" $work
$listing = Join-Path $work 'pluginmaster.json'
if (Test-Path $listing) {
    $current = @(Get-Content $listing -Raw | ConvertFrom-Json) | Where-Object { $_.InternalName -eq $name } | Select-Object -First 1
    if (Test-Superseded $current) { return }
}

# The zip is uploaded before the plugin list points at it, so Dalamud never sees a version it cannot download.
$upload = Join-Path ([IO.Path]::GetTempPath()) $assetName
Copy-Item $Zip $upload -Force

# Dalamud shows an INSTALLED plugin's download count from the manifest inside its zip, not from pluginmaster.json
# (PluginManager keeps the zip's manifest; Renomaly saw no count on 0.1.0.531, 2026-12-17). So the zip's manifest
# carries the count listed now. It's a snapshot: players see the newer number when they next update.
$listedCount = if ($current -and $current.DownloadCount) { [long]$current.DownloadCount } else { 0 }
if ($listedCount -gt 0) {
  # Never stops a publish: without it the installed copy just shows no count.
  try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::Open($upload, 'Update')
    try {
        $inner = $archive.GetEntry("$name.json")
        if ($inner) {
            $reader = New-Object IO.StreamReader($inner.Open())
            $packaged = $reader.ReadToEnd() | ConvertFrom-Json -AsHashtable
            $reader.Dispose()
            $packaged['DownloadCount'] = $listedCount
            $inner.Delete()
            $writer = New-Object IO.StreamWriter($archive.CreateEntry("$name.json").Open())
            $writer.Write(($packaged | ConvertTo-Json -Depth 8))
            $writer.Dispose()
            Write-Host "Packaged manifest download count: $listedCount"
        }
    }
    finally { $archive.Dispose() }
  }
  catch {
    Write-Warning "Couldn't put the download count in the packaged manifest: $_"
    Copy-Item $Zip $upload -Force
  }
}

# The download count is the only change allowed between the validated zip and the one uploaded: every other entry
# must be byte-identical, and the manifest may differ only in DownloadCount.
function Get-ZipEntries([string] $Path) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $result = @{}
        foreach ($entry in $archive.Entries) {
            $stream = $entry.Open()
            $buffer = New-Object IO.MemoryStream
            try { $stream.CopyTo($buffer) } finally { $stream.Dispose() }
            $result[$entry.FullName] = $buffer.ToArray()
        }
        return $result
    }
    finally { $archive.Dispose() }
}
$validated = Get-ZipEntries $Zip
$outgoing = Get-ZipEntries $upload
if ((@($validated.Keys | Sort-Object) -join '|') -ne (@($outgoing.Keys | Sort-Object) -join '|')) { throw 'The upload has different files from the validated package' }
foreach ($key in $validated.Keys) {
    if ($key -eq "$name.json") {
        $a = [Text.Encoding]::UTF8.GetString($validated[$key]) | ConvertFrom-Json -AsHashtable
        $b = [Text.Encoding]::UTF8.GetString($outgoing[$key]) | ConvertFrom-Json -AsHashtable
        $a.Remove('DownloadCount'); $b.Remove('DownloadCount')
        if (($a | ConvertTo-Json -Depth 8 -Compress) -ne ($b | ConvertTo-Json -Depth 8 -Compress)) { throw 'The uploaded manifest differs from the validated one beyond DownloadCount' }
    }
    elseif ([Convert]::ToBase64String($validated[$key]) -ne [Convert]::ToBase64String($outgoing[$key])) {
        throw "$key in the upload differs from the validated package"
    }
}
& (Join-Path $PSScriptRoot 'Assert-PublicPackage.ps1') -Zip $upload -InternalName 'EstateKeeper' -ExpectedVersion $version
$uploadHash = (Get-FileHash -Algorithm SHA256 $upload).Hash.ToLowerInvariant()
$provenance = "Built from commit $Commit. Validated package SHA-256 $zipHash; uploaded zip SHA-256 $uploadHash (differs only in the listed download count)."

# After upload, the asset GitHub serves must be the exact file this script uploaded.
function Assert-UploadedAsset([string] $Tag) {
    $check = Join-Path ([IO.Path]::GetTempPath()) ("published-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory $check | Out-Null
    try {
        Invoke-Checked gh release download $Tag --repo $ReleaseRepo --pattern $assetName --dir $check
        $served = (Get-FileHash -Algorithm SHA256 (Join-Path $check $assetName)).Hash.ToLowerInvariant()
        if ($served -ne $uploadHash) { throw "The published $assetName ($served) is not the uploaded file ($uploadHash)" }
        Write-Host "Published asset verified: $assetName $served"
    }
    finally { Remove-Item -Recurse -Force $check -ErrorAction SilentlyContinue }
}
Use-ReleaseToken {
    if ($Channel -eq 'testing') {
        # One rolling release: move its tag to this build, keep a running count of replaced downloads, swap the zip.
        Invoke-Checked git tag -f testing $Commit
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
        $notes = "The newest $name testing build ($version). Install through the custom plugin repository and turn on testing versions; this release is replaced with every testing publish.`n`n$provenance`n`n<!-- $carriedMarker $carried -->"
        Invoke-Checked gh release edit testing --repo $ReleaseRepo --title "$name testing ($version)" --prerelease --notes $notes
        Invoke-Checked gh release upload testing $upload --repo $ReleaseRepo --clobber
        Assert-UploadedAsset testing
    }
    else {
        gh release view $releaseTag --repo $ReleaseRepo *> $null
        if ($LASTEXITCODE -ne 0) {
            Invoke-Checked gh release create $releaseTag --repo $ReleaseRepo --target $Commit --latest --title "$name $version" --notes "$name $version. Install or update through the custom plugin repository; see the README. What's new is shown in the plugin.`n`n$provenance"
        }
        Invoke-Checked gh release upload $releaseTag $upload --repo $ReleaseRepo --clobber
        Assert-UploadedAsset $releaseTag
    }
}


# 1. pluginmaster.json gets this plugin's entry, replacing the old one and keeping the others.
# The clone made for the version check above is reused; a lost push race below refreshes it.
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

        # Another build may have published a newer version since the check above. Never move the listing backwards.
        if (Test-Superseded $previous) { return }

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
            # Testers get the stable build too, unless a newer testing build is already listed: keep that one.
            if ($previous.TestingAssemblyVersion -and [version]$previous.TestingAssemblyVersion -gt [version]$version) {
                $entry['TestingAssemblyVersion'] = $previous.TestingAssemblyVersion
                $entry['TestingDalamudApiLevel'] = $previous.TestingDalamudApiLevel
                $entry['DownloadLinkTesting'] = $previous.DownloadLinkTesting
            }
            else {
                $entry['TestingAssemblyVersion'] = $version
                $entry['TestingDalamudApiLevel'] = $plugin.DalamudApiLevel
                $entry['DownloadLinkTesting'] = $download
            }
        }
        if ($Icon) { $entry['IconUrl'] = "https://raw.githubusercontent.com/$Repo/main/icons/$tag.png" }
        # Download count (Renomaly, 2026-12-16): all-time stable downloads (testing not counted), so it never resets.
        # A publish keeps the listed number; the Download count workflow recounts it every hour.
        $entry['DownloadCount'] = if ($previous -and $previous.DownloadCount) { [long]$previous.DownloadCount } else { 0 }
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

