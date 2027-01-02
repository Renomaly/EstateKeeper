<#
.SYNOPSIS
  Refuses any plugin zip that is not a production EstateKeeper package. Used by the Plugin build job and again by
  Publish-Plugin.ps1 just before upload, so a package that skipped the build checks still can't be published.

.DESCRIPTION
  Fails (throws) unless all of these hold:
  - the manifest's InternalName is exactly the expected production name (never the QA or Dev build);
  - every file in the zip matches the allowlist of files a production package ships (no PDBs, no test assemblies,
    no QA or sandbox files, nothing unexpected);
  - no file contains a QA, test-endpoint, sandbox or test-framework marker (checked as UTF-16 and UTF-8 text);
  - the plugin DLL was compiled in the Release configuration;
  - with -ExpectedVersion, the manifest and the DLL both carry that version.
#>
param(
    [Parameter(Mandatory)] [string] $Zip,
    [string] $InternalName = 'EstateKeeper',
    [string] $ExpectedVersion
)

$ErrorActionPreference = 'Stop'

# Everything a production package may contain. Anything else fails the check, so a new file type has to be added here
# on purpose.
$allowed = @(
    "^$InternalName\.dll$",
    "^$InternalName\.json$",
    "^$InternalName\.deps\.json$",
    "^$InternalName\.Core\.dll$",
    '^history/[a-z0-9-]+\.csv\.gz$',
    '^images/([a-z0-9-]+/)*[a-z0-9-]+\.png$',
    '^fonts/OFL\.txt$',
    '^sounds/[a-z0-9-]+\.wav$'
)

# QA hooks, test endpoints, sandbox code and development-only dependencies. Production code never mentions these.
$markers = @(
    'EstateKeeper.QA', 'EstateKeeperQA', 'QaMode', 'QaIdentity', 'QaShared', 'QA MODE', 'QA_BUILD',
    'SimulatedHttpHandler', 'SimulatedNetwork', 'IsolationGuard', 'ActionGate', 'X-EstateKeeper-QA', 'QaProbe', 'QaIpc', 'QaCommand', 'QaWindows', 'QaStage', 'QaPointer', 'QaPageReader', 'TestHook', 'GardenWorld', 'GardenRules', 'QaWorld', 'GardenReplay', 'IBedNotes', '.Qa.Replay', '.Record.Taps', '.Qa.Command', '.Qa.Snapshot', '.Qa.ReloadFixtures',
    'EstateKeeperDev', 'DevMode', 'DevDataCopy', 'DevIpc', 'DevRecord', 'GardenTap', 'RealRunLimit', 'real-runs.json', 'TEST_COMMANDS', 'DEV_BUILD', 'PartnerTrips', 'PartnerIpc', 'RelicariumDev',
    'DalamudQA', 'xunit', 'Microsoft.NET.Test.Sdk', 'Microsoft.TestPlatform', 'coverlet', 'NSubstitute'
)

# Markers too short to search a DLL's raw bytes for: three letters turn up by chance in compiled code (PR 53: IL bytes
# 4D 6F 71 read as "Moq"). They are searched in manifests as text, and in DLLs as referenced assembly names.
$shortMarkers = @('Moq')

# Test and development libraries a production DLL must never reference.
$testAssemblies = @('Moq', 'NSubstitute', 'xunit', 'xunit.assert', 'xunit.core', 'xunit.abstractions', 'Microsoft.TestPlatform', 'coverlet', 'DalamudQA')

$problems = [System.Collections.Generic.List[string]]::new()
$work = Join-Path ([IO.Path]::GetTempPath()) ("package-check-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path $Zip).Path, $work)
    $files = @(Get-ChildItem -Recurse -File $work)
    if ($InternalName -cne 'EstateKeeper') { $problems.Add("'$InternalName' is not the production plugin; only EstateKeeper is ever published") }

    foreach ($file in $files) {
        $relative = $file.FullName.Substring($work.Length + 1).Replace('\', '/')
        if (-not ($allowed | Where-Object { $relative -cmatch $_ })) { $problems.Add("unexpected file in package: $relative") }
        # Only uncompressed code and manifests are searched; compressed data (history/*.gz) and media could match a
        # short marker by chance.
        if ($file.Extension -notin '.dll', '.json') { continue }
        # Ordinal search (culture-aware matching skips control characters and joins separate literals). UTF-16 text
        # is checked at both byte alignments.
        $bytes = [IO.File]::ReadAllBytes($file.FullName)
        $texts = @([Text.Encoding]::UTF8.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes))
        if ($bytes.Length -gt 1) { $texts += [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1) }
        foreach ($text in $texts) {
            foreach ($marker in $markers + $(if ($file.Extension -eq '.json') { $shortMarkers } else { @() })) {
                if ($text.Contains($marker, [StringComparison]::Ordinal)) { $problems.Add("$relative contains '$marker'") }
            }
        }

        if ($file.Extension -eq '.dll') {
            $refStream = [IO.File]::OpenRead($file.FullName)
            try {
                $refReader = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader([Reflection.PortableExecutable.PEReader]::new($refStream))
                foreach ($handle in $refReader.AssemblyReferences) {
                    $name = $refReader.GetString($refReader.GetAssemblyReference($handle).Name)
                    if ($testAssemblies | Where-Object { $name -ceq $_ -or $name.StartsWith("$_.", [StringComparison]::Ordinal) }) { $problems.Add("$relative references '$name'") }
                }
            }
            finally { $refStream.Dispose() }
        }
    }

    $manifestPath = Join-Path $work "$InternalName.json"
    $dllPath = Join-Path $work "$InternalName.dll"
    if (-not (Test-Path $manifestPath)) { $problems.Add("no $InternalName.json in package") }
    if (-not (Test-Path $dllPath)) { $problems.Add("no $InternalName.dll in package") }
    if ((Test-Path $manifestPath) -and (Test-Path $dllPath)) {
        $manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
        if ($manifest.InternalName -cne $InternalName) { $problems.Add("manifest InternalName is '$($manifest.InternalName)', expected '$InternalName'") }
        if ($ExpectedVersion -and $manifest.AssemblyVersion -ne $ExpectedVersion) { $problems.Add("manifest version is '$($manifest.AssemblyVersion)', expected '$ExpectedVersion'") }

        # Reads the DLL's metadata without loading it: its assembly name and [AssemblyConfiguration].
        $stream = [IO.File]::OpenRead($dllPath)
        try {
            $pe = [Reflection.PortableExecutable.PEReader]::new($stream)
            $md = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            $definition = $md.GetAssemblyDefinition()
            $assemblyName = $md.GetString($definition.Name)
            if ($assemblyName -cne $InternalName) { $problems.Add("DLL assembly name is '$assemblyName', expected '$InternalName'") }
            if ($ExpectedVersion -and $definition.Version.ToString() -ne $ExpectedVersion) { $problems.Add("DLL version is '$($definition.Version)', expected '$ExpectedVersion'") }
            $configuration = $null
            foreach ($handle in $definition.GetCustomAttributes()) {
                $attribute = $md.GetCustomAttribute($handle)
                if ($attribute.Constructor.Kind -ne [Reflection.Metadata.HandleKind]::MemberReference) { continue }
                $member = $md.GetMemberReference([Reflection.Metadata.MemberReferenceHandle]$attribute.Constructor)
                if ($member.Parent.Kind -ne [Reflection.Metadata.HandleKind]::TypeReference) { continue }
                $type = $md.GetTypeReference([Reflection.Metadata.TypeReferenceHandle]$member.Parent)
                if ($md.GetString($type.Name) -ne 'AssemblyConfigurationAttribute') { continue }
                $blob = $md.GetBlobReader($attribute.Value)
                if ($blob.ReadUInt16() -eq 1) { $configuration = $blob.ReadSerializedString() }
            }
            if ($configuration -cne 'Release') { $problems.Add("DLL was built in configuration '$configuration', expected 'Release'") }
        }
        finally { $stream.Dispose() }
    }

    if ($problems.Count) {
        $problems | Sort-Object -Unique | ForEach-Object { Write-Host "::error::$_" }
        throw "$Zip is not a publishable production package"
    }
    Write-Host "Production package OK: $InternalName, $($files.Count) files, configuration Release"
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
