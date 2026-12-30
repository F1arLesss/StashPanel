using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using FolderPanel.Application.Services;
using FolderPanel.Core.Abstractions;
using FolderPanel.Core.Models;
using FolderPanel.Presentation.ViewModels;
using FolderPanel.Presentation.Views;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace FolderPanel.Presentation.Services;

/// <summary>
/// Coordinates the single universal floating quick-access panel:
/// Win+Alt+Space toggle, conflict reporting, item/folder actions, monitor handling, and settings persistence.
/// </summary>
public sealed class QuickPanelController
{
    private static readonly Guid GlobalHotkeyOwnerId = new("A7B3F4D2-8C1E-4F90-B2D1-6E3A5C9F0001");

    private readonly IPanelItemService _itemService;
    private readonly IUserPreferencesRepository _preferencesRepository;
    private readonly IGlobalHotkeyService _hotkeyService;
    private readonly IAutoStartService _autoStartService;
    private readonly ThemeService _themeService;
    private readonly ItemIconProvider _iconProvider;
    private readonly ILogger<QuickPanelController> _logger;

    private UserPreferencesModel _preferences = new();
    private PanelWindow? _window;
    private Guid? _popupRootFolderId;
    private Guid? _popupCurrentFolderId;
    private Point _lastAnchorPoint;
    private DateTime _lastPopupDismissUtc = DateTime.MinValue;
    private Guid? _lastDismissedRootFolderId;
    private HwndSource? _hwndSource;
    private CancellationTokenSource? _saveDebounceCts;
    private System.Windows.Threading.DispatcherTimer? _focusWatchdogTimer;
    private int _outsideFocusTicks;
    private bool _isShuttingDown;

    public QuickPanelViewModel ViewModel { get; }

    public QuickPanelController(
        IPanelItemService itemService,
        IUserPreferencesRepository preferencesRepository,
        IGlobalHotkeyService hotkeyService,
        IAutoStartService autoStartService,
        ThemeService themeService,
        ItemIconProvider iconProvider,
        ILogger<QuickPanelController> logger)
    {
        _itemService = itemService;
        _preferencesRepository = preferencesRepository;
        _hotkeyService = hotkeyService;
        _autoStartService = autoStartService;
        _themeService = themeService;
        _iconProvider = iconProvider;
        _logger = logger;

        ViewModel = new QuickPanelViewModel(
            _themeService.AvailableThemes,
            OnSettingsChanged,
            OnHotkeysEnabledChanged,
            OnStartWithWindowsChanged,
            OnThemeChanged,
            AddFilesWithDialogAsync,
            AddFolderShortcutWithDialogAsync,
            CreateGroupWithDialogAsync,
            AddPathsAsync,
            MoveItemToFolderAsync,
            ReorderItemAsync,
            CreateFolderFromItemsAsync,
            LaunchSelectedItemsAsync,
            GroupSelectedItemsAsync,
            MoveSelectedItemsToRootAsync,
            RemoveSelectedItemsAsync,
            SortItemsAsync,
            NavigateUp,
            PopupNavigateUp,
            () => CloseFolderPopup("ClosePopupCommand"),
            () => HidePanel("HideCommand"),
            RequestExitApplication);
    }

    public async Task InitializeAsync()
    {
        _preferences = await _preferencesRepository.LoadAsync();
        _preferences.Width = UserPreferencesModel.DefaultWidth;
        _preferences.Height = UserPreferencesModel.DefaultHeight;
        _preferences.Normalize();

        await _themeService.InitializeAsync();
        await _itemService.LoadAsync();

        var (left, top) = ResolveInitialPosition(_preferences);
        ViewModel.LoadFromPreferences(_preferences, left, top, _autoStartService.IsEnabled());
        RefreshItemsView();

        _window = new PanelWindow(ViewModel);
        _window.PopupFilesDropped += OnPopupFilesDropped;
        _window.Closing += (_, args) =>
        {
            if (!_isShuttingDown)
            {
                args.Cancel = true;
                HidePanel();
            }
        };

        // Ensure window handle exists so WM_HOTKEY is received even while the panel is hidden.
        var hwnd = new WindowInteropHelper(_window).EnsureHandle();
        _hotkeyService.AttachWindowHandle(hwnd);
        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProcHook);

        _hotkeyService.HotkeyPressed += OnGlobalHotkeyPressed;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        _focusWatchdogTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(150)
        };
        _focusWatchdogTimer.Tick += OnFocusWatchdogTick;

        if (_preferences.HotkeysEnabled)
        {
            TryRegisterGlobalHotkey(showWarningOnConflict: true);
        }

        ShowPanel();
        _logger.LogInformation("QuickPanelController initialized. Hotkey: {Gesture}, Enabled: {Enabled}.",
            _preferences.HotkeyGesture, _preferences.HotkeysEnabled);
    }

    public void TogglePanel()
    {
        if (_window is null)
        {
            return;
        }

        if (_window.IsVisible)
        {
            HidePanel();
        }
        else
        {
            ShowPanel();
        }
    }

    public void ShowPanel()
    {
        if (_window is null)
        {
            return;
        }

        ClampCurrentPositionToVirtualScreen();
        RefreshItemStatuses();

        _outsideFocusTicks = 0;
        _window.Topmost = ViewModel.IsTopmost;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        _window.PlayShowAnimation();
        _window.Activate();
        _focusWatchdogTimer?.Start();
    }

    public void HidePanel() => HidePanel("Direct");

    public void HidePanel(string reason)
    {
        _focusWatchdogTimer?.Stop();
        _outsideFocusTicks = 0;

        CloseFolderPopup("HidePanel");

        if (_window is null || !_window.IsVisible)
        {
            return;
        }

        _logger.LogInformation("HidePanel({Reason}) hiding main panel.", reason);
        _window.CancelActiveDragIfNeeded();
        _window.Topmost = false;

        _window.PlayHideAnimation(() =>
        {
            _window?.Hide();
            _ = SavePreferencesNowAsync();
        });
    }

    private void OnFocusWatchdogTick(object? sender, EventArgs e)
    {
        if (_isShuttingDown ||
            _window is null ||
            !_window.IsVisible ||
            !ViewModel.HideOnDeactivate ||
            ViewModel.IsSuppressingDeactivate)
        {
            _outsideFocusTicks = 0;
            return;
        }

        var fgHwnd = GetForegroundWindow();
        if (fgHwnd == IntPtr.Zero)
        {
            return;
        }

        _ = GetWindowThreadProcessId(fgHwnd, out var fgPid);
        if (fgPid == (uint)Environment.ProcessId)
        {
            _outsideFocusTicks = 0;
            return;
        }

        // Two consecutive ticks (~300ms) outside our process guarantees the panel can never
        // stay stuck topmost over another app even if a Win32/WPF Deactivated event was missed.
        _outsideFocusTicks++;
        if (_outsideFocusTicks >= 2)
        {
            _outsideFocusTicks = 0;
            HidePanel($"WatchdogOutsideFocus(fgPid={fgPid})");
        }
    }

    public async Task ShutdownAsync()
    {
        _isShuttingDown = true;
        _focusWatchdogTimer?.Stop();
        CloseFolderPopup();

        _hotkeyService.HotkeyPressed -= OnGlobalHotkeyPressed;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _hotkeyService.UnregisterAll();

        _saveDebounceCts?.Cancel();
        _saveDebounceCts?.Dispose();
        _saveDebounceCts = null;

        await SavePreferencesNowAsync();

        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProcHook);
            _hwndSource = null;
        }

        _hotkeyService.Dispose();

        if (_window is not null)
        {
            _window.Close();
            _window = null;
        }

        _logger.LogInformation("QuickPanelController shut down cleanly.");
    }

    private void RequestExitApplication()
    {
        System.Windows.Application.Current?.Shutdown();
    }

    private void TryRegisterGlobalHotkey(bool showWarningOnConflict)
    {
        if (!_hotkeyService.Register(GlobalHotkeyOwnerId, _preferences.HotkeyGesture, out var error))
        {
            _logger.LogWarning("Global hotkey '{Gesture}' conflict: {Error}", _preferences.HotkeyGesture, error);
            if (showWarningOnConflict)
            {
                MessageBox.Show(
                    $"{error}\n\nВы можете скрыть или открыть панель вручную, либо освободить сочетание «{_preferences.HotkeyGesture}» в другой программе.",
                    "StashPanel — Конфликт горячей клавиши",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
    }

    private void OnGlobalHotkeyPressed(Guid ownerId)
    {
        if (ownerId != GlobalHotkeyOwnerId)
        {
            return;
        }

        System.Windows.Application.Current?.Dispatcher.InvokeAsync(TogglePanel);
    }

    private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_hotkeyService.ProcessWindowMessage(msg, wParam))
        {
            handled = true;
        }

        return IntPtr.Zero;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            ClampCurrentPositionToVirtualScreen();
            _logger.LogInformation("Display settings changed — clamped quick panel position to visible screen.");
        });
    }

    private void OnSettingsChanged()
    {
        ViewModel.ApplyToPreferences(_preferences);
        ScheduleDebouncedSave();
    }

    private void OnHotkeysEnabledChanged(bool enabled)
    {
        _preferences.HotkeysEnabled = enabled;
        if (enabled)
        {
            TryRegisterGlobalHotkey(showWarningOnConflict: true);
        }
        else
        {
            _hotkeyService.UnregisterAll();
        }

        _ = SavePreferencesNowAsync();
    }

    private void OnStartWithWindowsChanged(bool enabled)
    {
        if (!_autoStartService.SetEnabled(enabled, out var error) && error is not null)
        {
            ViewModel.IsSuppressingDeactivate = true;
            try
            {
                MessageBox.Show(_window, error, "StashPanel", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                ViewModel.IsSuppressingDeactivate = false;
            }

            ViewModel.SetStartWithWindowsSilently(_autoStartService.IsEnabled());
            return;
        }

        _preferences.StartWithWindows = enabled;
        _ = SavePreferencesNowAsync();
    }

    private void OnThemeChanged(AppThemeInfo theme)
    {
        _preferences.ThemeId = theme.Id;
        _ = _themeService.SetThemeAsync(theme.Id);
    }

    private void ScheduleDebouncedSave()
    {
        _saveDebounceCts?.Cancel();
        _saveDebounceCts?.Dispose();

        var cts = new CancellationTokenSource();
        var token = cts.Token;
        _saveDebounceCts = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(350, token).ConfigureAwait(false);
                await _preferencesRepository.SaveAsync(_preferences, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer change or shutdown.
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to save debounced preferences.");
            }
        });
    }

    private async Task SavePreferencesNowAsync()
    {
        ViewModel.ApplyToPreferences(_preferences);
        _preferences.Normalize();
        await _preferencesRepository.SaveAsync(_preferences);
    }

    private async Task WithDeactivateSuppressedAsync(Func<Task> action)
    {
        ViewModel.IsSuppressingDeactivate = true;
        try
        {
            await action();
        }
        finally
        {
            ViewModel.IsSuppressingDeactivate = false;
        }
    }

    public void CloseFolderPopup() => CloseFolderPopup("Direct");

    public void CloseFolderPopup(string reason)
    {
        if (ViewModel.IsPopupOpen)
        {
            _lastPopupDismissUtc = DateTime.UtcNow;
            _lastDismissedRootFolderId = _popupRootFolderId;
            _logger.LogInformation("CloseFolderPopup({Reason}) closing in-window popup.", reason);
        }

        _popupRootFolderId = null;
        _popupCurrentFolderId = null;
        ViewModel.IsPopupOpen = false;
        ViewModel.IsPopupInsideSubfolder = false;
        ViewModel.PopupItems.Clear();
        ViewModel.ClearSelection();
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    public void OpenOrToggleFolderFromMainPanel(Guid folderId, Point anchorLocalPoint)
    {
        var recentlyDismissedSame =
            _lastDismissedRootFolderId == folderId &&
            (DateTime.UtcNow - _lastPopupDismissUtc).TotalMilliseconds < 250;

        if (recentlyDismissedSame)
        {
            _lastDismissedRootFolderId = null;
            return;
        }

        if (ViewModel.IsPopupOpen && _popupRootFolderId == folderId)
        {
            CloseFolderPopup("ToggleSameFolder");
            return;
        }

        _lastAnchorPoint = anchorLocalPoint;
        _popupRootFolderId = folderId;
        _popupCurrentFolderId = folderId;
        ShowOrUpdatePopupWindow();
    }

    private void ShowOrUpdatePopupWindow()
    {
        RefreshPopupItemsView();
        ViewModel.IsPopupOpen = true;
        _window?.AdaptFolderPopover(ViewModel.PopupItems.Count, _lastAnchorPoint, animateOpen: true);
    }

    private async void OnPopupFilesDropped(string[] droppedPaths)
    {
        if (!_popupCurrentFolderId.HasValue)
        {
            return;
        }

        var added = await _itemService.AddItemsAsync(droppedPaths, _popupCurrentFolderId);
        if (added.Count > 0)
        {
            RefreshItemsView();
            _window?.AdaptFolderPopover(ViewModel.PopupItems.Count, _lastAnchorPoint, animateOpen: false);
        }
    }

    private void RefreshPopupItemsView()
    {
        if (!_popupCurrentFolderId.HasValue)
        {
            ViewModel.PopupItems.Clear();
            return;
        }

        var chain = _itemService.GetFolderPath(_popupCurrentFolderId);
        if (chain.Count == 0)
        {
            CloseFolderPopup();
            return;
        }

        ViewModel.PopupFolderTitle = chain[^1].Title;
        ViewModel.IsPopupInsideSubfolder = _popupRootFolderId.HasValue && _popupCurrentFolderId != _popupRootFolderId;

        SyncItemCollection(ViewModel.PopupItems, _itemService.GetItems(_popupCurrentFolderId));
    }

    private void PopupNavigateUp()
    {
        if (!_popupCurrentFolderId.HasValue || !_popupRootFolderId.HasValue || _popupCurrentFolderId == _popupRootFolderId)
        {
            return;
        }

        var chain = _itemService.GetFolderPath(_popupCurrentFolderId);
        if (chain.Count >= 2)
        {
            _popupCurrentFolderId = chain[^2].Id;
        }
        else
        {
            _popupCurrentFolderId = _popupRootFolderId;
        }

        RefreshPopupItemsView();
        _window?.AdaptFolderPopover(ViewModel.PopupItems.Count, _lastAnchorPoint, animateOpen: true);
    }

    private void RefreshItemsView()
    {
        ViewModel.Breadcrumbs.Clear();
        ViewModel.CurrentFolderId = null;

        SyncItemCollection(ViewModel.Items, _itemService.GetItems(parentFolderId: null));

        if (ViewModel.IsPopupOpen && _popupCurrentFolderId.HasValue)
        {
            RefreshPopupItemsView();
        }
    }

    private void SyncItemCollection(
        System.Collections.ObjectModel.ObservableCollection<PanelItemViewModel> target,
        IReadOnlyList<PanelItemModel> models)
    {
        var desiredIds = new HashSet<Guid>(models.Select(m => m.Id));

        // 1. Remove items no longer present in this container.
        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!desiredIds.Contains(target[i].Id))
            {
                target.RemoveAt(i);
            }
        }

        // 2. Insert new items, move reordered items, and update metadata in place
        //    without destroying existing WPF containers (eliminates full-panel flicker).
        var byId = target.ToDictionary(vm => vm.Id);
        for (var i = 0; i < models.Count; i++)
        {
            var model = models[i];
            if (byId.TryGetValue(model.Id, out var existing))
            {
                UpdateItemViewModelInPlace(existing, model);
                var currentIndex = target.IndexOf(existing);
                if (currentIndex != i && currentIndex >= 0)
                {
                    target.Move(currentIndex, i);
                }
            }
            else
            {
                var created = CreateItemViewModel(model);
                target.Insert(Math.Min(i, target.Count), created);
                byId[model.Id] = created;
            }
        }
    }

    private void UpdateItemViewModelInPlace(PanelItemViewModel vm, PanelItemModel model)
    {
        if (vm.Title != model.Title)
        {
            vm.Title = model.Title;
        }

        var iconChanged = !string.Equals(vm.CustomIconPath, model.CustomIconPath, StringComparison.OrdinalIgnoreCase);
        if (iconChanged)
        {
            vm.CustomIconPath = model.CustomIconPath;
            vm.Icon = _iconProvider.GetIcon(model.SourcePath, model.CustomIconPath, vm.IsGroup);
        }

        if (vm.IsGroup)
        {
            var childCount = _itemService.GetChildCount(model.Id);
            var previewIcons = BuildPreviewIcons(model.Id, childCount);
            vm.ChildCount = childCount;
            if (!vm.PreviewIcons.SequenceEqual(previewIcons))
            {
                vm.PreviewIcons = previewIcons;
            }
        }
        else
        {
            vm.PathExists = _itemService.CheckExists(model.SourcePath);
        }
    }

    private List<System.Windows.Media.ImageSource> BuildPreviewIcons(Guid folderId, int childCount)
    {
        var previewIcons = new List<System.Windows.Media.ImageSource>();
        if (childCount <= 0)
        {
            return previewIcons;
        }

        foreach (var child in _itemService.GetItems(folderId).Take(9))
        {
            var childIcon = _iconProvider.GetIcon(
                child.SourcePath,
                child.CustomIconPath,
                child.Type == PanelItemType.Group);

            if (childIcon is not null)
            {
                previewIcons.Add(childIcon);
            }
        }

        return previewIcons;
    }

    private void RefreshItemStatuses()
    {
        foreach (var item in ViewModel.Items)
        {
            if (!item.IsGroup)
            {
                item.PathExists = _itemService.CheckExists(item.SourcePath);
            }
        }
    }

    private void NavigateToFolder(Guid? folderId)
    {
        ViewModel.CurrentFolderId = folderId;
        RefreshItemsView();
        _window?.PlayFolderTransitionAnimation();
    }

    private void NavigateUp()
    {
        if (!ViewModel.CurrentFolderId.HasValue)
        {
            return;
        }

        var path = _itemService.GetFolderPath(ViewModel.CurrentFolderId);
        var parentId = path.Count >= 2 ? path[^2].Id : (Guid?)null;
        NavigateToFolder(parentId);
    }

    private PanelItemViewModel CreateItemViewModel(PanelItemModel itemModel)
    {
        var isGroup = itemModel.Type == PanelItemType.Group;
        var exists = isGroup || _itemService.CheckExists(itemModel.SourcePath);
        var childCount = isGroup ? _itemService.GetChildCount(itemModel.Id) : 0;
        var icon = _iconProvider.GetIcon(itemModel.SourcePath, itemModel.CustomIconPath, isGroup);

        List<System.Windows.Media.ImageSource>? previewIcons = null;
        if (isGroup && childCount > 0)
        {
            previewIcons = [];
            foreach (var child in _itemService.GetItems(itemModel.Id).Take(9))
            {
                var childIcon = _iconProvider.GetIcon(
                    child.SourcePath,
                    child.CustomIconPath,
                    child.Type == PanelItemType.Group);

                if (childIcon is not null)
                {
                    previewIcons.Add(childIcon);
                }
            }
        }

        return new PanelItemViewModel(
            itemModel,
            exists,
            childCount,
            icon,
            previewIcons,
            LaunchOrOpenItem,
            RenameItemAsync,
            ChangeItemIconAsync,
            ResetItemIconAsync,
            OpenItemLocation,
            MoveItemToRootAsync,
            RemoveItemOrFolderAsync);
    }

    private async Task AddFilesWithDialogAsync()
    {
        await WithDeactivateSuppressedAsync(async () =>
        {
            var dialog = new OpenFileDialog
            {
                Title = "Добавить файлы на панель",
                Multiselect = true,
                DereferenceLinks = false,
                Filter = "Все файлы (*.*)|*.*|Программы и ярлыки (*.exe;*.lnk;*.url)|*.exe;*.lnk;*.url"
            };

            if (dialog.ShowDialog(_window) == true)
            {
                await AddPathsAsync(dialog.FileNames);
            }
        });
    }

    private async Task AddFolderShortcutWithDialogAsync()
    {
        await WithDeactivateSuppressedAsync(async () =>
        {
            var dialog = new OpenFolderDialog
            {
                Title = "Добавить ярлык папки на панель",
                Multiselect = true
            };

            if (dialog.ShowDialog(_window) == true)
            {
                await AddPathsAsync(dialog.FolderNames);
            }
        });
    }

    private async Task CreateGroupWithDialogAsync()
    {
        await WithDeactivateSuppressedAsync(async () =>
        {
            var dialog = new RenameItemDialog("Новая папка")
            {
                Title = "Создать папку внутри панели",
                Owner = _window
            };

            if (dialog.ShowDialog() == true)
            {
                await _itemService.CreateFolderAsync(ViewModel.CurrentFolderId, dialog.ItemTitle);
                RefreshItemsView();
            }
        });
    }

    private async Task AddPathsAsync(IEnumerable<string> paths)
    {
        var added = await _itemService.AddItemsAsync(paths, ViewModel.CurrentFolderId);
        if (added.Count > 0)
        {
            RefreshItemsView();
        }
    }

    private async Task MoveItemToFolderAsync(Guid itemId, Guid? targetFolderId)
    {
        if (!_itemService.CanMoveToFolder(itemId, targetFolderId))
        {
            await WithDeactivateSuppressedAsync(() =>
            {
                MessageBox.Show(
                    _window,
                    "Нельзя переместить папку внутрь самой себя или её вложенной папки.",
                    "StashPanel",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return Task.CompletedTask;
            });
            return;
        }

        if (await _itemService.MoveItemToFolderAsync(itemId, targetFolderId))
        {
            RefreshItemsView();
            if (ViewModel.IsPopupOpen)
            {
                _window?.AdaptFolderPopover(ViewModel.PopupItems.Count, _lastAnchorPoint, animateOpen: false);
            }
        }
    }

    private List<Guid> GetMultiSelectedIdsForAction(PanelItemViewModel clickedItem)
    {
        if (!clickedItem.IsSelected)
        {
            return [];
        }

        var source = ViewModel.IsPopupOpen ? ViewModel.PopupItems : ViewModel.Items;
        var selected = source.Where(x => x.IsSelected).Select(x => x.Id).ToList();
        return selected.Count > 1 ? selected : [];
    }

    private Task MoveItemToRootAsync(PanelItemViewModel item)
    {
        var multiIds = GetMultiSelectedIdsForAction(item);
        return multiIds.Count > 1
            ? MoveSelectedItemsToRootAsync(multiIds)
            : MoveItemToFolderAsync(item.Id, null);
    }

    private async Task ReorderItemAsync(Guid draggedItemId, Guid targetItemId)
    {
        if (await _itemService.ReorderItemAsync(draggedItemId, targetItemId))
        {
            RefreshItemsView();
        }
    }

    private async Task CreateFolderFromItemsAsync(Guid draggedItemId, Guid targetItemId)
    {
        var folder = await _itemService.CreateFolderFromTwoItemsAsync(draggedItemId, targetItemId, "Новая папка");
        if (folder is not null)
        {
            RefreshItemsView();
        }
    }

    private Task LaunchSelectedItemsAsync(IReadOnlyCollection<Guid> itemIds)
    {
        var errors = new List<string>();
        foreach (var id in itemIds)
        {
            if (!_itemService.LaunchItem(id, out var error) && error is not null)
            {
                errors.Add(error);
            }
        }

        ViewModel.ClearSelection();

        if (errors.Count > 0)
        {
            ViewModel.IsSuppressingDeactivate = true;
            try
            {
                MessageBox.Show(
                    _window,
                    $"Не удалось запустить часть элементов:\n\n{string.Join("\n", errors.Take(5))}",
                    "StashPanel",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            finally
            {
                ViewModel.IsSuppressingDeactivate = false;
            }
        }

        return Task.CompletedTask;
    }

    private async Task GroupSelectedItemsAsync(IReadOnlyCollection<Guid> itemIds)
    {
        if (itemIds.Count < 2)
        {
            return;
        }

        var folder = await _itemService.CreateFolderFromItemsAsync(itemIds, "Новая папка");
        ViewModel.ClearSelection();
        if (folder is not null)
        {
            RefreshItemsView();
            if (ViewModel.IsPopupOpen)
            {
                _window?.AdaptFolderPopover(ViewModel.PopupItems.Count, _lastAnchorPoint, animateOpen: false);
            }
        }
    }

    private async Task MoveSelectedItemsToRootAsync(IReadOnlyCollection<Guid> itemIds)
    {
        if (itemIds.Count == 0)
        {
            return;
        }

        await _itemService.MoveItemsToFolderAsync(itemIds, targetFolderId: null);
        ViewModel.ClearSelection();
        RefreshItemsView();
        if (ViewModel.IsPopupOpen)
        {
            _window?.AdaptFolderPopover(ViewModel.PopupItems.Count, _lastAnchorPoint, animateOpen: false);
        }
    }

    private async Task RemoveSelectedItemsAsync(IReadOnlyCollection<Guid> itemIds)
    {
        if (itemIds.Count == 0)
        {
            return;
        }

        await _itemService.RemoveItemsAsync(itemIds);
        ViewModel.ClearSelection();
        RefreshItemsView();
        if (ViewModel.IsPopupOpen)
        {
            _window?.AdaptFolderPopover(ViewModel.PopupItems.Count, _lastAnchorPoint, animateOpen: false);
        }
    }

    private async Task SortItemsAsync(PanelItemSortMode sortMode)
    {
        await _itemService.SortItemsAsync(ViewModel.CurrentFolderId, sortMode);
        RefreshItemsView();
    }

    private void LaunchOrOpenItem(PanelItemViewModel item)
    {
        var multiIds = GetMultiSelectedIdsForAction(item);
        if (multiIds.Count > 1)
        {
            _ = LaunchSelectedItemsAsync(multiIds);
            return;
        }

        if (item.IsGroup)
        {
            if (ViewModel.IsPopupOpen && _popupCurrentFolderId.HasValue && item.ParentFolderId == _popupCurrentFolderId)
            {
                // Nested folder clicked inside the popover: navigate within the same popover.
                _popupCurrentFolderId = item.Id;
                RefreshPopupItemsView();
                _window?.AdaptFolderPopover(ViewModel.PopupItems.Count, _lastAnchorPoint, animateOpen: true);
                return;
            }

            // Root folder clicked on the main panel: open/toggle popup next to it.
            var anchor = _window?.GetFolderAnchorPoint(item.Id) ?? _lastAnchorPoint;
            OpenOrToggleFolderFromMainPanel(item.Id, anchor);
            return;
        }

        item.PathExists = _itemService.CheckExists(item.SourcePath);

        if (!_itemService.LaunchItem(item.Id, out var errorMessage) && errorMessage is not null)
        {
            ViewModel.IsSuppressingDeactivate = true;
            try
            {
                MessageBox.Show(_window, errorMessage, "StashPanel", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                ViewModel.IsSuppressingDeactivate = false;
            }
        }
    }

    private void OpenItemLocation(PanelItemViewModel item)
    {
        if (item.IsGroup)
        {
            return;
        }

        item.PathExists = _itemService.CheckExists(item.SourcePath);

        if (!_itemService.OpenItemLocation(item.Id, out var errorMessage) && errorMessage is not null)
        {
            ViewModel.IsSuppressingDeactivate = true;
            try
            {
                MessageBox.Show(_window, errorMessage, "StashPanel", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                ViewModel.IsSuppressingDeactivate = false;
            }
        }
    }

    private async Task RenameItemAsync(PanelItemViewModel item)
    {
        var source = ViewModel.IsPopupOpen ? ViewModel.PopupItems : ViewModel.Items;
        var selectedItems = item.IsSelected
            ? source.Where(x => x.IsSelected).ToList()
            : [];

        if (selectedItems.Count > 1)
        {
            await WithDeactivateSuppressedAsync(async () =>
            {
                var dialog = new RenameItemDialog(
                    item.Title,
                    "Одно имя — всем, или разные через , либо ; по порядку")
                {
                    Title = $"Переименовать ({selectedItems.Count})",
                    Owner = _window
                };

                if (dialog.ShowDialog() != true)
                {
                    return;
                }

                var raw = dialog.ItemTitle;
                var parts = raw
                    .Split([',', ';'], StringSplitOptions.TrimEntries)
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .ToList();

                if (parts.Count == 0)
                {
                    return;
                }

                var anyGroupRenamed = false;
                if (parts.Count == 1)
                {
                    var sharedTitle = parts[0];
                    foreach (var selected in selectedItems)
                    {
                        if (await _itemService.RenameItemAsync(selected.Id, sharedTitle))
                        {
                            selected.Title = sharedTitle;
                            if (selected.IsGroup)
                            {
                                anyGroupRenamed = true;
                            }
                        }
                    }
                }
                else
                {
                    var count = Math.Min(parts.Count, selectedItems.Count);
                    for (var i = 0; i < count; i++)
                    {
                        var selected = selectedItems[i];
                        var nextTitle = parts[i];
                        if (await _itemService.RenameItemAsync(selected.Id, nextTitle))
                        {
                            selected.Title = nextTitle;
                            if (selected.IsGroup)
                            {
                                anyGroupRenamed = true;
                            }
                        }
                    }
                }

                if (anyGroupRenamed)
                {
                    RefreshItemsView();
                }

                ViewModel.ClearSelection();
            });
            return;
        }

        await WithDeactivateSuppressedAsync(async () =>
        {
            var dialog = new RenameItemDialog(item.Title)
            {
                Owner = _window
            };

            if (dialog.ShowDialog() == true && await _itemService.RenameItemAsync(item.Id, dialog.ItemTitle))
            {
                item.Title = dialog.ItemTitle;
                if (item.IsGroup)
                {
                    RefreshItemsView();
                }
            }
        });
    }

    private async Task ChangeItemIconAsync(PanelItemViewModel item)
    {
        await WithDeactivateSuppressedAsync(async () =>
        {
            var dialog = new OpenFileDialog
            {
                Title = "Выберите иконку для элемента",
                Multiselect = false,
                Filter = "Изображения и иконки (*.ico;*.png;*.jpg;*.jpeg;*.bmp)|*.ico;*.png;*.jpg;*.jpeg;*.bmp|Все файлы (*.*)|*.*"
            };

            if (dialog.ShowDialog(_window) == true && await _itemService.SetCustomIconAsync(item.Id, dialog.FileName))
            {
                _iconProvider.InvalidateCacheForPath(dialog.FileName);
                item.CustomIconPath = dialog.FileName;
                item.Icon = _iconProvider.GetIcon(item.SourcePath, item.CustomIconPath, item.IsGroup);
                if (item.ParentFolderId.HasValue)
                {
                    RefreshItemsView();
                }
            }
        });
    }

    private async Task ResetItemIconAsync(PanelItemViewModel item)
    {
        if (await _itemService.SetCustomIconAsync(item.Id, null))
        {
            item.CustomIconPath = null;
            item.Icon = _iconProvider.GetIcon(item.SourcePath, null, item.IsGroup);
            if (item.ParentFolderId.HasValue)
            {
                RefreshItemsView();
            }
        }
    }

    private async Task RemoveItemOrFolderAsync(PanelItemViewModel item)
    {
        var multiIds = GetMultiSelectedIdsForAction(item);
        if (multiIds.Count > 1)
        {
            await RemoveSelectedItemsAsync(multiIds);
            return;
        }

        if (!item.IsGroup)
        {
            if (await _itemService.RemoveItemAsync(item.Id))
            {
                RefreshItemsView();
                if (ViewModel.IsPopupOpen)
                {
                    _window?.AdaptFolderPopover(ViewModel.PopupItems.Count, _lastAnchorPoint, animateOpen: false);
                }
            }

            return;
        }

        var childCount = _itemService.GetChildCount(item.Id);
        var moveContentsToParent = true;

        if (childCount > 0)
        {
            var result = MessageBoxResult.Cancel;
            await WithDeactivateSuppressedAsync(() =>
            {
                result = MessageBox.Show(
                    _window,
                    $"Папка «{item.Title}» содержит элементов: {childCount}.\n\n" +
                    "Да — удалить папку и перенести содержимое уровнем выше.\n" +
                    "Нет — удалить папку вместе со всем её содержимым (файлы на диске не удаляются).\n" +
                    "Отмена — не удалять.",
                    "Удаление папки",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);
                return Task.CompletedTask;
            });

            if (result == MessageBoxResult.Cancel)
            {
                return;
            }

            moveContentsToParent = result == MessageBoxResult.Yes;
        }

        if (await _itemService.RemoveFolderAsync(item.Id, moveContentsToParent))
        {
            RefreshItemsView();
        }
    }

    private static (double Left, double Top) ResolveInitialPosition(UserPreferencesModel prefs)
    {
        var workArea = SystemParameters.WorkArea;
        var left = workArea.Left + (workArea.Width - prefs.Width) / 2;
        var top = workArea.Top + (workArea.Height - prefs.Height) / 2;
        return (Math.Max(workArea.Left + 16, left), Math.Max(workArea.Top + 16, top));
    }

    private void ClampCurrentPositionToVirtualScreen()
    {
        var workArea = SystemParameters.WorkArea;
        ViewModel.Left = Math.Max(workArea.Left + 16, workArea.Left + (workArea.Width - ViewModel.Width) / 2);
        ViewModel.Top = Math.Max(workArea.Top + 16, workArea.Top + (workArea.Height - ViewModel.Height) / 2);
    }
}
