[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $ZipPath,
    [Parameter(Mandatory)][string] $SymbolsPath,
    [Parameter(Mandatory)][string] $HelperSymbolsPath,
    [string] $ExpectedCommit
)

$ErrorActionPreference = 'Stop'
$packageName = Split-Path -Leaf $ZipPath
$checksum = (Get-Content -LiteralPath "$ZipPath.sha256" -Raw).Trim() -split '\s+', 2
if ($checksum.Count -ne 2 -or $checksum[0] -notmatch '^[0-9a-f]{64}$' -or
    $checksum[1] -cne $packageName -or (Get-FileHash -LiteralPath $ZipPath).Hash -ne $checksum[0]) {
    throw 'The packaged ZIP and SHA-256 receipt do not agree.'
}
if ($ExpectedCommit -and $ExpectedCommit -cnotmatch '^[0-9a-f]{40}$') {
    throw 'Expected a full Git commit for release verification.'
}

function Open-PackageEntry($Archive, [string] $Name) {
    $entry = $Archive.GetEntry($Name)
    if ($null -eq $entry -or $entry.Length -le 0 -or $entry.Length -gt 128MB) {
        throw "Missing or invalid package evidence: $Name"
    }
    $copy = [IO.MemoryStream]::new()
    $inputStream = $entry.Open()
    try { $inputStream.CopyTo($copy) }
    catch { $copy.Dispose(); throw }
    finally { $inputStream.Dispose() }
    $copy.Position = 0
    return $copy
}

function Assert-SymbolMatches($Package, $SymbolArchive, [string] $ModulePath, [string] $SymbolName, [bool] $CheckCommit) {
    $module = Open-PackageEntry $Package $ModulePath
    try {
        if ($CheckCommit -and $ExpectedCommit) {
            # AssemblyMetadataAttribute's serialized blob contains two UTF-8 strings and zero named arguments.
            [byte[]] $stamp = @(1, 0, 12) + [Text.Encoding]::ASCII.GetBytes('SourceCommit') +
                @(40) + [Text.Encoding]::ASCII.GetBytes($ExpectedCommit) + @(0, 0)
            if (![Convert]::ToHexString($module.ToArray()).Contains([Convert]::ToHexString($stamp))) {
                throw "SourceCommit does not match the checked-out commit: $ModulePath"
            }
        }
        $pe = [Reflection.PortableExecutable.PEReader]::new($module)
        try {
            $codeView = @($pe.ReadDebugDirectory() | Where-Object Type -eq CodeView)
            if ($codeView.Count -ne 1) { throw "Expected one CodeView record: $ModulePath" }
            $debug = $pe.ReadCodeViewDebugDirectoryData($codeView[0])
            $symbol = Open-PackageEntry $SymbolArchive $SymbolName
            try {
                $provider = [Reflection.Metadata.MetadataReaderProvider]::FromPortablePdbStream($symbol)
                try {
                    $pdbId = [Reflection.Metadata.BlobContentId]::new($provider.GetMetadataReader().DebugMetadataHeader.Id)
                    if ($pdbId.Guid -ne $debug.Guid -or $pdbId.Stamp -ne [uint32](([long]$codeView[0].Stamp) -band 0xffffffffL)) {
                        throw "Portable PDB does not match the binary: $ModulePath"
                    }
                } finally { $provider.Dispose() }
            } finally { $symbol.Dispose() }
        } finally { $pe.Dispose() }
    } finally { $module.Dispose() }
}

$package = [IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($ZipPath))
try {
    $mainSymbols = [IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($SymbolsPath))
    try {
        $helpers = [IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($HelperSymbolsPath))
        try {
            if (@($package.Entries | Group-Object FullName | Where-Object Count -gt 1).Count) {
                throw 'The packaged ZIP contains duplicate paths.'
            }
            foreach ($folder in @('', 'updater/', 'native-host/')) {
                foreach ($runtimeFile in @('coreclr.dll', 'hostfxr.dll', 'hostpolicy.dll')) {
                    $runtime = $package.GetEntry($folder + $runtimeFile)
                    if ($null -eq $runtime -or $runtime.Length -eq 0) {
                        throw "Missing bundled runtime component: $folder$runtimeFile"
                    }
                }
            }
            if (@(Compare-Object @('ModernTubeDownloader.Updater.pdb', 'ModernTubeDownloader.NativeHost.pdb') @($helpers.Entries.FullName)).Count) {
                throw 'The helper symbols archive must contain the Updater and NativeHost PDBs.'
            }
            Assert-SymbolMatches $package $mainSymbols 'ModernTubeDownloader.dll' 'ModernTubeDownloader.pdb' $true
            Assert-SymbolMatches $package $mainSymbols 'ModernTubeDownloader.Core.dll' 'ModernTubeDownloader.Core.pdb' $true
            Assert-SymbolMatches $package $mainSymbols 'ModernTubeDownloader.Authentication.dll' 'ModernTubeDownloader.Authentication.pdb' $false
            Assert-SymbolMatches $package $helpers 'updater/ModernTubeDownloader.Updater.dll' 'ModernTubeDownloader.Updater.pdb' $true
            Assert-SymbolMatches $package $helpers 'native-host/ModernTubeDownloader.NativeHost.dll' 'ModernTubeDownloader.NativeHost.pdb' $false
        } finally { $helpers.Dispose() }
    } finally { $mainSymbols.Dispose() }
} finally { $package.Dispose() }

Write-Output 'Release evidence PASS: ZIP SHA-256 and four portable PDB identities verified.'
