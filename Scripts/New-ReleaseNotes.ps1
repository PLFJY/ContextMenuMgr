#Requires -Version 5.1
param(
    [Parameter(Mandatory)] [string] $ReleaseTag,
    [Parameter(Mandatory)] [string] $ReleaseVersion,
    [Parameter(Mandatory)] [string] $Repository,
    [string] $PreviousTag = '',
    [string] $OutputPath = 'build/release-body.md'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($ReleaseVersion -notmatch '^[0-9A-Za-z.+-]+$' -or
    $ReleaseTag -cne "v$ReleaseVersion" -or
    $Repository -notmatch '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$') {
    throw 'Invalid release version, tag or repository.'
}

$parent = Split-Path -Parent $OutputPath
if (-not [string]::IsNullOrWhiteSpace($parent)) {
    New-Item -ItemType Directory -Force -Path $parent | Out-Null
}

$baseUrl = 'https://github.com/{0}/releases/download/{1}' -f $Repository, [Uri]::EscapeDataString($ReleaseTag)
$lines = @(
    '## 下载 / Download',
    '',
    '> 依赖框架版本需要安装对应架构的 .NET Desktop Runtime；自包含版本已包含运行时。',
    '> Framework-dependent builds require the .NET Desktop Runtime for the matching architecture; self-contained builds include the runtime.',
    ''
)

foreach ($platform in @(
    @{ Arch = 'x64'; Title = '64 位 Windows / 64-bit Windows (x64)' },
    @{ Arch = 'arm64'; Title = 'ARM64 Windows' },
    @{ Arch = 'x86'; Title = '32 位 Windows / 32-bit Windows (x86)' }
)) {
    $lines += '### {0}' -f $platform.Title
    $lines += ''
    $lines += '| 版本 / Edition | 依赖框架 / Framework-dependent | 自包含 / Self-contained |'
    $lines += '| --- | --- | --- |'
    foreach ($kind in @(
        @{ Label = '完整版（安装版） / Full (Installer)'; Suffix = 'Setup' },
        @{ Label = '便携版 / Portable'; Suffix = 'portable' }
    )) {
        $fd = 'ContextMenuMgrPlus-{0}-{1}-framework-dependent-{2}.exe' -f $ReleaseVersion, $platform.Arch, $kind.Suffix
        $sc = 'ContextMenuMgrPlus-{0}-{1}-self-contained-{2}.exe' -f $ReleaseVersion, $platform.Arch, $kind.Suffix
        $lines += '| {0} | [下载 / Download]({1}/{2}) | [下载 / Download]({1}/{3}) |' -f $kind.Label, $baseUrl, [Uri]::EscapeDataString($fd), [Uri]::EscapeDataString($sc)
    }
    $lines += ''
}

$lines += @(
    '## Changes',
    ''
)

if ([string]::IsNullOrWhiteSpace($PreviousTag)) {
    $lines += '- Initial release'
}
else {
    $lines += ('Previous tag: `{0}`' -f $PreviousTag)
    $lines += ''

    $revisionRange = '{0}..HEAD' -f $PreviousTag
    $commitLines = & git log '--pretty=format:- %s (%h)' $revisionRange
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to collect release notes from Git range '$revisionRange'."
    }

    if (-not $commitLines) {
        $lines += '- No commits since the previous tag'
    }
    else {
        $lines += $commitLines
    }
}

$lines | Set-Content -LiteralPath $OutputPath -Encoding UTF8
Write-Host "Release notes written to $OutputPath"
