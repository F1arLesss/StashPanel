using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FolderPanel.Presentation.ViewModels;

namespace FolderPanel.Presentation.Views;

/// <summary>
/// Single fixed-size universal frameless floating quick-access panel window
/// with iOS Launchpad-style drag & drop, live grid reflow, and dwell-to-folder creation.
/// </summary>
public partial class PanelWindow : Window
{
    private const string InternalItemDragFormat = "FolderPanel.ItemId";
    private static readonly TimeSpan FolderCreateDelay = TimeSpan.FromMilliseconds(550);

    private readonly Dictionary<Guid, Point> _lastIconAnchors = [];
    private readonly DispatcherTimer _folderHoverTimer;

    public event Action<string[]>? PopupFilesDropped;

    private bool _isHiding;
    private int _hideVersion;
    private Point? _pressPoint;
    private PanelItemViewModel? _pressedItem;
    private bool _pressedInPopup;
    private PanelItemViewModel? _draggingItem;
    private bool _draggingFromPopup;
    private List<PanelItemViewModel>? _originalOrder;
    private PanelItemViewModel? _folderTargetItem;
    private bool _folderCreateReady;
    private bool _isDragging;

    public PanelWindow(QuickPanelViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        _folderHoverTimer = new DispatcherTimer { Interval = FolderCreateDelay };
        _folderHoverTimer.Tick += FolderHoverTimer_Tick;

        RootContainer.LostMouseCapture += (_, _) =>
        {
            if (_isDragging)
            {
                CancelActiveDrag();
            }
        };
    }

    public void CancelActiveDragIfNeeded()
    {
        if (_isDragging)
        {
            CancelActiveDrag();
        }
    }

    public void PlayShowAnimation()
    {
        _hideVersion++;
        _isHiding = false;
        RootContainer.BeginAnimation(OpacityProperty, null);

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        RootContainer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
    }

    public void PlayHideAnimation(Action onCompleted)
    {
        if (!IsVisible)
        {
            _isHiding = false;
            return;
        }

        if (_isHiding)
        {
            return;
        }

        if (RootContainer.Opacity <= 0.01)
        {
            _isHiding = false;
            onCompleted();
            return;
        }

        var version = ++_hideVersion;
        _isHiding = true;
        var fadeOut = new DoubleAnimation(RootContainer.Opacity, 0, TimeSpan.FromMilliseconds(100))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fadeOut.Completed += (_, _) =>
        {
            if (version != _hideVersion)
            {
                return;
            }

            _isHiding = false;
            onCompleted();
        };

        RootContainer.BeginAnimation(OpacityProperty, fadeOut);
    }

    public void PlayFolderTransitionAnimation()
    {
        GlassSurface.BeginAnimation(OpacityProperty, null);
        var fade = new DoubleAnimation(0.72, 1.0, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        GlassSurface.BeginAnimation(OpacityProperty, fade);
    }

    public Point GetFolderAnchorPoint(Guid folderId)
    {
        if (_lastIconAnchors.TryGetValue(folderId, out var point))
        {
            return point;
        }

        return new Point(RootContainer.ActualWidth / 2, RootContainer.ActualHeight / 2);
    }

    public void AdaptFolderPopover(int itemCount, Point anchorLocalPoint, bool animateOpen)
    {
        const double gridVerticalPadding = 22;
        const double tileWidth = 102;
        const double tileHeight = 108;
        const double minWidth = 220;
        const double maxWidth = 440;
        const double minHeight = 140;
        const double maxHeight = 360;
        const double edgeMargin = 14;

        int columns;
        int rows;
        if (itemCount <= 0)
        {
            columns = 2;
            rows = 1;
        }
        else
        {
            columns = Math.Clamp(itemCount, 2, 4);
            rows = (int)Math.Ceiling(itemCount / (double)columns);
        }

        var desiredWidth = Math.Clamp(columns * tileWidth + 24, minWidth, maxWidth);
        var desiredHeight = Math.Clamp(rows * tileHeight + gridVerticalPadding, minHeight, maxHeight);

        FolderPopoverHost.Width = desiredWidth;
        FolderPopoverHost.Height = desiredHeight;

        var containerWidth = RootContainer.ActualWidth > 0 ? RootContainer.ActualWidth : Width - 40;
        var containerHeight = RootContainer.ActualHeight > 0 ? RootContainer.ActualHeight : Height - 40;

        var targetLeft = anchorLocalPoint.X - (desiredWidth / 2);
        var targetTop = anchorLocalPoint.Y + 8;

        if (targetTop + desiredHeight > containerHeight - edgeMargin)
        {
            targetTop = anchorLocalPoint.Y - desiredHeight - 58;
        }

        var clampedLeft = Math.Clamp(targetLeft, edgeMargin, Math.Max(edgeMargin, containerWidth - desiredWidth - edgeMargin));
        var clampedTop = Math.Clamp(targetTop, edgeMargin, Math.Max(edgeMargin, containerHeight - desiredHeight - edgeMargin));
        FolderPopoverHost.Margin = new Thickness(clampedLeft, clampedTop, 0, 0);

        if (animateOpen)
        {
            FolderPopoverHost.BeginAnimation(OpacityProperty, null);
            FolderPopoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            FolderPopoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            FolderPopoverHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
            FolderPopoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95, 1.0, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
            FolderPopoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.95, 1.0, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
        }
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        // Note: On Windows 11, SetWindowCompositionAttribute(ACCENT_ENABLE_BLURBEHIND) on
        // layered (AllowsTransparency=True) WPF windows renders a solid black rectangular box
        // and clips rounded corners & drop shadows. Use our layered frosted glass surface.
        GlassSurface.ApplyBlurFallback(isBlurEnabled: false);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.A && Keyboard.Modifiers.HasFlag(ModifierKeys.Control) &&
            DataContext is QuickPanelViewModel { IsPopupOpen: false } vm &&
            Keyboard.FocusedElement is not TextBox)
        {
            e.Handled = true;
            vm.SelectAllInCurrentView();
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (_isDragging)
            {
                e.Handled = true;
                CancelActiveDrag();
                return;
            }

            if (DataContext is QuickPanelViewModel { HasSelection: true } selVm)
            {
                e.Handled = true;
                selVm.ClearSelection();
                return;
            }

            if (DataContext is QuickPanelViewModel { IsPopupOpen: true } viewModel)
            {
                e.Handled = true;
                viewModel.ClosePopupCommand.Execute(null);
            }
        }
    }

    private void PopupBlockingOverlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is QuickPanelViewModel { IsPopupOpen: true } viewModel)
        {
            e.Handled = true;
            viewModel.ClosePopupCommand.Execute(null);
        }
    }

    private void PopupItemIcon_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PanelItemViewModel item })
        {
            _pressPoint = e.GetPosition(RootContainer);
            _pressedItem = item;
            _pressedInPopup = true;
        }
    }

    private void PopupItemIcon_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging)
        {
            return;
        }

        if (sender is FrameworkElement { DataContext: PanelItemViewModel item } &&
            _pressedItem == item &&
            _pressedInPopup)
        {
            _pressPoint = null;
            _pressedItem = null;
            _pressedInPopup = false;
            e.Handled = true;

            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && DataContext is QuickPanelViewModel vm)
            {
                vm.ToggleSelection(item);
                return;
            }

            if (DataContext is QuickPanelViewModel { HasSelection: true } clearVm)
            {
                clearVm.ClearSelection();
            }

            item.LaunchCommand.Execute(null);
        }
    }

    private void FolderPopover_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Link;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    private void FolderPopover_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] droppedPaths)
        {
            e.Handled = true;
            PopupFilesDropped?.Invoke(droppedPaths);
        }
    }

    private void EmptyArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is QuickPanelViewModel { HasSelection: true } viewModel)
        {
            // Ignore clicks that originated on an icon (those mark Handled on ItemIcon_MouseLeftButtonUp).
            if (e.OriginalSource is FrameworkElement { DataContext: PanelItemViewModel })
            {
                return;
            }

            viewModel.ClearSelection();
        }
    }

    private void PopupBlockingOverlay_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(InternalItemDragFormat))
        {
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    private async void PopupBlockingOverlay_Drop(object sender, DragEventArgs e)
    {
        if (DataContext is QuickPanelViewModel viewModel &&
            e.Data.GetDataPresent(InternalItemDragFormat) &&
            e.Data.GetData(InternalItemDragFormat) is Guid draggedItemId)
        {
            e.Handled = true;
            await viewModel.MoveItemToFolderAsync(draggedItemId, targetFolderId: null);
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (_isDragging)
        {
            CancelActiveDrag();
        }

        if (DataContext is QuickPanelViewModel viewModel &&
            viewModel.HideOnDeactivate &&
            !viewModel.IsSuppressingDeactivate &&
            !viewModel.IsPopupOpen &&
            IsVisible &&
            !_isHiding)
        {
            viewModel.HideCommand.Execute(null);
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && e.OriginalSource is not ButtonBase)
        {
            DragMove();
        }
    }

    private void AddButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.ContextMenu is not null)
        {
            button.ContextMenu.DataContext = DataContext;
            button.ContextMenu.PlacementTarget = button;
            button.ContextMenu.Placement = PlacementMode.Bottom;
            button.ContextMenu.IsOpen = true;
        }
    }

    private void ItemTile_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PanelItemViewModel item })
        {
            _pressPoint = e.GetPosition(RootContainer);
            _pressedItem = item;
            _pressedInPopup = false;
        }
    }

    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var currentPos = e.GetPosition(RootContainer);

        if (!_isDragging)
        {
            if (_pressPoint is null || _pressedItem is null)
            {
                return;
            }

            var diff = currentPos - _pressPoint.Value;
            if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            StartInternalDrag(_pressedItem, currentPos);
            return;
        }

        UpdateInternalDrag(currentPos);
    }

    private async void Window_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging)
        {
            e.Handled = true;
            await CompleteInternalDragAsync(e.GetPosition(RootContainer));
        }
    }

    private void ItemIcon_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging)
        {
            return;
        }

        if (sender is FrameworkElement { DataContext: PanelItemViewModel item } element &&
            _pressedItem == item)
        {
            _pressPoint = null;
            _pressedItem = null;
            e.Handled = true;

            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && DataContext is QuickPanelViewModel vm)
            {
                vm.ToggleSelection(item);
                return;
            }

            if (DataContext is QuickPanelViewModel { HasSelection: true } clearVm)
            {
                clearVm.ClearSelection();
            }

            if (item.IsGroup)
            {
                var bottomCenter = element.TranslatePoint(new Point(element.ActualWidth / 2, element.ActualHeight), RootContainer);
                _lastIconAnchors[item.Id] = bottomCenter;
            }

            item.LaunchCommand.Execute(null);
        }
    }

    private void StartInternalDrag(PanelItemViewModel item, Point startPos)
    {
        if (DataContext is not QuickPanelViewModel viewModel)
        {
            _pressPoint = null;
            _pressedItem = null;
            _pressedInPopup = false;
            return;
        }

        if (!_pressedInPopup && !string.IsNullOrWhiteSpace(viewModel.SearchText))
        {
            // Keep reordering clean by disabling drag reflow only while filtered by search.
            _pressPoint = null;
            _pressedItem = null;
            return;
        }

        _isDragging = true;
        _draggingFromPopup = _pressedInPopup;
        _draggingItem = item;
        _originalOrder = _draggingFromPopup
            ? viewModel.PopupItems.ToList()
            : viewModel.Items.ToList();
        item.IsDraggingSource = true;

        DragGhostImage.Source = item.Icon;
        DragGhostText.Text = item.Title;
        DragGhost.Visibility = Visibility.Visible;
        PositionDragGhost(startPos);

        Mouse.Capture(RootContainer, CaptureMode.SubTree);
    }

    private void PositionDragGhost(Point pos)
    {
        Canvas.SetLeft(DragGhost, pos.X - (DragGhost.Width / 2));
        Canvas.SetTop(DragGhost, pos.Y - 28);
    }

    private void UpdateInternalDrag(Point pos)
    {
        PositionDragGhost(pos);

        if (_draggingItem is null || DataContext is not QuickPanelViewModel viewModel)
        {
            return;
        }

        if (_draggingFromPopup)
        {
            var hoveredPopupItem = HitTestPopupItemSlot(pos);
            if (hoveredPopupItem is null || hoveredPopupItem == _draggingItem)
            {
                ClearFolderTarget();
                return;
            }

            if (hoveredPopupItem.IsGroup && !_draggingItem.IsGroup)
            {
                SetFolderTarget(hoveredPopupItem, startTimer: false, readyImmediately: true);
                return;
            }

            ClearFolderTarget();
            var pOld = viewModel.PopupItems.IndexOf(_draggingItem);
            var pNew = viewModel.PopupItems.IndexOf(hoveredPopupItem);
            if (pOld >= 0 && pNew >= 0 && pOld != pNew)
            {
                viewModel.PopupItems.Move(pOld, pNew);
            }
            return;
        }

        var (hoveredItem, isOverIcon) = HitTestItemSlot(pos);

        if (hoveredItem is null || hoveredItem == _draggingItem)
        {
            ClearFolderTarget();
            return;
        }

        // Case 1: Dragging over an existing folder — highlight immediately to move into it on drop.
        // Never swap the folder away while the user is dragging an item onto it.
        if (hoveredItem.IsGroup && !_draggingItem.IsGroup)
        {
            SetFolderTarget(hoveredItem, startTimer: false, readyImmediately: true);
            return;
        }

        // Case 2: Dragging onto another regular item:
        // - Hold for 550 ms over its icon/area -> create a new folder containing both items!
        // - Quick drag/release before 550 ms -> reorder smoothly!
        if (!hoveredItem.IsGroup && !_draggingItem.IsGroup && isOverIcon)
        {
            SetFolderTarget(hoveredItem, startTimer: true, readyImmediately: false);
            return;
        }

        // Case 3: Dragging onto edges/between items -> live reorder reflow!
        ClearFolderTarget();

        var oldIndex = viewModel.Items.IndexOf(_draggingItem);
        var newIndex = viewModel.Items.IndexOf(hoveredItem);
        if (oldIndex >= 0 && newIndex >= 0 && oldIndex != newIndex)
        {
            viewModel.Items.Move(oldIndex, newIndex);
        }
    }

    private async Task CompleteInternalDragAsync(Point releasePos)
    {
        var dragged = _draggingItem;
        var fromPopup = _draggingFromPopup;
        var target = _folderTargetItem;
        var folderReady = _folderCreateReady;
        var originalOrder = _originalOrder;

        ResetDragState();

        if (dragged is null || DataContext is not QuickPanelViewModel viewModel)
        {
            return;
        }

        if (fromPopup)
        {
            var popupTopLeft = FolderPopoverHost.TranslatePoint(new Point(0, 0), RootContainer);
            var popupRect = new Rect(popupTopLeft, new Size(FolderPopoverHost.ActualWidth, FolderPopoverHost.ActualHeight));

            if (!popupRect.Contains(releasePos))
            {
                await viewModel.MoveItemToFolderAsync(dragged.Id, targetFolderId: null);
                return;
            }

            if (target is not null && target.IsGroup && target != dragged && folderReady)
            {
                await viewModel.MoveItemToFolderAsync(dragged.Id, target.Id);
                return;
            }

            if (originalOrder is not null)
            {
                var pOld = originalOrder.IndexOf(dragged);
                var pNew = viewModel.PopupItems.IndexOf(dragged);
                if (pOld >= 0 && pNew >= 0 && pOld != pNew)
                {
                    await viewModel.ReorderItemAsync(dragged.Id, originalOrder[pNew].Id);
                }
            }
            return;
        }

        // Drop onto an existing folder -> move inside that folder.
        if (target is not null && target.IsGroup && folderReady)
        {
            await viewModel.MoveItemToFolderAsync(dragged.Id, target.Id);
            return;
        }

        // Held over another regular item for the dwell delay -> create a new folder containing both items.
        if (target is not null && !target.IsGroup && !dragged.IsGroup && folderReady)
        {
            await viewModel.CreateFolderFromItemsAsync(dragged.Id, target.Id);
            return;
        }

        // Quick release over another item (before dwell timer fired) -> swap/reorder to that item's slot.
        if (target is not null && target != dragged && !folderReady)
        {
            await viewModel.ReorderItemAsync(dragged.Id, target.Id);
            return;
        }

        // Otherwise persist the live-reordered slot if it changed from the original index.
        if (originalOrder is not null)
        {
            var oldIndex = originalOrder.IndexOf(dragged);
            var newIndex = viewModel.Items.IndexOf(dragged);

            if (oldIndex >= 0 && newIndex >= 0 && oldIndex != newIndex)
            {
                var neighborTarget = originalOrder[newIndex];
                await viewModel.ReorderItemAsync(dragged.Id, neighborTarget.Id);
            }
        }
    }

    private void CancelActiveDrag()
    {
        var originalOrder = _originalOrder;
        var fromPopup = _draggingFromPopup;
        ResetDragState();

        if (originalOrder is not null && DataContext is QuickPanelViewModel viewModel)
        {
            var targetList = fromPopup ? viewModel.PopupItems : viewModel.Items;
            targetList.Clear();
            foreach (var item in originalOrder)
            {
                targetList.Add(item);
            }
        }
    }

    private void ResetDragState()
    {
        _folderHoverTimer.Stop();
        _folderCreateReady = false;

        if (_folderTargetItem is not null)
        {
            _folderTargetItem.IsFolderDropTarget = false;
            _folderTargetItem = null;
        }

        if (_draggingItem is not null)
        {
            _draggingItem.IsDraggingSource = false;
            _draggingItem = null;
        }

        _isDragging = false;
        _draggingFromPopup = false;
        _pressPoint = null;
        _pressedItem = null;
        _pressedInPopup = false;
        _originalOrder = null;

        DragGhost.Visibility = Visibility.Collapsed;
        DragGhostImage.Source = null;

        if (Mouse.Captured == RootContainer)
        {
            Mouse.Capture(null);
        }
    }

    private PanelItemViewModel? HitTestPopupItemSlot(Point rootPos)
    {
        for (var i = 0; i < PopupItemsControl.Items.Count; i++)
        {
            if (PopupItemsControl.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container ||
                PopupItemsControl.Items[i] is not PanelItemViewModel item)
            {
                continue;
            }

            var topLeft = container.TranslatePoint(new Point(0, 0), RootContainer);
            var rect = new Rect(topLeft, new Size(container.ActualWidth, container.ActualHeight));
            if (rect.Contains(rootPos))
            {
                return item;
            }
        }

        return null;
    }

    private void SetFolderTarget(PanelItemViewModel target, bool startTimer, bool readyImmediately)
    {
        if (_folderTargetItem == target)
        {
            return;
        }

        ClearFolderTarget();
        _folderTargetItem = target;
        target.IsFolderDropTarget = true;

        if (readyImmediately)
        {
            _folderCreateReady = true;
            return;
        }

        if (startTimer)
        {
            _folderCreateReady = false;
            _folderHoverTimer.Start();
        }
    }

    private void ClearFolderTarget()
    {
        _folderHoverTimer.Stop();
        _folderCreateReady = false;

        if (_folderTargetItem is not null)
        {
            _folderTargetItem.IsFolderDropTarget = false;
            _folderTargetItem = null;
        }
    }

    private void FolderHoverTimer_Tick(object? sender, EventArgs e)
    {
        _folderHoverTimer.Stop();
        if (_isDragging && _folderTargetItem is not null)
        {
            _folderCreateReady = true;
        }
    }

    private (PanelItemViewModel? Item, bool IsOverCenter) HitTestItemSlot(Point rootPos)
    {
        if (DataContext is not QuickPanelViewModel viewModel)
        {
            return (null, false);
        }

        var itemsControl = FindMainItemsControl(GlassSurface, viewModel.FilteredItems);
        if (itemsControl is null)
        {
            return (null, false);
        }

        for (var i = 0; i < itemsControl.Items.Count; i++)
        {
            if (itemsControl.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container ||
                itemsControl.Items[i] is not PanelItemViewModel item)
            {
                continue;
            }

            var topLeft = container.TranslatePoint(new Point(0, 0), RootContainer);
            var rect = new Rect(topLeft, new Size(container.ActualWidth, container.ActualHeight));

            if (!rect.Contains(rootPos))
            {
                continue;
            }

            // Generous icon zone makes both folder drops and dwell-to-folder effortless to hit.
            var centerX = rect.Left + rect.Width / 2;
            var iconCenterY = rect.Top + 36;
            var isOverIcon = Math.Abs(rootPos.X - centerX) <= 36 && Math.Abs(rootPos.Y - iconCenterY) <= 36;

            return (item, isOverIcon);
        }

        return (null, false);
    }

    private static ItemsControl? FindMainItemsControl(DependencyObject root, object expectedItemsSource)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ItemsControl ic && ReferenceEquals(ic.ItemsSource, expectedItemsSource))
            {
                return ic;
            }

            var nested = FindMainItemsControl(child, expectedItemsSource);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private void ItemTile_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(InternalItemDragFormat))
        {
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }
        else if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Link;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    private async void ItemTile_Drop(object sender, DragEventArgs e)
    {
        if (DataContext is not QuickPanelViewModel panelViewModel ||
            sender is not FrameworkElement { DataContext: PanelItemViewModel targetItem })
        {
            return;
        }

        if (e.Data.GetDataPresent(InternalItemDragFormat) &&
            e.Data.GetData(InternalItemDragFormat) is Guid draggedItemId)
        {
            e.Handled = true;

            if (draggedItemId == targetItem.Id)
            {
                return;
            }

            if (targetItem.IsGroup)
            {
                await panelViewModel.MoveItemToFolderAsync(draggedItemId, targetItem.Id);
            }
            else
            {
                await panelViewModel.ReorderItemAsync(draggedItemId, targetItem.Id);
            }

            return;
        }

        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] droppedPaths)
        {
            e.Handled = true;
            await panelViewModel.AddDroppedPathsAsync(droppedPaths);
        }
    }

    private void Breadcrumb_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(InternalItemDragFormat))
        {
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    private async void Breadcrumb_Drop(object sender, DragEventArgs e)
    {
        if (DataContext is not QuickPanelViewModel panelViewModel ||
            sender is not FrameworkElement { DataContext: BreadcrumbItemViewModel crumb })
        {
            return;
        }

        if (e.Data.GetDataPresent(InternalItemDragFormat) &&
            e.Data.GetData(InternalItemDragFormat) is Guid draggedItemId)
        {
            e.Handled = true;
            await panelViewModel.MoveItemToFolderAsync(draggedItemId, crumb.FolderId);
        }
    }

    private async void NavigateUp_Drop(object sender, DragEventArgs e)
    {
        if (DataContext is not QuickPanelViewModel panelViewModel)
        {
            return;
        }

        if (e.Data.GetDataPresent(InternalItemDragFormat) &&
            e.Data.GetData(InternalItemDragFormat) is Guid draggedItemId &&
            panelViewModel.Breadcrumbs.Count >= 2)
        {
            e.Handled = true;
            var parentCrumb = panelViewModel.Breadcrumbs[^2];
            await panelViewModel.MoveItemToFolderAsync(draggedItemId, parentCrumb.FolderId);
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Link;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        if (e.Data.GetData(DataFormats.FileDrop) is string[] droppedPaths &&
            DataContext is QuickPanelViewModel viewModel)
        {
            e.Handled = true;
            await viewModel.AddDroppedPathsAsync(droppedPaths);
        }
    }
}
