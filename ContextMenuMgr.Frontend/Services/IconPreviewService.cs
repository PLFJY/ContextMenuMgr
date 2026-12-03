using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ContextMenuMgr.Frontend.Services;

/// <summary>
/// Represents the icon Preview Service.
/// </summary>
public sealed class IconPreviewService
{
    private const string DefaultIconPath = "imageres.dll";
    private const int DefaultIconIndex = -2;
    private const int DefaultExeIconIndex = -15;

    private readonly ConcurrentDictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _backgroundLoadLimiter = new(initialCount: 4, maxCount: 4);
#if CONTEXTMENUMGR_IN_PROCESS
    private readonly DesktopUserIdentity? _portableUser;
#endif

#if CONTEXTMENUMGR_IN_PROCESS
    internal IconPreviewService() : this(null) { }

    internal IconPreviewService(DesktopUserIdentity? portableUser)
    {
        _portableUser = portableUser;
    }
#else
    public IconPreviewService() { }
#endif

    /// <summary>
    /// Gets icon.
    /// </summary>
    public ImageSource? GetIcon(string? iconPath, int iconIndex, string? fallbackFilePath = null)
    {
        if (iconIndex == 0 && TryParseIconLocation(iconPath, out var parsedIconPath, out var parsedIconIndex))
        {
            iconPath = parsedIconPath;
            iconIndex = parsedIconIndex;
        }

        var hasExplicitIcon = !string.IsNullOrWhiteSpace(iconPath);
        var normalizedPath = hasExplicitIcon ? NormalizeIconPath(iconPath!) : DefaultIconPath;
        var normalizedIndex = hasExplicitIcon ? iconIndex : DefaultIconIndex;
        var normalizedFallbackFilePath = string.IsNullOrWhiteSpace(fallbackFilePath)
            ? string.Empty
            : NormalizeIconPath(fallbackFilePath);
        var cacheKey = $"{normalizedPath}|{normalizedIndex}|{normalizedFallbackFilePath}|{hasExplicitIcon}";
        return _cache.GetOrAdd(cacheKey, _ => LoadIcon(normalizedPath, normalizedIndex, normalizedFallbackFilePath, preferFallback: !hasExplicitIcon));
    }

    /// <summary>
    /// Gets an icon without blocking the UI thread on shell or file-system icon extraction.
    /// </summary>
    public async Task<ImageSource?> GetIconAsync(
        string? iconPath,
        int iconIndex,
        string? fallbackFilePath = null,
        CancellationToken cancellationToken = default)
    {
        await _backgroundLoadLimiter.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(
                    () => GetIcon(iconPath, iconIndex, fallbackFilePath),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _backgroundLoadLimiter.Release();
        }
    }

    private static ImageSource? LoadIcon(string iconPath, int iconIndex, string? fallbackFilePath, bool preferFallback = false)
    {
        if (preferFallback && !string.IsNullOrWhiteSpace(fallbackFilePath))
        {
            var fallbackIcon = TryLoadIcon(fallbackFilePath, 0);
            if (fallbackIcon is not null)
            {
                return fallbackIcon;
            }
        }

        var icon = TryLoadIcon(iconPath, iconIndex);
        if (icon is not null)
        {
            return icon;
        }

        if (!string.IsNullOrWhiteSpace(fallbackFilePath)
            && !string.Equals(iconPath, fallbackFilePath, StringComparison.OrdinalIgnoreCase))
        {
            icon = TryLoadIcon(fallbackFilePath, 0);
            if (icon is not null)
            {
                return icon;
            }
        }

        if (Path.GetExtension(iconPath).Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            icon = TryLoadIcon(DefaultIconPath, DefaultExeIconIndex);
            if (icon is not null)
            {
                return icon;
            }
        }

        return TryLoadIcon(DefaultIconPath, DefaultIconIndex);
    }

    private static ImageSource? TryLoadIcon(string iconPath, int iconIndex)
    {
        try
        {
            var resolvedPath = ResolveIconFilePath(iconPath);
            if (string.IsNullOrWhiteSpace(resolvedPath))
            {
                return null;
            }

            var largeIcons = new nint[1];
            var smallIcons = new nint[1];
            nint libraryHandle = nint.Zero;

            try
            {
                // Context Menu Manager Plus handles icon index -1 as a special case because
                // ExtractIconEx cannot load that resource identifier directly.
                if (iconIndex == -1)
                {
                    // Resource mapping never invokes DllMain or resolves executable imports.
                    libraryHandle = LoadLibraryExW(resolvedPath, nint.Zero, 0x00000060); // AS_DATAFILE_EXCLUSIVE | AS_IMAGE_RESOURCE
                    if (libraryHandle != nint.Zero)
                    {
                        smallIcons[0] = LoadImageW(
                            libraryHandle,
                            "#1",
                            1,
                            20,
                            20,
                            0);
                    }
                }
                else
                {
                    ExtractIconExW(resolvedPath, iconIndex, largeIcons, smallIcons, 1);
                }

                var iconHandle = smallIcons[0] != nint.Zero ? smallIcons[0] : largeIcons[0];

                if (iconHandle == nint.Zero)
                {
                    return null;
                }

                var source = Imaging.CreateBitmapSourceFromHIcon(
                    iconHandle,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(20, 20));

                source.Freeze();
                return source;
            }
            finally
            {
                if (largeIcons[0] != nint.Zero)
                {
                    DestroyIcon(largeIcons[0]);
                }

                if (smallIcons[0] != nint.Zero && smallIcons[0] != largeIcons[0])
                {
                    DestroyIcon(smallIcons[0]);
                }

                if (libraryHandle != nint.Zero)
                {
                    FreeLibrary(libraryHandle);
                }
            }
        }
        catch
        {
            return null;
        }
    }

    private string NormalizeIconPath(string iconPath)
    {
        var normalized = ExpandEnvironmentVariables(iconPath.Trim().Trim('"'));
        return normalized.StartsWith('@')
            ? normalized[1..].Trim()
            : normalized;
    }

    private bool TryParseIconLocation(string? value, out string? iconPath, out int iconIndex)
    {
        iconPath = null;
        iconIndex = 0;

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var expanded = ExpandEnvironmentVariables(value.Trim().Trim('"'));
        if (expanded.StartsWith('@'))
        {
            expanded = expanded[1..].Trim();
        }

        var commaIndex = expanded.LastIndexOf(',');
        if (commaIndex > 0 && int.TryParse(expanded[(commaIndex + 1)..].Trim(), out var parsedIndex))
        {
            iconPath = expanded[..commaIndex].Trim().Trim('"');
            iconIndex = parsedIndex;
            return !string.IsNullOrWhiteSpace(iconPath);
        }

        iconPath = expanded;
        return !string.IsNullOrWhiteSpace(iconPath);
    }

    private string ExpandEnvironmentVariables(string value)
    {
#if CONTEXTMENUMGR_IN_PROCESS
        if (_portableUser is not null) return _portableUser.ExpandEnvironmentVariables(value);
#endif
        return Environment.ExpandEnvironmentVariables(value);
    }

    private static string? ResolveIconFilePath(string iconPath)
    {
        if (string.IsNullOrWhiteSpace(iconPath))
        {
            return null;
        }

        if (iconPath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return iconPath;
        }

        if (File.Exists(iconPath))
        {
            return iconPath;
        }

        if (Path.IsPathRooted(iconPath))
        {
            return iconPath;
        }

        var candidates = new[]
        {
            Path.Combine(Environment.SystemDirectory, iconPath),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", iconPath),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SysWOW64", iconPath),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), iconPath),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", Path.GetFileName(iconPath)),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Windows Defender", Path.GetFileName(iconPath))
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "ExtractIconExW", SetLastError = true)]
    private static extern uint ExtractIconExW(
        string lpszFile,
        int nIconIndex,
        nint[]? phiconLarge,
        nint[]? phiconSmall,
        uint nIcons);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint hIcon);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadLibraryExW(string lpLibFileName, nint file, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(nint hLibModule);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadImageW(
        nint hInst,
        string name,
        uint type,
        int cx,
        int cy,
        uint fuLoad);

}
