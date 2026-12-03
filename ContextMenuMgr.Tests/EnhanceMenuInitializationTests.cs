using ContextMenuMgr.Frontend.Services;
using ContextMenuMgr.Frontend.ViewModels;
using Microsoft.Win32;
using Xunit;

namespace ContextMenuMgr.Tests;

public sealed class EnhanceMenuInitializationTests
{
    [Fact]
    public void ExistingRegistration_InitializesAndRefreshesWithoutStartingMutation()
    {
        var className = "ContextMenuMgr.Tests.Enhance-" + Guid.NewGuid().ToString("N");
        var path = @"Software\Classes\" + className;
        var directory = Path.Combine(Path.GetTempPath(), className);
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(path + @"\shell\TestVerb")) { }
            var settings = new FrontendSettingsService(null, Path.Combine(directory, "settings.json"));
            var localization = new LocalizationService(settings);
            var rules = new EnhanceMenuRuleService(null!, localization);
            var definition = new EnhanceMenuItemDefinition("HKCR\\" + className,
                "Test", "Shell", "TestVerb", null, null, null, "<Item KeyName=\"TestVerb\" />");
            using var item = new EnhanceMenuItemViewModel(definition, null, localization, rules, new IconPreviewService());
            Assert.True(item.IsEnabled);
            Assert.False(item.IsBusy);
            Registry.CurrentUser.DeleteSubKeyTree(path);
            item.RefreshState();
            Assert.False(item.IsEnabled);
            Assert.False(item.IsBusy);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, false);
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
}
