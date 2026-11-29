using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using ContextMenuMgr.Contracts;
using Microsoft.Win32;

namespace ContextMenuMgr.Frontend.Services;

/// <summary>
/// Represents the rule Dictionary Catalog Service.
/// </summary>
public sealed class RuleDictionaryCatalogService
{
    private readonly LocalizationService _localization;
#if CONTEXTMENUMGR_IN_PROCESS
    private readonly PortableInteractiveUser? _portableUser;
#endif

    /// <summary>
    /// Initializes a new instance of the <see cref="RuleDictionaryCatalogService"/> class.
    /// </summary>
#if CONTEXTMENUMGR_IN_PROCESS
    internal RuleDictionaryCatalogService(LocalizationService localization, PortableInteractiveUser? portableUser)
    {
        _localization = localization;
        _portableUser = portableUser;
    }
#else
    public RuleDictionaryCatalogService(LocalizationService localization) => _localization = localization;
#endif

    /// <summary>
    /// Loads enhance Menu Groups.
    /// </summary>
    public IReadOnlyList<EnhanceMenuGroupDefinition> LoadEnhanceMenuGroups()
    {
        using var stream = OpenDictionary("EnhanceMenusDic.xml");
        if (stream is null)
        {
            return [];
        }

        var document = XDocument.Load(stream);
        var result = new List<EnhanceMenuGroupDefinition>();
        foreach (var groupElement in document.Root?.Elements("Group") ?? [])
        {
            var title = ResolveText(groupElement.Elements("Text"));
            var registryPath = groupElement.Element("RegPath")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(registryPath))
            {
                continue;
            }

            var items = new List<EnhanceMenuItemDefinition>();
            var shellItems = groupElement.Element("Shell")?.Elements("Item") ?? [];
            foreach (var itemElement in shellItems.Where(JudgeOsVersion).Where(JudgeFileExists))
            {
                var displayName = ResolveEnhanceShellDisplayName(itemElement);
                if (string.IsNullOrWhiteSpace(displayName))
                {
                    continue;
                }

                items.Add(new EnhanceMenuItemDefinition(
                    registryPath,
                    displayName,
                    "Shell",
                    itemElement.Attribute("KeyName")?.Value?.Trim() ?? displayName,
                    null,
                    ResolveText(itemElement.Elements("Tip")),
                    ResolveEnhanceShellIcon(itemElement),
                    itemElement.ToString(SaveOptions.DisableFormatting)));
            }

            var shellExItems = groupElement.Element("ShellEx")?.Elements("Item") ?? [];
            foreach (var itemElement in shellExItems.Where(JudgeOsVersion).Where(JudgeFileExists))
            {
                var displayName = ResolveText(itemElement.Elements("Text"));
                var keyName = itemElement.Element("KeyName")?.Value?.Trim()
                    ?? itemElement.Element("Guid")?.Value?.Trim()
                    ?? displayName;
                if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(keyName))
                {
                    continue;
                }

                items.Add(new EnhanceMenuItemDefinition(
                    registryPath,
                    displayName,
                    "ShellEx",
                    keyName,
                    itemElement.Element("Guid")?.Value?.Trim(),
                    ResolveTip(itemElement),
                    itemElement.Element("Icon")?.Value?.Trim(),
                    itemElement.ToString(SaveOptions.DisableFormatting)));
            }

            result.Add(new EnhanceMenuGroupDefinition(
                title,
                registryPath,
                groupElement.Element("Icon")?.Value?.Trim(),
                items));
        }

        return result;
    }

    /// <summary>
    /// Loads detailed Edit Groups.
    /// </summary>
    public IReadOnlyList<DetailedEditGroupDefinition> LoadDetailedEditGroups()
    {
        using var stream = OpenDictionary("DetailedEditDic.xml");
        if (stream is null)
        {
            return [];
        }

        var document = XDocument.Load(stream);
        var result = new List<DetailedEditGroupDefinition>();
        foreach (var groupElement in document.Root?.Elements("Group") ?? [])
        {
            var rules = new List<DetailedEditRuleDefinition>();
            foreach (var itemElement in groupElement.Elements("Item").Where(JudgeOsVersion).Where(JudgeFileExists))
            {
                var displayName = ResolveText(itemElement.Elements("Text"));
                if (string.IsNullOrWhiteSpace(displayName))
                {
                    continue;
                }

                var editorKind = ResolveEditorKind(itemElement);
                var clauses = BuildRuleClauses(groupElement, itemElement);
                if (clauses.Count == 0)
                {
                    continue;
                }

                var firstRule = itemElement.Elements("Rule").FirstOrDefault();
                rules.Add(new DetailedEditRuleDefinition(
                    displayName,
                    ResolveTip(itemElement),
                    editorKind,
                    itemElement.Element("RestartExplorer") is not null,
                    ParseInt(firstRule?.Attribute("Default")?.Value, 0),
                    ParseInt(firstRule?.Attribute("Min")?.Value, int.MinValue),
                    ParseInt(firstRule?.Attribute("Max")?.Value, int.MaxValue),
                    clauses));
            }

            var title = ResolveText(groupElement.Elements("Text"));
            if (string.IsNullOrWhiteSpace(title) || rules.Count == 0)
            {
                continue;
            }

            var groupPath = groupElement.Element("RegPath")?.Value?.Trim();
            var filePath = groupElement.Element("FilePath")?.Value?.Trim();
            var isIniGroup = groupElement.Element("IsIniGroup") is not null;

            result.Add(new DetailedEditGroupDefinition(
                title,
                groupElement.Element("Guid")?.Value.Trim(),
                groupPath,
                filePath,
                isIniGroup,
                IsDetailedGroupAvailable(groupElement, isIniGroup, groupPath, filePath),
                rules));
        }

        return result;
    }

    private static Stream? OpenDictionary(string fileName)
    {
#if CONTEXTMENUMGR_PORTABLE_SINGLE_FILE
        var logicalName = $"ContextMenuMgr.Frontend.Resources.{fileName}";
        return typeof(RuleDictionaryCatalogService).Assembly.GetManifestResourceStream(logicalName);
#else
        var path = Path.Combine(AppContext.BaseDirectory, "Resources", fileName);
        return File.Exists(path) ? File.OpenRead(path) : null;
#endif
    }

    private List<DetailedEditRuleClauseDefinition> BuildRuleClauses(XElement groupElement, XElement itemElement)
    {
        var result = new List<DetailedEditRuleClauseDefinition>();
        var isIniGroup = groupElement.Element("IsIniGroup") is not null;
        var basePath = (isIniGroup ? groupElement.Element("FilePath") : groupElement.Element("RegPath"))?.Value?.Trim();

        foreach (var ruleElement in itemElement.Elements("Rule"))
        {
            var path = isIniGroup
                ? ruleElement.Attribute("FilePath")?.Value?.Trim() ?? basePath
                : ResolveRegistryPath(basePath, ruleElement.Attribute("RegPath")?.Value?.Trim());

            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            var keyName = isIniGroup
                ? ruleElement.Attribute("KeyName")?.Value?.Trim()
                : ruleElement.Attribute("ValueName")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(keyName))
            {
                continue;
            }

            result.Add(new DetailedEditRuleClauseDefinition(
                isIniGroup ? RuleStorageKind.Ini : RuleStorageKind.Registry,
                ExpandPath(path),
                ruleElement.Attribute("Section")?.Value?.Trim(),
                keyName,
                ParseRegistryValueKind(ruleElement.Attribute("ValueKind")?.Value),
                ruleElement.Attribute("On")?.Value,
                ruleElement.Attribute("Off")?.Value));
        }

        return result;
    }

    private bool IsDetailedGroupAvailable(XElement groupElement, bool isIniGroup, string? groupPath, string? filePath)
    {
        var guidElements = groupElement.Elements("Guid").ToArray();
        if (guidElements.Length > 0)
        {
            return guidElements
                .Select(element => element.Value.Trim())
                .Any(TryResolveGuidFilePath);
        }

        if (isIniGroup)
        {
            return !string.IsNullOrWhiteSpace(filePath) && File.Exists(ExpandPath(filePath));
        }

        if (string.IsNullOrWhiteSpace(groupPath))
        {
            return false;
        }

        return RegistryPathExists(ExpandPath(groupPath));
    }

    private bool TryResolveGuidFilePath(string guidText)
    {
        if (!Guid.TryParse(guidText, out var guid))
        {
            return false;
        }

        var clsidPath = $@"CLSID\{guid:B}";
        using var classesRoot = OpenClassesRoot();
        using var clsidKey = classesRoot.OpenSubKey(clsidPath, writable: false);
        using var inproc = clsidKey?.OpenSubKey("InprocServer32", writable: false);
        using var local = clsidKey?.OpenSubKey("LocalServer32", writable: false);
        var candidates = new[]
        {
            inproc?.GetValue(null)?.ToString(),
            local?.GetValue(null)?.ToString()
        };

        return candidates
            .Select(ExtractFilePath)
            .Select(path => path is null ? null : ExpandPath(path))
            .Any(File.Exists);
    }

    private static string? ExtractFilePath(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        var trimmed = rawValue.Trim();
        if (trimmed.StartsWith('"'))
        {
            var endQuote = trimmed.IndexOf('"', 1);
            return endQuote > 1 ? trimmed[1..endQuote] : trimmed.Trim('"');
        }

        foreach (var extension in new[] { ".dll", ".exe", ".cpl", ".ocx" })
        {
            var index = trimmed.IndexOf(extension, StringComparison.OrdinalIgnoreCase);
            if (index >= 0)
            {
                return trimmed[..(index + extension.Length)];
            }
        }

        return trimmed;
    }

    private bool JudgeOsVersion(XElement element)
    {
        foreach (var versionElement in element.Elements("OSVersion"))
        {
            if (!Version.TryParse(versionElement.Value.Trim(), out var version))
            {
                continue;
            }

            var compare = versionElement.Attribute("Compare")?.Value?.Trim() ?? ">=";
            var current = Environment.OSVersion.Version.CompareTo(version);
            var matched = compare switch
            {
                ">" => current > 0,
                "<" => current < 0,
                "=" => current == 0,
                ">=" => current >= 0,
                "<=" => current <= 0,
                _ => true
            };

            if (!matched)
            {
                return false;
            }
        }

        return true;
    }

    private bool JudgeFileExists(XElement element)
    {
        foreach (var fileElement in element.Elements("FileExists"))
        {
            var candidate = ExpandPath(fileElement.Value.Trim());
            if (!File.Exists(candidate))
            {
                return false;
            }
        }

        return true;
    }

    private string? ResolveEnhanceShellDisplayName(XElement itemElement)
    {
        var valueElements = itemElement
            .Element("Value")?
            .Elements()
            .Where(static element => element.Attribute("MUIVerb") is not null)
            .ToArray() ?? [];

        var preferredCulture = GetPreferredDictionaryCulture();
        var preferred = valueElements.FirstOrDefault(element => HasCulture(element, preferredCulture));
        var withoutCulture = valueElements.FirstOrDefault(static element => element.Element("Culture") is null);
        var fallback = valueElements.FirstOrDefault();
        var text = GetMuiVerb(preferred ?? withoutCulture ?? fallback);
        return string.IsNullOrWhiteSpace(text)
            ? itemElement.Attribute("KeyName")?.Value?.Trim()
            : ResolveResourceString(text);
    }

    private string? ResolveEnhanceShellIcon(XElement itemElement)
    {
        var valueElements = itemElement
            .Element("Value")?
            .Elements()
            .Where(static element => element.Attribute("Icon") is not null)
            .ToArray() ?? [];

        var preferredCulture = GetPreferredDictionaryCulture();
        var iconElement = valueElements.FirstOrDefault(element => HasCulture(element, preferredCulture))
            ?? valueElements.FirstOrDefault(static element => element.Element("Culture") is null)
            ?? valueElements.FirstOrDefault();
        var explicitIcon = iconElement?.Attribute("Icon")?.Value?.Trim();
        if (!string.IsNullOrWhiteSpace(explicitIcon))
        {
            return explicitIcon;
        }

        var commandElement = itemElement.Element("SubKey")?.Element("Command");
        if (commandElement is null)
        {
            return null;
        }

        var defaultCommand = commandElement.Attribute("Default")?.Value?.Trim();
        if (!string.IsNullOrWhiteSpace(defaultCommand))
        {
            var commandIcon = ExtractCommandExecutable(defaultCommand);
            if (!string.IsNullOrWhiteSpace(commandIcon))
            {
                return commandIcon;
            }
        }

        var fileName = commandElement.Element("FileName")?.Value?.Trim();
        if (!string.IsNullOrWhiteSpace(fileName))
        {
            return ExpandPath(fileName);
        }

        return null;
    }

    private string? ExtractCommandExecutable(string command)
    {
        var expanded = ExpandPath(command);
        if (string.IsNullOrWhiteSpace(expanded))
        {
            return null;
        }

        if (File.Exists(expanded))
        {
            return expanded;
        }

        if (expanded.StartsWith('"'))
        {
            var endQuote = expanded.IndexOf('"', 1);
            if (endQuote > 1)
            {
                var quotedPath = expanded[1..endQuote];
                if (File.Exists(quotedPath))
                {
                    return quotedPath;
                }
            }
        }

        foreach (var extension in new[] { ".exe", ".dll", ".cpl", ".msc", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".hta" })
        {
            var index = expanded.IndexOf(extension, StringComparison.OrdinalIgnoreCase);
            if (index >= 0)
            {
                var candidate = expanded[..(index + extension.Length)].Trim('"', ' ');
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private string? ResolveTip(XElement itemElement)
    {
        return ResolveText(itemElement.Elements("Tip"));
    }

    private string? ResolveText(IEnumerable<XElement> elements)
    {
        var preferredCulture = GetPreferredDictionaryCulture();

        foreach (var element in elements)
        {
            var culture = element.Element("Culture")?.Value?.Trim();
            if (string.Equals(culture, preferredCulture, StringComparison.OrdinalIgnoreCase))
            {
                return ResolveResourceString(GetElementValue(element));
            }
        }

        var withoutCulture = elements.FirstOrDefault(element => element.Element("Culture") is null);
        if (withoutCulture is not null)
        {
            return ResolveResourceString(GetElementValue(withoutCulture));
        }

        return elements
            .Select(GetElementValue)
            .Select(ResolveResourceString)
            .FirstOrDefault(static value => !string.IsNullOrWhiteSpace(value));
    }

    private static string? ResolveResourceString(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        var source = value.Trim();
        if (!source.StartsWith('@'))
        {
            return EnhanceMenuTextSanitizer.StripMenuAcceleratorAmpersands(source);
        }

        var buffer = new char[1024];
        var hr = SHLoadIndirectString(source, buffer, buffer.Length, nint.Zero);
        if (hr != 0)
        {
            return source;
        }

        var resolved = new string(buffer).TrimEnd('\0').Trim();
        return string.IsNullOrWhiteSpace(resolved) ? source : resolved;
    }

    private string GetPreferredDictionaryCulture()
    {
        return _localization.CurrentCultureName;
    }

    private static bool HasCulture(XElement element, string cultureName)
    {
        return string.Equals(element.Element("Culture")?.Value?.Trim(), cultureName, StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetMuiVerb(XElement? element)
    {
        var value = element?.Attribute("MUIVerb")?.Value;
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string? GetElementValue(XElement element)
    {
        var attr = element.Attribute("Value")?.Value;
        if (!string.IsNullOrWhiteSpace(attr))
        {
            return attr.Trim();
        }

        return element.Nodes()
            .OfType<XText>()
            .Select(static node => node.Value.Trim())
            .FirstOrDefault(static value => !string.IsNullOrWhiteSpace(value));
    }

    private static RuleValueEditorKind ResolveEditorKind(XElement itemElement)
    {
        if (itemElement.Element("IsNumberItem") is not null)
        {
            return RuleValueEditorKind.Number;
        }

        if (itemElement.Element("IsStringItem") is not null)
        {
            return RuleValueEditorKind.String;
        }

        return RuleValueEditorKind.Boolean;
    }

    private static RegistryValueKind ParseRegistryValueKind(string? rawKind)
    {
        return rawKind?.Trim().ToUpperInvariant() switch
        {
            "REG_SZ" => RegistryValueKind.String,
            "REG_BINARY" => RegistryValueKind.Binary,
            "REG_QWORD" => RegistryValueKind.QWord,
            "REG_MULTI_SZ" => RegistryValueKind.MultiString,
            "REG_EXPAND_SZ" => RegistryValueKind.ExpandString,
            _ => RegistryValueKind.DWord
        };
    }

    private static int ParseInt(string? raw, int fallback)
    {
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
    }

    private static string? ResolveRegistryPath(string? groupPath, string? rulePath)
    {
        if (string.IsNullOrWhiteSpace(rulePath))
        {
            return groupPath;
        }

        if (rulePath.StartsWith('\\'))
        {
            return $"{groupPath}{rulePath}";
        }

        return rulePath;
    }

    private bool RegistryPathExists(string fullPath)
    {
        try
        {
            var normalized = ExpandPath(fullPath).Replace('/', '\\');
            var separatorIndex = normalized.IndexOf('\\');
            var root = separatorIndex >= 0 ? normalized[..separatorIndex] : normalized;
            var subPath = separatorIndex >= 0 ? normalized[(separatorIndex + 1)..] : string.Empty;

            using var registryRoot = OpenRegistryRoot(root);
            using var key = registryRoot?.OpenSubKey(subPath, writable: false);
            return key is not null;
        }
        catch
        {
            return false;
        }
    }

    private RegistryKey? OpenRegistryRoot(string root)
    {
        switch (root.ToUpperInvariant())
        {
            case "HKEY_CLASSES_ROOT":
            case "HKCR":
#if CONTEXTMENUMGR_IN_PROCESS
                if (_portableUser is not null) return _portableUser.OpenClassesRoot(RegistryView.Default);
#endif
                return RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Default);
            case "HKEY_CURRENT_USER":
            case "HKCU":
#if CONTEXTMENUMGR_IN_PROCESS
                if (_portableUser is not null) return _portableUser.OpenUserHive();
#endif
                return RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
            case "HKEY_LOCAL_MACHINE":
            case "HKLM":
                return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Default);
            case "HKEY_USERS":
            case "HKU":
                return RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Default);
            default:
                return null;
        }
    }

    private RegistryKey OpenClassesRoot()
    {
#if CONTEXTMENUMGR_IN_PROCESS
        if (_portableUser is not null) return _portableUser.OpenClassesRoot(RegistryView.Default);
#endif
        return RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Default);
    }

    private string ExpandPath(string path)
    {
#if CONTEXTMENUMGR_IN_PROCESS
        if (_portableUser is not null) return _portableUser.ExpandEnvironmentVariables(path);
#endif
        return Environment.ExpandEnvironmentVariables(path);
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int SHLoadIndirectString(
        string pszSource,
        char[] pszOutBuf,
        int cchOutBuf,
        nint ppvReserved);
}
