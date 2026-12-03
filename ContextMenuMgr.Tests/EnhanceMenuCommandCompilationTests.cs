using System.Diagnostics;
using System.Xml.Linq;
using ContextMenuMgr.Backend.Services;
using Xunit;
using Microsoft.Win32;

namespace ContextMenuMgr.Tests;

public sealed class EnhanceMenuCommandCompilationTests
{
    [Fact]
    public void RegisteredCommandMigration_PreservesMissingCustomDisabledAndUnrelatedData()
    {
        var fixturePath = @"Software\ContextMenuMgr.Tests\Enhance-" + Guid.NewGuid().ToString("N");
        var migration = EnhanceMenuDictionary.GetLegacyEnhanceMenuCommandMigrations()
            .Single(item => item.RegistryPath.Contains("RestartExplorer", StringComparison.Ordinal));
        try
        {
            using var root = Registry.CurrentUser.CreateSubKey(fixturePath);
            Assert.False(EnhanceMenuDictionary.TryMigrateRegisteredCommand(root, migration));
            Assert.Empty(root.GetSubKeyNames());
            using (var command = root.CreateSubKey(migration.RegistryPath))
            {
                command.SetValue("", migration.LegacyCommand + " custom");
                command.SetValue("Unrelated", 42, RegistryValueKind.DWord);
            }
            Assert.False(EnhanceMenuDictionary.TryMigrateRegisteredCommand(root, migration));
            using (var command = root.OpenSubKey(migration.RegistryPath, true)!)
                command.SetValue("", migration.LegacyCommand, RegistryValueKind.ExpandString);
            Assert.False(EnhanceMenuDictionary.TryMigrateRegisteredCommand(root, migration));
            using (var command = root.OpenSubKey(migration.RegistryPath, true)!)
                command.SetValue("", migration.LegacyCommand, RegistryValueKind.String);
            var parentPath = migration.RegistryPath[..migration.RegistryPath.LastIndexOf('\\')];
            using (var parent = root.OpenSubKey(parentPath, true)!)
                parent.SetValue("ProgrammaticAccessOnly", "");
            Assert.True(EnhanceMenuDictionary.TryMigrateRegisteredCommand(root, migration));
            Assert.False(EnhanceMenuDictionary.TryMigrateRegisteredCommand(root, migration));
            using var readBack = root.OpenSubKey(migration.RegistryPath)!;
            Assert.Equal(migration.CurrentCommand, readBack.GetValue(""));
            Assert.Equal(42, readBack.GetValue("Unrelated"));
            using var parentReadBack = root.OpenSubKey(parentPath)!;
            Assert.Contains("ProgrammaticAccessOnly", parentReadBack.GetValueNames());
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(fixturePath, false);
        }
    }

    [Theory]
    [InlineData(@"D:\Downloads\Project Plan v2.docx")]
    [InlineData(@"D:\资料\年度 总结 2026.pdf")]
    [InlineData("D:\\test\\a'b $c `d; & (x) %y%,=#[].txt")]
    public void CopyAsPath_PowerShellReceivesCompleteLiteralPath(string path)
    {
        var command = XDocument.Load(DictionaryPath).Descendants("Item")
            .Single(item => item.Attribute("KeyName")?.Value == "CopyAsPath")
            .Descendants("Command").Single().Attribute("Default")!.Value;
        // Exercise the shipped command's parsing without changing the clipboard.
        var testCommand = command.Replace("[Windows.Clipboard]::SetText(", "[Console]::Write(", StringComparison.Ordinal)
            .Replace("%1", path, StringComparison.Ordinal);
        using var process = Process.Start(new ProcessStartInfo("powershell.exe")
        {
            Arguments = testCommand["powershell.exe ".Length..],
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        });
        Assert.NotNull(process);
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, error);
        Assert.Equal(path, output);
    }

    [Fact]
    public void EnhanceMenuDictionary_ValidatesAfterCommandChanges()
    {
        using var writer = new StringWriter();

        var exitCode = EnhanceMenuDictionary.ValidateEnhanceMenuDictionary(DictionaryPath, "en-US", writer);

        Assert.Equal(0, exitCode);
        Assert.Contains("validation passed", writer.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetHash_UsesNoProfileFileParametersAndKeepsItsInteractiveWindow()
    {
        var item = XDocument.Load(DictionaryPath).Descendants("Item")
            .Single(element => element.Attribute("KeyName")?.Value == "GetHash");
        var command = item.Descendants("Command").Single();
        var compilation = EnhanceMenuDictionary.CompileEnhanceCommandValue(command, "en-US");
        var fileMarker = compilation.Command.IndexOf("-File ", StringComparison.OrdinalIgnoreCase);
        Assert.True(fileMarker >= 0, compilation.Command);
        var pathStart = fileMarker + "-File ".Length;
        var isQuoted = compilation.Command[pathStart] == '"';
        var pathEnd = isQuoted
            ? compilation.Command.IndexOf('"', pathStart + 1)
            : compilation.Command.IndexOf(' ', pathStart);
        if (pathEnd < 0) pathEnd = compilation.Command.Length;
        Assert.True(pathEnd > pathStart, compilation.Command);
        var contentStart = isQuoted ? pathStart + 1 : pathStart;
        var scriptPath = compilation.Command[contentStart..pathEnd];
        var argumentPath = Path.Combine(Path.GetTempPath(), "Enhance Menu argument ' $ " + Guid.NewGuid().ToString("N") + ".txt");
        Directory.CreateDirectory(Path.GetDirectoryName(argumentPath)!);
        File.WriteAllText(argumentPath, "hash input");

        try
        {
            Assert.Contains("-NoProfile", compilation.Command, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("-NoExit", compilation.Command, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("-LiteralPath $p", File.ReadAllText(scriptPath), StringComparison.OrdinalIgnoreCase);

            var startInfo = new ProcessStartInfo(compilation.FileName)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            // The test runner inherits PowerShell 7's module path; Explorer starts Windows PowerShell.
            startInfo.Environment.Remove("PSModulePath");
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-NonInteractive");
            startInfo.ArgumentList.Add("-ExecutionPolicy");
            startInfo.ArgumentList.Add("Bypass");
            startInfo.ArgumentList.Add("-File");
            startInfo.ArgumentList.Add(scriptPath);
            startInfo.ArgumentList.Add(argumentPath);
            using var process = Process.Start(startInfo);
            Assert.NotNull(process);
            process.StandardInput.Close();
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30000))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("GetHash did not exit.");
            }
            var output = await outputTask;
            var error = await errorTask;
            Assert.True(process.ExitCode == 0, error);
            Assert.Contains(argumentPath, output, StringComparison.OrdinalIgnoreCase);
            Assert.True(output.Contains("Algorithm", StringComparison.OrdinalIgnoreCase), output + Environment.NewLine + error);
        }
        finally
        {
            File.Delete(argumentPath);
            if (compilation.GeneratedFileCreated)
            {
                File.Delete(scriptPath);
            }
        }
    }

    [Fact]
    public void LegacyCommandMigration_OnlyMatchesExactKnownValuesAndTargets()
    {
        var migrations = EnhanceMenuDictionary.GetLegacyEnhanceMenuCommandMigrations();
        Assert.Equal(2, migrations.Count);
        foreach (var migration in migrations)
        {
            Assert.Equal(
                migration.CurrentCommand,
                EnhanceMenuDictionary.GetEnhanceCommandMigrationReplacement(migration.RegistryPath, migration.LegacyCommand));
            Assert.Null(EnhanceMenuDictionary.GetEnhanceCommandMigrationReplacement(
                migration.RegistryPath,
                migration.LegacyCommand + " "));
            Assert.Null(EnhanceMenuDictionary.GetEnhanceCommandMigrationReplacement(
                migration.RegistryPath + "-custom",
                migration.LegacyCommand));
        }
    }

    [Fact]
    public void CmdHardening_PreservesIntentionalInteractiveModeAndResolvesSystemTools()
    {
        var items = XDocument.Load(DictionaryPath).Descendants("Item").ToList();
        var restartArguments = items.Single(item => item.Attribute("KeyName")?.Value == "RestartExplorer")
            .Descendants("Arguments").Single().Value;
        var interactiveArguments = items.Single(item => item.Attribute("KeyName")?.Value == "RunasCmd")
            .Descendants("Arguments").Single().Value;
        var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        Assert.StartsWith("/d /c", restartArguments, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("/s /k", interactiveArguments, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/d", restartArguments, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/d", interactiveArguments, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(Path.Combine(windowsDirectory, "System32", "cmd.exe"),
            EnhanceMenuDictionary.CanonicalizeEnhanceCommandDefaultValue("cmd.exe /c exit"),
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(@"C:\Tools\cmd.exe /k", EnhanceMenuDictionary.CanonicalizeEnhanceCommandDefaultValue(@"C:\Tools\cmd.exe /k"));
    }

    private static string DictionaryPath => FindRepositoryFile(Path.Combine("ContextMenuMgr.Frontend", "Resources", "EnhanceMenusDic.xml"));

    private static string FindRepositoryFile(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("Could not find the Enhance Menu dictionary.", relativePath);
    }
}
