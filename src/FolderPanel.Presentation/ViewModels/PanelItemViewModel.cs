using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FolderPanel.Core.Models;

namespace FolderPanel.Presentation.ViewModels;

/// <summary>
/// ViewModel for a single item or virtual folder displayed inside the quick-access panel.
/// </summary>
public sealed partial class PanelItemViewModel : ObservableObject
{
    public Guid Id { get; }
    public Guid? ParentFolderId { get; }
    public string SourcePath { get; }
    public PanelItemType Type { get; }
    public int Order { get; }

    public bool IsGroup => Type == PanelItemType.Group;
    public bool IsNotGroup => !IsGroup;
    public bool CanMoveToRoot => ParentFolderId.HasValue;

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomIcon))]
    private string? _customIconPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TileOpacity))]
    [NotifyPropertyChangedFor(nameof(ToolTipText))]
    [NotifyPropertyChangedFor(nameof(ShowMissingBadge))]
    private bool _pathExists;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TileOpacity))]
    private bool _isDraggingSource;

    [ObservableProperty]
    private bool _isFolderDropTarget;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChildCountBadge))]
    [NotifyPropertyChangedFor(nameof(ToolTipText))]
    private int _childCount;

    [ObservableProperty]
    private ImageSource? _icon;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreviewIcons))]
    private IReadOnlyList<ImageSource> _previewIcons;

    public bool HasPreviewIcons => IsGroup && PreviewIcons.Count > 0;
    public bool HasCustomIcon => !string.IsNullOrWhiteSpace(CustomIconPath);
    public bool ShowMissingBadge => !IsGroup && !PathExists;
    public bool ShowChildCountBadge => IsGroup && ChildCount > 0;
    public double TileOpacity => IsDraggingSource ? 0.25 : (IsGroup || PathExists ? 1.0 : 0.45);
    public string PrimaryActionText => IsGroup ? "Открыть папку" : "Открыть";
    public string RemoveActionText => IsGroup ? "Удалить папку" : "Удалить с панели";

    public string TypeDisplayName => Type switch
    {
        PanelItemType.Group => "Папка панели",
        PanelItemType.Folder => "Папка Windows",
        PanelItemType.Executable => "Программа (.exe)",
        PanelItemType.Shortcut => "Ярлык (.lnk)",
        PanelItemType.Application => "Приложение",
        PanelItemType.Game => "Игра",
        _ => "Файл"
    };

    public string ToolTipText => IsGroup
        ? $"{Title}\n{TypeDisplayName} (элементов: {ChildCount})"
        : PathExists
            ? $"{Title}\n{TypeDisplayName}\n{SourcePath}"
            : $"{Title}\n⚠ Путь не найден:\n{SourcePath}";

    public IRelayCommand LaunchCommand { get; }
    public IAsyncRelayCommand RenameCommand { get; }
    public IAsyncRelayCommand ChangeIconCommand { get; }
    public IAsyncRelayCommand ResetIconCommand { get; }
    public IRelayCommand OpenLocationCommand { get; }
    public IAsyncRelayCommand MoveToRootCommand { get; }
    public IAsyncRelayCommand RemoveCommand { get; }

    public PanelItemViewModel(
        PanelItemModel model,
        bool pathExists,
        int childCount,
        ImageSource? icon,
        IReadOnlyList<ImageSource>? previewIcons,
        Action<PanelItemViewModel> launchAction,
        Func<PanelItemViewModel, Task> renameAction,
        Func<PanelItemViewModel, Task> changeIconAction,
        Func<PanelItemViewModel, Task> resetIconAction,
        Action<PanelItemViewModel> openLocationAction,
        Func<PanelItemViewModel, Task> moveToRootAction,
        Func<PanelItemViewModel, Task> removeAction)
    {
        ArgumentNullException.ThrowIfNull(model);

        Id = model.Id;
        ParentFolderId = model.ParentFolderId;
        SourcePath = model.SourcePath;
        Type = model.Type;
        Order = model.Order;

        _title = model.Title;
        _customIconPath = model.CustomIconPath;
        _pathExists = pathExists;
        _childCount = childCount;
        _icon = icon;
        _previewIcons = previewIcons ?? [];

        LaunchCommand = new RelayCommand(() => launchAction(this));
        RenameCommand = new AsyncRelayCommand(() => renameAction(this));
        ChangeIconCommand = new AsyncRelayCommand(() => changeIconAction(this));
        ResetIconCommand = new AsyncRelayCommand(() => resetIconAction(this));
        OpenLocationCommand = new RelayCommand(() => openLocationAction(this));
        MoveToRootCommand = new AsyncRelayCommand(() => moveToRootAction(this));
        RemoveCommand = new AsyncRelayCommand(() => removeAction(this));
    }

    partial void OnTitleChanged(string value) => OnPropertyChanged(nameof(ToolTipText));
}
