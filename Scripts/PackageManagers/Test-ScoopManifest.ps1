#Requires -Version 5.1
param(
    [Parameter(Mandatory)]
    [string] $ManifestPath,

    [Parameter(Mandatory)]
    [string] $ExpectedAppName,

    [Parameter(Mandatory)]
    [string] $ExpectedVersion,

    [Parameter(Mandatory)]
    [string] $ExpectedAssetVersion,

    [Parameter(Mandatory)]
    [string] $ExpectedReleaseTag,

    [Parameter(Mandatory)]
    [ValidateSet('stable', 'beta')]
    [string] $ExpectedChannel
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Assert-True {
    param(
        [Parameter(Mandatory)] [bool] $Condition,
        [Parameter(Mandatory)] [string] $Message
    )

    if (-not $Condition) {
        throw $Message
    }
}

if (-not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
    throw "Scoop manifest was not found: $ManifestPath"
}

$manifestName = [System.IO.Path]::GetFileNameWithoutExtension($ManifestPath)
Assert-True -Condition ($manifestName -eq $ExpectedAppName) -Message "Scoop manifest filename '$manifestName' does not match expected app '$ExpectedAppName'."
Assert-True -Condition (($ExpectedChannel -eq 'stable' -and $ExpectedAppName -eq 'contextmenumgrplus') -or ($ExpectedChannel -eq 'beta' -and $ExpectedAppName -eq 'contextmenumgrplus-beta')) -Message "Scoop app '$ExpectedAppName' does not match expected channel '$ExpectedChannel'."
Assert-True -Condition (($ExpectedReleaseTag -replace '^[vV]', '') -ceq $ExpectedAssetVersion) -Message "Scoop Release tag '$ExpectedReleaseTag' does not map to asset version '$ExpectedAssetVersion'."

$rawJson = Get-Content -LiteralPath $ManifestPath -Raw
$manifest = $rawJson | ConvertFrom-Json -NoEnumerate

Assert-True -Condition ([string] $manifest.version -eq $ExpectedVersion) -Message "Scoop version '$($manifest.version)' does not match expected version '$ExpectedVersion'."
Assert-True -Condition ($manifest.PSObject.Properties.Name -notcontains 'url') -Message 'Scoop manifest must not emit top-level url.'
Assert-True -Condition ($manifest.PSObject.Properties.Name -notcontains 'hash') -Message 'Scoop manifest must not emit top-level hash.'
Assert-True -Condition ($null -ne $manifest.architecture) -Message 'Scoop architecture block is missing.'

$expectedAssets = @{
    '64bit' = "ContextMenuMgrPlus-$ExpectedAssetVersion-x64-self-contained-portable.exe"
    '32bit' = "ContextMenuMgrPlus-$ExpectedAssetVersion-x86-self-contained-portable.exe"
    'arm64' = "ContextMenuMgrPlus-$ExpectedAssetVersion-arm64-self-contained-portable.exe"
}
$expectedArchitectures = @('64bit', '32bit', 'arm64')
$actualArchitectures = @($manifest.architecture.PSObject.Properties.Name)
$architectureDifference = @(Compare-Object -ReferenceObject $expectedArchitectures -DifferenceObject $actualArchitectures -CaseSensitive)
Assert-True -Condition ($architectureDifference.Count -eq 0) -Message "Scoop architecture keys must be exactly: $($expectedArchitectures -join ', ')."
$portableFilename = 'ContextMenuManagerPlus.Portable.exe'
foreach ($architectureName in @('64bit', '32bit', 'arm64')) {
    $architecture = $manifest.architecture.$architectureName
    Assert-True -Condition ($null -ne $architecture) -Message "Scoop architecture.$architectureName is missing."
    Assert-True -Condition (-not [string]::IsNullOrWhiteSpace([string] $architecture.url)) -Message "Scoop architecture.$architectureName.url is missing."
    Assert-True -Condition ([string] $architecture.hash -match '^[A-Fa-f0-9]{64}$') -Message "Scoop architecture.$architectureName.hash is not a 64-character SHA256 hex string."
    $rawUri = [string] $architecture.url
    $parts = $rawUri.Split('#', 2)
    Assert-True -Condition ($parts.Count -eq 2) -Message "Scoop architecture.$architectureName.url must include a local filename fragment."
    $uri = [Uri] $parts[0]
    Assert-True -Condition ($uri.Scheme -ceq 'https' -and $uri.Host -ceq 'github.com' -and $uri.Query.Length -eq 0) -Message "Scoop architecture.$architectureName.url must use a direct HTTPS GitHub Release asset URL."
    $assetName = [System.IO.Path]::GetFileName($uri.AbsolutePath)
    Assert-True -Condition ($assetName -ceq $expectedAssets[$architectureName]) -Message "Scoop architecture.$architectureName.url must select exact asset '$($expectedAssets[$architectureName])'."
    $expectedPath = "/PLFJY/ContextMenuMgr/releases/download/$ExpectedReleaseTag/$($expectedAssets[$architectureName])"
    Assert-True -Condition ($uri.AbsolutePath -ceq $expectedPath) -Message "Scoop architecture.$architectureName.url must use repository PLFJY/ContextMenuMgr and release tag '$ExpectedReleaseTag'."
    Assert-True -Condition ($parts[1] -ceq "/$portableFilename") -Message "Scoop architecture.$architectureName.url must map to '$portableFilename'."
    $expectedUrl = "https://github.com$expectedPath#/$portableFilename"
    Assert-True -Condition ($rawUri -ceq $expectedUrl) -Message "Scoop architecture.$architectureName.url must exactly match '$expectedUrl'."
    Assert-True -Condition ([string] $architecture.url -notmatch 'framework-dependent|\.zip(?:#|$)') -Message "Scoop architecture.$architectureName.url must not select FD or ZIP assets."
}

Assert-True -Condition ([string] $manifest.license -eq 'GPL-3.0-only') -Message "Scoop license must be GPL-3.0-only."
Assert-True -Condition ($rawJson -notmatch '\.NET 10 Desktop Runtime') -Message 'Scoop notes must not mention .NET 10 Desktop Runtime.'
Assert-True -Condition ($rawJson -notmatch 'framework-dependent') -Message 'Scoop manifest must not mention framework-dependent assets.'

$expectedShortcutName = switch ($ExpectedAppName) {
    'contextmenumgrplus' { 'Context Menu Manager Plus' }
    'contextmenumgrplus-beta' { 'Context Menu Manager Plus Beta' }
    default { throw "Unexpected Scoop app name '$ExpectedAppName'." }
}

Assert-True -Condition ($null -ne $manifest.shortcuts) -Message 'Scoop shortcuts is missing.'
$shortcuts = $manifest.shortcuts
Assert-True -Condition ($shortcuts -is [System.Collections.IList]) -Message 'Scoop shortcuts must be an array.'
Assert-True -Condition ($shortcuts.Count -eq 1) -Message 'Scoop shortcuts must contain exactly one shortcut entry.'
Assert-True -Condition ($shortcuts[0] -is [System.Collections.IList]) -Message 'Scoop shortcut entry must be an array.'

$firstShortcut = $shortcuts[0]
Assert-True -Condition ($firstShortcut.Count -eq 2) -Message 'Scoop shortcut entry must contain exactly a target and display name.'
Assert-True -Condition ([string] $firstShortcut[0] -ceq $portableFilename) -Message "Scoop first shortcut target must be $portableFilename."
Assert-True -Condition ([string] $firstShortcut[1] -ceq $expectedShortcutName) -Message "Scoop first shortcut name must be '$expectedShortcutName'."

$shortcutJson = ConvertTo-Json -InputObject $manifest.shortcuts -Depth 10 -Compress
Assert-True -Condition ($shortcutJson.StartsWith('[[')) -Message "Scoop shortcuts must serialize as a nested array, got: $shortcutJson"

if ($manifest.persist -is [System.Collections.IList]) {
    $persistencePaths = @($manifest.persist)
}
else {
    $persistencePaths = @([string] $manifest.persist)
}
Assert-True -Condition ($persistencePaths.Count -eq 1 -and $persistencePaths[0] -ceq 'Data') -Message "Scoop persist must contain only the 'Data' directory."

$preInstall = (@($manifest.pre_install) -join "`n")
Assert-True -Condition (-not [string]::IsNullOrWhiteSpace($preInstall)) -Message 'Scoop pre_install is missing.'

if ($ExpectedAppName -eq 'contextmenumgrplus-beta') {
    Assert-True -Condition ($preInstall -match 'contextmenumgrplus\\current') -Message 'Scoop beta pre_install must check for stable contextmenumgrplus.'
}
elseif ($ExpectedAppName -eq 'contextmenumgrplus') {
    Assert-True -Condition ($preInstall -match 'contextmenumgrplus-beta\\current') -Message 'Scoop stable pre_install must check for contextmenumgrplus-beta.'
}
else {
    throw "Unexpected Scoop app name '$ExpectedAppName'."
}

Write-Host "Scoop manifest validation passed: $ManifestPath"
