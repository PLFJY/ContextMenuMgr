using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using MessageBox = Wpf.Ui.Controls.MessageBox;
using MessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;

namespace ContextMenuMgr.Frontend.Services;

/// <summary>
/// Represents the frontend Message Box.
/// </summary>
public static class FrontendMessageBox
{
    /// <summary>
    /// Shows info Async.
    /// </summary>
    public static async Task ShowInfoAsync(
        string message,
        string title,
        string? closeButtonText = null)
    {
        var owner = Application.Current?.MainWindow is { IsVisible: true } visibleOwner ? visibleOwner : null;
        var previousFocusedElement = ClearFocusAndGetPrevious(owner);
        var messageBox = new MessageBox
        {
            Title = title,
            Content = message,
            Owner = owner,
            CloseButtonText = closeButtonText ?? Translate("DialogClose"),
            CloseButtonIcon = new SymbolIcon(SymbolRegular.Dismiss24)
        };

        await ShowManagedAsync(messageBox, owner);
        await ClearDialogFocusAsync(owner, previousFocusedElement);
    }

    /// <summary>
    /// Shows error Async.
    /// </summary>
    public static async Task ShowErrorAsync(
        string message,
        string title,
        string? closeButtonText = null)
    {
        var owner = Application.Current?.MainWindow is { IsVisible: true } visibleOwner ? visibleOwner : null;
        var previousFocusedElement = ClearFocusAndGetPrevious(owner);
        var messageBox = new MessageBox
        {
            Title = title,
            Content = message,
            Owner = owner,
            CloseButtonText = closeButtonText ?? Translate("DialogClose"),
            CloseButtonIcon = new SymbolIcon(SymbolRegular.Dismiss24)
        };

        await ShowManagedAsync(messageBox, owner);
        await ClearDialogFocusAsync(owner, previousFocusedElement);
    }

    /// <summary>
    /// Shows confirm Async.
    /// </summary>
    public static async Task<bool> ShowConfirmAsync(
        string message,
        string title,
        string? primaryButtonText = null,
        string? closeButtonText = null)
    {
        var owner = Application.Current?.MainWindow is { IsVisible: true } visibleOwner ? visibleOwner : null;
        var previousFocusedElement = ClearFocusAndGetPrevious(owner);
        var messageBox = new MessageBox
        {
            Title = title,
            Content = message,
            Owner = owner,
            PrimaryButtonText = primaryButtonText ?? Translate("DialogConfirm"),
            PrimaryButtonIcon = new SymbolIcon(SymbolRegular.Checkmark24),
            CloseButtonText = closeButtonText ?? Translate("DialogCancel"),
            CloseButtonIcon = new SymbolIcon(SymbolRegular.Dismiss24)
        };

        var result = await ShowManagedAsync(messageBox, owner) == MessageBoxResult.Primary;
        await ClearDialogFocusAsync(owner, previousFocusedElement);
        return result;
    }

    internal static async Task ShowDiagnosticAsync(string message, string title, string details)
    {
        var owner = Application.Current?.MainWindow is { IsVisible: true } visibleOwner ? visibleOwner : null;
        var content = new System.Windows.Controls.StackPanel { MaxWidth = 560 };
        content.Children.Add(new System.Windows.Controls.TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new System.Windows.Controls.Expander
        {
            Header = Translate("DiagnosticDetails"), Margin = new Thickness(0, 12, 0, 0),
            Content = new Wpf.Ui.Controls.TextBox
            {
                Text = details, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                MaxHeight = 180, VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto
            }
        });
        var dialog = new MessageBox
        {
            Title = title, Content = content, Owner = owner,
            CloseButtonText = Translate("DialogClose"), CloseButtonIcon = new SymbolIcon(SymbolRegular.Dismiss24)
        };
        // WPF-UI fixes Height in its Loaded handler. Restore automatic height after
        // that handler so expanding/collapsing diagnostics remeasures the window.
        dialog.Loaded += (_, _) =>
        {
            dialog.Height = double.NaN;
            dialog.SizeToContent = SizeToContent.Height;
        };
        await ShowManagedAsync(dialog, owner);
    }

    internal static string Translate(string key) => ResolveLocalization()?.Translate(key)
        ?? LocalizationService.TranslateForSystemCulture(key, System.Globalization.CultureInfo.CurrentUICulture);

    private static async Task<MessageBoxResult> ShowManagedAsync(MessageBox dialog, Window? owner)
    {
        var application = Application.Current;
        dialog.ShowInTaskbar = owner is null;
        if (owner is null && ResolveLocalization() is null)
            Wpf.Ui.Appearance.ApplicationThemeManager.ApplySystemTheme(updateAccent: true);
        try { return await dialog.ShowDialogAsync(); }
        finally
        {
            // WPF assigns the first created Window to MainWindow, including an early dialog.
            if (application?.MainWindow == dialog) application.MainWindow = null;
        }
    }

    private static IInputElement? ClearFocusAndGetPrevious(Window? owner)
    {
        var previousFocusedElement = Keyboard.FocusedElement as IInputElement;
        Keyboard.ClearFocus();
        return previousFocusedElement;
    }

    private static async Task ClearDialogFocusAsync(Window? owner, IInputElement? previousFocusedElement)
    {
        if (owner is null)
        {
            Keyboard.ClearFocus();
            return;
        }

        await owner.Dispatcher.InvokeAsync(
            () =>
            {
                Keyboard.ClearFocus();
                if (owner.IsVisible && owner.IsEnabled)
                {
                    owner.Activate();
                    var content = owner.Content as IInputElement;
                    if (content is not null)
                    {
                        content.Focus();
                    }
                }
            },
            DispatcherPriority.Input);
    }

    private static LocalizationService? ResolveLocalization()
    {
        return Application.Current is App app
            ? app.TryGetService<LocalizationService>()
            : null;
    }
}
