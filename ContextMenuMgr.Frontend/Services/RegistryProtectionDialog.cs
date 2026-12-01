using ContextMenuMgr.Contracts;
using ContextMenuMgr.Frontend.Views.Pages;
using Wpf.Ui;

namespace ContextMenuMgr.Frontend.Services;

public static class RegistryProtectionDialog
{
    public static bool IsRegistryProtectionError(Exception ex)
    {
        return ex is BackendRequestException backendEx
               && string.Equals(
                   backendEx.ErrorCode,
                   PipeErrorCodes.RegistryWriteProtectionEnabled,
                   StringComparison.Ordinal);
    }

    public static async Task ShowAsync(LocalizationService localization)
    {
        await FrontendMessageBox.ShowInfoAsync(
            localization.Translate("RegistryProtectionBlocksEditMessage"),
            localization.Translate("RegistryProtectionBlocksEditTitle"),
            localization.Translate("RegistryProtectionOpenSettingsText"));

        NavigateToSettings();
    }

    private static void NavigateToSettings()
    {
        if (System.Windows.Application.Current is not App app)
        {
            return;
        }

        var navigationService = app.TryGetService<INavigationService>();
        navigationService?.Navigate(typeof(SettingsPage));
    }
}
