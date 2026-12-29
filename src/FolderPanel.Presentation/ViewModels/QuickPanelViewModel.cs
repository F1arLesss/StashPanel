using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FolderPanel.Application.Services;
using FolderPanel.Core.Models;
using FolderPanel.Presentation.Services;

namespace FolderPanel.Presentation.ViewModels;

/// <summary>
/// ViewModel for the single universal floating quick-access panel.
/// </summary>
public sealed partial class QuickPanelViewModel : ObservableObject
{
    private readonly Action _onSettingsChanged;
    private readonly Action<bool> _onHotkeysEnabledChanged;
    private readonly Action<bool> _onStartWithWindowsChanged;
    private readonly Action<AppThemeInfo> _onThemeChanged;
    private readonly Func<Task> _addFilesAction;
    private readonly Func<Task> _addFolderShortcutAction;
    private readonly Func<Task> _createGroupAction;
    private readonly Func<IEnumerable<string>, Task> _addDroppedPathsAction;
    private readonly Func<Guid, Guid?, Task> _moveItemToFolderAction;
    private readonly Func<Guid, Guid, Task> _reorderItemAction;
    private readonly Func<Guid, Guid, Task> _createFolderFromItemsAction;
    private readonly Func<IReadOnlyCollection<Guid>, Task> _launchSelectedAction;
    private readonly Func<IReadOnlyCollection<Guid>, Task> _groupSelectedAction;
    private readonly Func<IReadOnlyCollection<Guid>, Task> _moveSelectedToRootAction;
    private readonly Func<IReadOnlyCollection<Guid>, Task> _removeSelectedAction;
    private readonly Func<PanelItemSortMode, Task> _sortItemsAction;
    private readonly Action _navigateUpAction;
    private readonly Action _popupNavigateUpAction;
    private readonly Action _closePopupAction;
    private readonly Action _hideAction;
    private readonly Action _exitAction;
    private bool _suppressNotifications;

    public bool IsSuppressingDeactivate { get; set; }

    public ObservableCollection<PanelItemViewModel> Items { get; } = [];
    public ObservableCollection<PanelItemViewModel> PopupItems { get; } = [];
    public ObservableCollection<BreadcrumbItemViewModel> Breadcrumbs { get; } = [];
    public ObservableCollection<BreadcrumbItemViewModel> PopupBreadcrumbs { get; } = [];
    public ICollectionView FilteredItems { get; }
    public IReadOnlyList<AppThemeInfo> AvailableThemes { get; }

    [ObservableProperty]
    private string _popupFolderTitle = string.Empty;

    [ObservableProperty]
    private bool _isPopupInsideSubfolder;

    [ObservableProperty]
    private bool _isPopupOpen;

    public bool HasNoPopupItems => PopupItems.Count == 0;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInsideFolder))]
    private Guid? _currentFolderId;

    public bool IsInsideFolder => CurrentFolderId.HasValue;

    [ObservableProperty]
    private bool _isSettingsExpanded;

    public bool HasItems => Items.Count > 0;
    public bool HasNoItems => Items.Count == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(HasMultiSelection))]
    [NotifyPropertyChangedFor(nameof(SelectionHintText))]
    [NotifyPropertyChangedFor(nameof(LaunchSelectedText))]
    [NotifyPropertyChangedFor(nameof(GroupSelectedText))]
    [NotifyPropertyChangedFor(nameof(MoveSelectedToRootText))]
    [NotifyPropertyChangedFor(nameof(RemoveSelectedText))]
    private int _selectionCount;

    public bool HasSelection => SelectionCount > 0;
    public bool HasMultiSelection => SelectionCount > 1;
    public string SelectionHintText => $"Выбрано: {SelectionCount}  •  Esc или клик по пустой области — снять выделение";
    public string LaunchSelectedText => $"Открыть выбранные ({SelectionCount})";
    public string GroupSelectedText => $"Создать папку из выбранных ({SelectionCount})";
    public string MoveSelectedToRootText => $"Переместить на главную ({SelectionCount})";
    public string RemoveSelectedText => $"Удалить выбранные ({SelectionCount})";

    [ObservableProperty]
    private double _left;

    [ObservableProperty]
    private double _top;

    [ObservableProperty]
    private double _width;

    [ObservableProperty]
    private double _height;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OpacityPercentText))]
    private double _opacity;

    [ObservableProperty]
    private bool _isTopmost;

    [ObservableProperty]
    private bool _hideOnDeactivate;

    [ObservableProperty]
    private string _hotkeyGesture = UserPreferencesModel.DefaultHotkeyGesture;

    [ObservableProperty]
    private bool _hotkeysEnabled;

    [ObservableProperty]
    private bool _startWithWindows;

    [ObservableProperty]
    private AppThemeInfo? _selectedTheme;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CornerRadiusText))]
    private double _cornerRadius;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GlowPercentText))]
    private double _glowIntensity;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShadowPercentText))]
    private double _shadowIntensity;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ColumnsText))]
    [NotifyPropertyChangedFor(nameof(UseFixedColumns))]
    private int _columns;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ItemSpacingText))]
    private double _itemSpacing;

    public bool UseFixedColumns => Columns > 0;
    public string OpacityPercentText => $"{Math.Round(Opacity * 100)}%";
    public string CornerRadiusText => $"{Math.Round(CornerRadius)} px";
    public string GlowPercentText => $"{Math.Round(GlowIntensity * 100)}%";
    public string ShadowPercentText => $"{Math.Round(ShadowIntensity * 100)}%";
    public string ColumnsText => Columns == 0 ? "Авто" : Columns.ToString();
    public string ItemSpacingText => $"{Math.Round(ItemSpacing)} px";

    public IAsyncRelayCommand AddFilesCommand { get; }
    public IAsyncRelayCommand AddFolderCommand { get; }
    public IAsyncRelayCommand CreateGroupCommand { get; }
    public IRelayCommand NavigateUpCommand { get; }
    public IRelayCommand PopupNavigateUpCommand { get; }
    public IRelayCommand ClosePopupCommand { get; }
    public IAsyncRelayCommand SortByNameAscCommand { get; }
    public IAsyncRelayCommand SortByNameDescCommand { get; }
    public IAsyncRelayCommand SortFoldersFirstCommand { get; }
    public IAsyncRelayCommand SortByTypeCommand { get; }
    public IRelayCommand HideCommand { get; }
    public IRelayCommand ExitCommand { get; }
    public IAsyncRelayCommand LaunchSelectedCommand { get; }
    public IAsyncRelayCommand GroupSelectedCommand { get; }
    public IAsyncRelayCommand MoveSelectedToRootCommand { get; }
    public IAsyncRelayCommand RemoveSelectedCommand { get; }
    public IRelayCommand ClearSelectionCommand { get; }

    public QuickPanelViewModel(
        IReadOnlyList<AppThemeInfo> availableThemes,
        Action onSettingsChanged,
        Action<bool> onHotkeysEnabledChanged,
        Action<bool> onStartWithWindowsChanged,
        Action<AppThemeInfo> onThemeChanged,
        Func<Task> addFilesAction,
        Func<Task> addFolderShortcutAction,
        Func<Task> createGroupAction,
        Func<IEnumerable<string>, Task> addDroppedPathsAction,
        Func<Guid, Guid?, Task> moveItemToFolderAction,
        Func<Guid, Guid, Task> reorderItemAction,
        Func<Guid, Guid, Task> createFolderFromItemsAction,
        Func<IReadOnlyCollection<Guid>, Task> launchSelectedAction,
        Func<IReadOnlyCollection<Guid>, Task> groupSelectedAction,
        Func<IReadOnlyCollection<Guid>, Task> moveSelectedToRootAction,
        Func<IReadOnlyCollection<Guid>, Task> removeSelectedAction,
        Func<PanelItemSortMode, Task> sortItemsAction,
        Action navigateUpAction,
        Action popupNavigateUpAction,
        Action closePopupAction,
        Action hideAction,
        Action exitAction)
    {
        AvailableThemes = availableThemes;
        _onSettingsChanged = onSettingsChanged;
        _onHotkeysEnabledChanged = onHotkeysEnabledChanged;
        _onStartWithWindowsChanged = onStartWithWindowsChanged;
        _onThemeChanged = onThemeChanged;
        _addFilesAction = addFilesAction;
        _addFolderShortcutAction = addFolderShortcutAction;
        _createGroupAction = createGroupAction;
        _addDroppedPathsAction = addDroppedPathsAction;
        _moveItemToFolderAction = moveItemToFolderAction;
        _reorderItemAction = reorderItemAction;
        _createFolderFromItemsAction = createFolderFromItemsAction;
        _launchSelectedAction = launchSelectedAction;
        _groupSelectedAction = groupSelectedAction;
        _moveSelectedToRootAction = moveSelectedToRootAction;
        _removeSelectedAction = removeSelectedAction;
        _sortItemsAction = sortItemsAction;
        _navigateUpAction = navigateUpAction;
        _popupNavigateUpAction = popupNavigateUpAction;
        _closePopupAction = closePopupAction;
        _hideAction = hideAction;
        _exitAction = exitAction;

        FilteredItems = CollectionViewSource.GetDefaultView(Items);
        FilteredItems.Filter = FilterItem;

        Items.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(HasNoItems));
        };

        PopupItems.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasNoPopupItems));
        };

        AddFilesCommand = new AsyncRelayCommand(() => _addFilesAction());
        AddFolderCommand = new AsyncRelayCommand(() => _addFolderShortcutAction());
        CreateGroupCommand = new AsyncRelayCommand(() => _createGroupAction());
        NavigateUpCommand = new RelayCommand(() => _navigateUpAction());
        PopupNavigateUpCommand = new RelayCommand(() => _popupNavigateUpAction());
        ClosePopupCommand = new RelayCommand(() => _closePopupAction());
        SortByNameAscCommand = new AsyncRelayCommand(() => _sortItemsAction(PanelItemSortMode.NameAscending));
        SortByNameDescCommand = new AsyncRelayCommand(() => _sortItemsAction(PanelItemSortMode.NameDescending));
        SortFoldersFirstCommand = new AsyncRelayCommand(() => _sortItemsAction(PanelItemSortMode.FoldersFirst));
        SortByTypeCommand = new AsyncRelayCommand(() => _sortItemsAction(PanelItemSortMode.Type));
        HideCommand = new RelayCommand(() => _hideAction());
        ExitCommand = new RelayCommand(() => _exitAction());
        LaunchSelectedCommand = new AsyncRelayCommand(() => _launchSelectedAction(GetSelectedIds()));
        GroupSelectedCommand = new AsyncRelayCommand(() => _groupSelectedAction(GetSelectedIds()));
        MoveSelectedToRootCommand = new AsyncRelayCommand(() => _moveSelectedToRootAction(GetSelectedIds()));
        RemoveSelectedCommand = new AsyncRelayCommand(() => _removeSelectedAction(GetSelectedIds()));
        ClearSelectionCommand = new RelayCommand(ClearSelection);
    }

    public IReadOnlyList<Guid> GetSelectedIds()
    {
        var source = IsPopupOpen ? PopupItems : Items;
        return source.Where(i => i.IsSelected).Select(i => i.Id).ToList();
    }

    public void ToggleSelection(PanelItemViewModel item)
    {
        item.IsSelected = !item.IsSelected;
        UpdateSelectionCount();
    }

    public void ClearSelection()
    {
        foreach (var item in Items)
        {
            item.IsSelected = false;
        }

        foreach (var item in PopupItems)
        {
            item.IsSelected = false;
        }

        SelectionCount = 0;
    }

    public void SelectAllInCurrentView()
    {
        var source = IsPopupOpen ? PopupItems : Items;
        foreach (var item in source)
        {
            item.IsSelected = true;
        }

        UpdateSelectionCount();
    }

    public void UpdateSelectionCount()
    {
        var source = IsPopupOpen ? PopupItems : Items;
        SelectionCount = source.Count(i => i.IsSelected);
    }

    public void LoadFromPreferences(UserPreferencesModel prefs, double resolvedLeft, double resolvedTop, bool startWithWindows)
    {
        _suppressNotifications = true;
        Left = resolvedLeft;
        Top = resolvedTop;
        Width = prefs.Width;
        Height = prefs.Height;
        Opacity = prefs.Opacity;
        IsTopmost = prefs.IsTopmost;
        HideOnDeactivate = prefs.HideOnDeactivate;
        HotkeyGesture = prefs.HotkeyGesture;
        HotkeysEnabled = prefs.HotkeysEnabled;
        StartWithWindows = startWithWindows;
        CornerRadius = prefs.CornerRadius;
        GlowIntensity = prefs.GlowIntensity;
        ShadowIntensity = prefs.ShadowIntensity;
        Columns = prefs.Columns;
        ItemSpacing = prefs.ItemSpacing;
        SelectedTheme = AvailableThemes.FirstOrDefault(t => t.Id == prefs.ThemeId)
            ?? AvailableThemes.FirstOrDefault();
        _suppressNotifications = false;
    }

    public void ApplyToPreferences(UserPreferencesModel prefs)
    {
        prefs.Left = Left;
        prefs.Top = Top;
        prefs.Width = Width;
        prefs.Height = Height;
        prefs.Opacity = Math.Clamp(Opacity, UserPreferencesModel.MinOpacity, UserPreferencesModel.MaxOpacity);
        prefs.IsTopmost = IsTopmost;
        prefs.HideOnDeactivate = HideOnDeactivate;
        prefs.HotkeyGesture = HotkeyGesture;
        prefs.HotkeysEnabled = HotkeysEnabled;
        prefs.StartWithWindows = StartWithWindows;
        prefs.CornerRadius = CornerRadius;
        prefs.GlowIntensity = GlowIntensity;
        prefs.ShadowIntensity = ShadowIntensity;
        prefs.Columns = Columns;
        prefs.ItemSpacing = ItemSpacing;
        if (SelectedTheme is not null)
        {
            prefs.ThemeId = SelectedTheme.Id;
        }
    }

    public void SetStartWithWindowsSilently(bool value)
    {
        _suppressNotifications = true;
        StartWithWindows = value;
        _suppressNotifications = false;
    }

    public Task AddDroppedPathsAsync(IEnumerable<string> paths) => _addDroppedPathsAction(paths);
    public Task MoveItemToFolderAsync(Guid itemId, Guid? targetFolderId) => _moveItemToFolderAction(itemId, targetFolderId);
    public Task ReorderItemAsync(Guid draggedItemId, Guid targetItemId) => _reorderItemAction(draggedItemId, targetItemId);
    public Task CreateFolderFromItemsAsync(Guid draggedItemId, Guid targetItemId) => _createFolderFromItemsAction(draggedItemId, targetItemId);

    partial void OnSearchTextChanged(string value) => FilteredItems.Refresh();

    partial void OnLeftChanged(double value) => NotifySettingsChanged();
    partial void OnTopChanged(double value) => NotifySettingsChanged();
    partial void OnWidthChanged(double value) => NotifySettingsChanged();
    partial void OnHeightChanged(double value) => NotifySettingsChanged();
    partial void OnIsTopmostChanged(bool value) => NotifySettingsChanged();
    partial void OnHideOnDeactivateChanged(bool value) => NotifySettingsChanged();
    partial void OnCornerRadiusChanged(double value) => NotifySettingsChanged();
    partial void OnGlowIntensityChanged(double value) => NotifySettingsChanged();
    partial void OnShadowIntensityChanged(double value) => NotifySettingsChanged();
    partial void OnColumnsChanged(int value) => NotifySettingsChanged();
    partial void OnItemSpacingChanged(double value) => NotifySettingsChanged();

    partial void OnOpacityChanged(double value)
    {
        var clamped = Math.Clamp(value, UserPreferencesModel.MinOpacity, UserPreferencesModel.MaxOpacity);
        if (Math.Abs(clamped - value) > 0.0001)
        {
            Opacity = clamped;
            return;
        }

        NotifySettingsChanged();
    }

    partial void OnHotkeysEnabledChanged(bool value)
    {
        if (!_suppressNotifications)
        {
            _onHotkeysEnabledChanged(value);
        }
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (!_suppressNotifications)
        {
            _onStartWithWindowsChanged(value);
        }
    }

    partial void OnSelectedThemeChanged(AppThemeInfo? value)
    {
        if (!_suppressNotifications && value is not null)
        {
            _onThemeChanged(value);
        }
    }

    private void NotifySettingsChanged()
    {
        if (!_suppressNotifications)
        {
            _onSettingsChanged();
        }
    }

    private bool FilterItem(object item)
    {
        if (string.IsNullOrWhiteSpace(SearchText))
        {
            return true;
        }

        if (item is PanelItemViewModel panelItem)
        {
            return panelItem.Title.Contains(SearchText.Trim(), StringComparison.CurrentCultureIgnoreCase);
        }

        return false;
    }
}
