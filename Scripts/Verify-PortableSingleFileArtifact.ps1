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
$publishRoot = (Resolve-Path -LiteralPath $PublishDirectory).Path
$exePath = (Resolve-Path -LiteralPath $ExecutablePath).Path

# Keep this check in PowerShell because the structured bundle inspector reads
# AppHost bundle data, while requireAdministrator lives in RT_MANIFEST.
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
$verifierDll = Join-Path $repoRoot 'artifacts\tools\PortableArtifactVerifier\PortableArtifactVerifier.dll'
if (-not (Test-Path -LiteralPath $verifierProject -PathType Leaf)) { throw "Portable artifact verifier project is missing: $verifierProject" }
if (-not (Test-Path -LiteralPath $verifierDll -PathType Leaf)) {
    throw 'The structured Portable artifact verifier has not been built. Run Build-Target.ps1 before direct artifact verification.'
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

Write-Output $inventoryJson
