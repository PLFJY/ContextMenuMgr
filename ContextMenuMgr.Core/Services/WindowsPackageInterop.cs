using Windows.Foundation;
using Windows.Management.Deployment;
using Windows.Storage.Streams;

namespace ContextMenuMgr.Core.Services;

internal readonly record struct UserPackageDisplayNameResult(string? DisplayName, Exception? Failure);

/// <summary>
/// Owns the generated WinRT package projection and returns ordinary managed data
/// across the Core/Frontend boundary.
/// </summary>
internal static class WindowsPackageInterop
{
#pragma warning disable CA1416 // The product minimum is Windows 10.0.17763.0; CsWinRT metadata reports the API's earlier Windows floor.
    internal static IReadOnlyDictionary<string, UserPackageDisplayNameResult> ReadCurrentUserDisplayNames(
        IEnumerable<string> packageFullNames,
        CancellationToken cancellationToken)
    {
        var results = new Dictionary<string, UserPackageDisplayNameResult>(StringComparer.OrdinalIgnoreCase);
        PackageManager? manager = null;
        foreach (var packageFullName in packageFullNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                manager ??= new PackageManager();
                var package = manager.FindPackageForUser(string.Empty, packageFullName);
                if (package is null) continue;

                var displayName = package.DisplayName;
                if (string.IsNullOrWhiteSpace(displayName)
                    || displayName.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) continue;

                var packageName = package.Id.Name;
                if (string.Equals(displayName, packageName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(displayName, packageFullName, StringComparison.OrdinalIgnoreCase)) continue;

                results[packageFullName] = new(displayName, null);
            }
            catch (Exception ex)
            {
                results[packageFullName] = new(null, ex);
            }
        }

        return results;
    }

    internal static async Task<byte[]?> ReadPackageAppLogoAsync(
        string packageFullName,
        string packageDisplayName,
        Func<string, string?, bool> tryReadManifestLogo,
        Action<Exception> reportManifestFailure)
    {
        var package = new PackageManager().FindPackageForUser(string.Empty, packageFullName);
        if (package is null) return null;

        var apps = await AwaitWinRtAsync(package.GetAppListEntriesAsync());
        var app = apps.OrderByDescending(entry => string.Equals(
                entry.DisplayInfo.DisplayName,
                packageDisplayName,
                StringComparison.CurrentCultureIgnoreCase))
            .ThenBy(entry => entry.AppUserModelId, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

        var appUserModelId = app?.AppUserModelId;
        try
        {
            if (tryReadManifestLogo(package.InstalledLocation.Path, appUserModelId)) return null;
        }
        catch (Exception ex)
        {
            reportManifestFailure(ex);
        }
        if (app is null) return null;

        var logoReference = app.DisplayInfo.GetLogo(new Size(48, 48));
        using var logo = await AwaitWinRtAsync(logoReference.OpenReadAsync());
        using var reader = new DataReader(logo.GetInputStreamAt(0));
        var loaded = await AwaitWinRtAsync(reader.LoadAsync(checked((uint)logo.Size)));
        var bytes = new byte[loaded];
        reader.ReadBytes(bytes);
        return bytes;
    }

    private static Task<T> AwaitWinRtAsync<T>(Windows.Foundation.IAsyncOperation<T> operation)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        operation.Completed = (asyncOperation, status) =>
        {
            switch (status)
            {
                case AsyncStatus.Completed:
                    try { completion.TrySetResult(asyncOperation.GetResults()); }
                    catch (Exception ex) { completion.TrySetException(ex); }
                    break;
                case AsyncStatus.Canceled:
                    completion.TrySetCanceled();
                    break;
                case AsyncStatus.Error:
                    completion.TrySetException(asyncOperation.ErrorCode
                        ?? new InvalidOperationException("The Windows Runtime operation failed."));
                    break;
                default:
                    completion.TrySetException(new InvalidOperationException(
                        $"The Windows Runtime operation completed with status {status}."));
                    break;
            }
        };
        return completion.Task;
    }
}
#pragma warning restore CA1416
