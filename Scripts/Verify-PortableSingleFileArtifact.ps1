#Requires -Version 5.1
param(
    [Parameter(Mandatory)] [string] $PublishDirectory,
    [Parameter(Mandatory)] [string] $ExecutablePath,
    [Parameter(Mandatory)] [ValidateSet('win-x86', 'win-x64', 'win-arm64')] [string] $RuntimeIdentifier,
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [ValidateSet('self-contained', 'framework-dependent')] [string] $DistributionMode,
    [string] $UnbundledInputDirectory,
    [string] $ProbeHostInputRoot,
    [string] $FinalAssetPath,
    [string] $InventoryPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$manifestPath = Join-Path $repoRoot '.config\dotnet-tools.json'
& dotnet tool restore --tool-manifest $manifestPath | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Could not restore pinned ILSpy bundle inspection tool.' }

function Invoke-ILSpy {
    param([Parameter(Mandatory)] [string[]] $ToolArguments)
    $dotnet = (Get-Command dotnet -ErrorAction Stop).Source
    $quote = { param([string] $value) '"' + $value.Replace('"', '\\"') + '"' }
    $arguments = @('tool', 'run', 'ilspycmd') + $ToolArguments
    $processInfo = [Diagnostics.ProcessStartInfo]::new()
    $processInfo.FileName = $dotnet
    $processInfo.Arguments = (($arguments | ForEach-Object { & $quote ([string] $_) }) -join ' ')
    $processInfo.UseShellExecute = $false
    $processInfo.RedirectStandardOutput = $true
    $processInfo.RedirectStandardError = $true
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $processInfo
    [void] $process.Start()
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $process.WaitForExit()
    return [pscustomobject]@{ ExitCode = $process.ExitCode; Output = ($stdout.GetAwaiter().GetResult() + "`n" + $stderr.GetAwaiter().GetResult()) }
}

$publishRoot = (Resolve-Path -LiteralPath $PublishDirectory).Path
$exePath = (Resolve-Path -LiteralPath $ExecutablePath).Path
$files = @(Get-ChildItem -LiteralPath $publishRoot -File -Recurse -Force)
if ($files.Count -ne 1 -or $files[0].FullName -ine $exePath -or [IO.Path]::GetExtension($exePath) -ine '.exe') {
    throw "Portable publish directory must contain exactly the expected EXE. Found: $($files.FullName -join ', ')"
}

$bytes = [IO.File]::ReadAllBytes($exePath)
if ($bytes.Length -lt 256 -or [BitConverter]::ToUInt16($bytes, 0) -ne 0x5a4d) { throw 'Portable output is not a PE executable.' }
$peOffset = [BitConverter]::ToInt32($bytes, 0x3c)
if ($peOffset -lt 64 -or $peOffset + 6 -gt $bytes.Length -or [BitConverter]::ToUInt32($bytes, $peOffset) -ne 0x00004550) { throw 'Portable output has an invalid PE header.' }
$machine = [BitConverter]::ToUInt16($bytes, $peOffset + 4)
$expectedMachine = switch ($RuntimeIdentifier) { 'win-x86' { 0x014c } 'win-x64' { 0x8664 } 'win-arm64' { 0xaa64 } }
if ($machine -ne $expectedMachine) { throw ("PE architecture mismatch for {0}: expected 0x{1:X4}, found 0x{2:X4}." -f $RuntimeIdentifier, $expectedMachine, $machine) }

$versionInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo($exePath)
if ($versionInfo.ProductVersion -notlike "$Version*") { throw "Product version '$($versionInfo.ProductVersion)' does not match '$Version'." }

if (-not ('PortableBundleManifestReader' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PortableBundleManifestReader {
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string fileName, IntPtr file, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SizeofResource(IntPtr module, IntPtr resource);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LoadResource(IntPtr module, IntPtr resource);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LockResource(IntPtr resource);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeLibrary(IntPtr module);
    public static byte[] Read(string path) {
        IntPtr module = LoadLibraryEx(path, IntPtr.Zero, 0x00000002);
        if (module == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try {
            IntPtr resource = FindResource(module, new IntPtr(1), new IntPtr(24));
            if (resource == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "RT_MANIFEST resource ID 1 missing");
            uint size = SizeofResource(module, resource);
            IntPtr loaded = LoadResource(module, resource);
            IntPtr data = LockResource(loaded);
            if (size == 0 || data == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            byte[] bytes = new byte[size];
            Marshal.Copy(data, bytes, 0, bytes.Length);
            return bytes;
        } finally { FreeLibrary(module); }
    }
}
'@
}
$manifestBytes = [PortableBundleManifestReader]::Read($exePath)
$manifestXml = [xml] ([Text.Encoding]::UTF8.GetString($manifestBytes).Trim([char]0))
$requestedExecutionLevel = $manifestXml.SelectSingleNode("//*[local-name()='requestedExecutionLevel']")
if ($null -eq $requestedExecutionLevel -or $requestedExecutionLevel.GetAttribute('level') -cne 'requireAdministrator' -or $requestedExecutionLevel.GetAttribute('uiAccess') -cne 'false') {
    throw 'Portable EXE manifest must request requireAdministrator with uiAccess=false.'
}

$verifierProject = Join-Path $repoRoot 'Scripts\PortableArtifactVerifier\PortableArtifactVerifier.csproj'
$verifierOutput = Join-Path $repoRoot 'artifacts\tools\PortableArtifactVerifier'
$verifierDll = Join-Path $verifierOutput 'PortableArtifactVerifier.dll'
if (-not (Test-Path -LiteralPath $verifierProject -PathType Leaf)) { throw "Portable artifact verifier project is missing: $verifierProject" }
$projectTime = (Get-Item -LiteralPath $verifierProject).LastWriteTimeUtc
$sourceTime = (Get-ChildItem -LiteralPath (Split-Path -Parent $verifierProject) -Filter '*.cs' -File | Measure-Object -Property LastWriteTimeUtc -Maximum).Maximum
if (-not (Test-Path -LiteralPath $verifierDll) -or $sourceTime -gt (Get-Item -LiteralPath $verifierDll).LastWriteTimeUtc -or $projectTime -gt (Get-Item -LiteralPath $verifierDll).LastWriteTimeUtc) {
    New-Item -ItemType Directory -Path $verifierOutput -Force | Out-Null
    & dotnet build $verifierProject -c Release -o $verifierOutput --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Could not build the Portable bundle inventory verifier.' }
}
$verifierArguments = @(
    $verifierDll, 'inspect', '--exe', $exePath, '--publish-dir', $publishRoot,
    '--rid', $RuntimeIdentifier, '--mode', $DistributionMode, '--version', $Version
)
if (-not [string]::IsNullOrWhiteSpace($UnbundledInputDirectory)) { $verifierArguments += @('--inputs-dir', (Resolve-Path -LiteralPath $UnbundledInputDirectory).Path) }
if (-not [string]::IsNullOrWhiteSpace($ProbeHostInputRoot)) { $verifierArguments += @('--probehost-input-root', (Resolve-Path -LiteralPath $ProbeHostInputRoot).Path) }
if (-not [string]::IsNullOrWhiteSpace($FinalAssetPath)) { $verifierArguments += @('--final-asset', (Resolve-Path -LiteralPath $FinalAssetPath).Path) }
$inventoryJson = & dotnet @verifierArguments
if ($LASTEXITCODE -ne 0) { throw "Portable bundle inventory verification failed: $inventoryJson" }
if (-not [string]::IsNullOrWhiteSpace($InventoryPath)) {
    $inventoryDirectory = Split-Path -Parent $InventoryPath
    New-Item -ItemType Directory -Path $inventoryDirectory -Force | Out-Null
    $inventoryJson | Set-Content -LiteralPath $InventoryPath -Encoding UTF8
}

$bundleResult = Invoke-ILSpy -ToolArguments @($exePath)
$bundleExitCode = $bundleResult.ExitCode
$bundleText = $bundleResult.Output
if ($bundleExitCode -notin @(0, 64) -or $bundleText -notmatch 'Single-file bundle' -or $bundleText -notmatch 'Managed entries') {
    throw "ILSpy did not recognize a single-file bundle (exit $bundleExitCode):`n$bundleText"
}
$managedText = $bundleText.Substring($bundleText.IndexOf('Managed entries', [StringComparison]::Ordinal))
$managedEntries = @([regex]::Matches($managedText, '(?m)^\s+([^\r\n]+?\.dll)\s*$') | ForEach-Object { $_.Groups[1].Value.Trim() })
foreach ($required in @('ContextMenuMgr.Contracts.dll', 'ContextMenuMgr.Core.dll')) {
    if ($managedEntries -notcontains $required) { throw "Bundle is missing required managed entry '$required'." }
}
foreach ($satellite in @($managedEntries | Where-Object { $_ -match '\.resources\.dll$' })) {
    if ($satellite -notmatch '^(en|en-US|zh|zh-CN|zh-TW|zh-Hans|zh-Hant)/') {
        throw "Portable bundle contains unsupported satellite resource '$satellite'."
    }
}
foreach ($forbidden in @('ContextMenuManagerPlus.Service.dll', 'ContextMenuManagerPlus.TrayHost.dll')) {
    if ($managedEntries -contains $forbidden) { throw "Portable bundle contains forbidden entry '$forbidden'." }
}
if ($managedEntries | Where-Object { $_ -match '\.pdb$' }) { throw 'Portable bundle contains PDB entries.' }
if ($DistributionMode -eq 'self-contained') {
    foreach ($runtimeEntry in @('System.Private.CoreLib.dll', 'PresentationFramework.dll')) {
        if ($managedEntries -notcontains $runtimeEntry) { throw "SC bundle is missing runtime entry '$runtimeEntry'." }
    }
}
else {
    foreach ($runtimeEntry in @('System.Private.CoreLib.dll', 'PresentationFramework.dll')) {
        if ($managedEntries -contains $runtimeEntry) { throw "FD bundle unexpectedly carries shared runtime entry '$runtimeEntry'." }
    }
}

$resourceResult = Invoke-ILSpy -ToolArguments @('--list-resources', '--bundle-entry', 'ContextMenuManagerPlus.Portable.dll', $exePath)
if ($resourceResult.ExitCode -ne 0) { throw "ILSpy could not list Portable resources:`n$($resourceResult.Output)" }
$resourceText = $resourceResult.Output
$expectedProbeHosts = switch ($RuntimeIdentifier) { 'win-x86' { @('x86') } 'win-x64' { @('x86', 'x64') } 'win-arm64' { @('x86', 'x64', 'arm64') } }
foreach ($arch in $expectedProbeHosts) {
    if ($resourceText -notmatch "ProbeHost\.$arch\.exe") { throw "Bundle is missing ProbeHost $arch resource." }
}
foreach ($required in @('ContextMenuMgr.Frontend.Resources.Strings.resources', 'EnhanceMenusDic.xml', 'DetailedEditDic.xml', 'Notices.GPL-3.0-only.txt', 'Notices.nlohmann-json-LICENSE.MIT')) {
    if ($resourceText -notmatch [regex]::Escape($required)) { throw "Bundle is missing embedded resource '$required'." }
}
$coreResources = Invoke-ILSpy -ToolArguments @('--list-resources', '--bundle-entry', 'ContextMenuMgr.Core.dll', $exePath)
if ($coreResources.ExitCode -ne 0 -or $coreResources.Output -notmatch 'GuidInfosDic\.ini') { throw 'Portable bundle is missing the Core GUID metadata resource.' }
if ($resourceText -match '(?im)^\s*(?:[a-z]{2}(?:-[A-Za-z]+)?\\)?[^\r\n]*\.resources\.dll\s*$' -and $resourceText -match '\.pdb') {
    throw 'Bundle resource listing contains a PDB.'
}

Write-Output ([ordered]@{
    path = $exePath
    sha256 = (Get-FileHash -LiteralPath $exePath -Algorithm SHA256).Hash.ToLowerInvariant()
    bytes = (Get-Item -LiteralPath $exePath).Length
    runtimeIdentifier = $RuntimeIdentifier
    productVersion = $versionInfo.ProductVersion
    distributionMode = $DistributionMode
    machine = ('0x{0:X4}' -f $machine)
    managedEntries = $managedEntries
    probeHostArchitectures = $expectedProbeHosts
} | ConvertTo-Json -Depth 4 -Compress)
