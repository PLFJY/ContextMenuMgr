using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ContextMenuMgr.Contracts;
using ContextMenuMgr.Frontend.Services;

namespace ContextMenuMgr.Frontend.ViewModels;

public partial class FileTypeBatchActionGroup : ObservableObject
{
    private readonly LocalizationService _localization;

    public FileTypeBatchActionGroup(string identity, string name, FileTypeBatchMatchKind matchKind,
        IReadOnlyList<FileTypeBatchRegistration> registrations, string evidence, LocalizationService localization)
    {
        Identity = identity;
        Name = name;
        MatchKind = matchKind;
        Registrations = registrations;
        Evidence = evidence;
        _localization = localization;
    }

    public string Identity { get; }
    public string Name { get; }
    public string Evidence { get; }
    public FileTypeBatchMatchKind MatchKind { get; }
    public IReadOnlyList<FileTypeBatchRegistration> Registrations { get; }
    public int Count => Registrations.Count;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExpansionActionText))]
    public partial bool IsExpanded { get; set; }

    public string ExpansionActionText => _localization.Translate(IsExpanded ? "ApplicationGroupCollapse" : "ApplicationGroupExpand");

    [RelayCommand]
    private void ToggleExpansion() => IsExpanded = !IsExpanded;
}

public partial class FileTypeBatchRegistration : ObservableObject
{
    public FileTypeBatchRegistration(ContextMenuItemViewModel item, bool included, string evidence)
    {
        Item = item;
        IsIncluded = included;
        Evidence = evidence;
    }

    public ContextMenuItemViewModel Item { get; }

    public string Evidence { get; }

    [ObservableProperty]
    public partial bool IsIncluded { get; set; }
}
