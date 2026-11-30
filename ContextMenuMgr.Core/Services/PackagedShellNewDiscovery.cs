using System.Xml.Linq;
using ContextMenuMgr.Contracts;
using Windows.Management.Deployment;

namespace ContextMenuMgr.Backend.Services;

/// <summary>
/// Finds ShellNew declarations made by installed MSIX/AppX packages for one
/// interactive user. Package manifests are discovery-only: callers must not
/// use these records as a registry or package mutation target.
/// </summary>
internal static class PackagedShellNewDiscovery
{
    internal const string ProviderType = "PackagedShellNew";

#pragma warning disable CA1416 // The product minimum is Windows 10.0.17763.0; CsWinRT metadata reports the API's earlier Windows floor.
    public static IReadOnlyList<PackagedShellNewDeclaration> FindForUser(string userSid, FileLogger logger, CancellationToken cancellationToken = default)
    {
        var declarations = new List<PackagedShellNewDeclaration>();
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var packageManager = new PackageManager();
            foreach (var package in packageManager.FindPackagesForUser(userSid))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var timer = System.Diagnostics.Stopwatch.StartNew();
                var packageName = "<unknown>";
                try
                {
                    packageName = package.Id.FullName;
                    var manifestPath = Path.Combine(package.InstalledLocation.Path, "AppxManifest.xml");
                    if (!File.Exists(manifestPath))
                    {
                        continue;
                    }

                    declarations.AddRange(ParseManifest(
                        File.ReadAllText(manifestPath),
                        package.Id.FullName,
                        package.Id.FamilyName,
                        package.Id.Name,
                        manifestPath));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
            MenuDiscoveryCoverage.MarkPackagedIncomplete();
                    logger.LogFireAndForget(RuntimeLogLevel.Warning,
                        $"PackagedShellNewPackageSkipped: Sid={userSid}, Exception={ex.GetType().Name}: {ex.Message}");
                }
                finally
                {
                    if (timer.ElapsedMilliseconds >= 250)
                        logger.LogFireAndForget($"ShellNewDiscoveryTiming: Stage=PackageManifest, Sid={userSid}, Package={packageName}, ElapsedMs={timer.ElapsedMilliseconds}.");
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            MenuDiscoveryCoverage.MarkPackagedIncomplete();
            logger.LogFireAndForget(RuntimeLogLevel.Warning,
                $"PackagedShellNewDiscoveryFailed: Sid={userSid}, Exception={ex.GetType().Name}: {ex.Message}");
        }

        return declarations
            .OrderBy(static item => item.Extension, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static item => item.PackageFamilyName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static item => item.ApplicationId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
#pragma warning restore CA1416

    internal static IReadOnlyList<PackagedShellNewDeclaration> ParseManifest(
        string manifestXml,
        string packageFullName,
        string packageFamilyName,
        string packageName,
        string manifestPath)
    {
        var document = XDocument.Parse(manifestXml, LoadOptions.PreserveWhitespace);
        return document
            .Descendants()
            .Where(static element => element.Name.LocalName == "Application")
            .SelectMany(application => application
                .Descendants()
                .Where(static element => element.Name.LocalName == "FileTypeAssociation")
                .SelectMany(association => association
                    .Descendants()
                    .Where(static element => element.Name.LocalName == "FileType")
                    .Select(fileType => CreateDeclaration(
                        fileType,
                        association,
                        application,
                        packageFullName,
                        packageFamilyName,
                        packageName,
                        manifestPath))))
            .Where(static item => item is not null)
            .Cast<PackagedShellNewDeclaration>()
            .ToArray();
    }

    private static PackagedShellNewDeclaration? CreateDeclaration(
        XElement fileType,
        XElement association,
        XElement application,
        string packageFullName,
        string packageFamilyName,
        string packageName,
        string manifestPath)
    {
        var extension = fileType.Value.Trim();
        var shellNewFileName = GetAttribute(fileType, "ShellNewFileName");
        var shellNewDisplayName = GetAttribute(fileType, "ShellNewDisplayName");
        var shellNewCommandParameters = GetAttribute(fileType, "ShellNewCommandParameters");
        if (!extension.StartsWith(".", StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(shellNewFileName))
        {
            return null;
        }

        return new PackagedShellNewDeclaration(
            extension,
            packageFullName,
            packageFamilyName,
            packageName,
            GetAttribute(application, "Id") ?? string.Empty,
            GetAttribute(application, "Executable") ?? string.Empty,
            GetAttribute(application, "EntryPoint") ?? string.Empty,
            GetAttribute(association, "Name") ?? string.Empty,
            manifestPath,
            shellNewFileName,
            shellNewDisplayName,
            shellNewCommandParameters,
            fileType.ToString(SaveOptions.DisableFormatting));
    }

    private static string? GetAttribute(XElement element, string localName) =>
        element.Attributes().FirstOrDefault(attribute => attribute.Name.LocalName == localName)?.Value;

}

internal sealed record PackagedShellNewDeclaration(
    string Extension,
    string PackageFullName,
    string PackageFamilyName,
    string PackageName,
    string ApplicationId,
    string ApplicationExecutable,
    string ApplicationEntryPoint,
    string FileTypeAssociationName,
    string ManifestPath,
    string ShellNewFileName,
    string? ShellNewDisplayName,
    string? ShellNewCommandParameters,
    string FileTypeDeclaration);
