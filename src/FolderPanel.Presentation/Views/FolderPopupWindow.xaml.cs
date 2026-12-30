using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using FolderPanel.Presentation.ViewModels;

namespace FolderPanel.Presentation.Views;

/// <summary>
/// Floating folder popover window styled to match the main StashPanel surface,
/// with the same floating iOS-style drag ghost and live grid reflow.
/// </summary>
public partial class FolderPopupWindow : Window
{
    private Point? _pressPoint;
    private PanelItemViewModel? _pressedItem;
    private PanelItemViewModel? _draggingItem;
    private List<PanelItemViewModel>? _originalOrder;
    private PanelItemViewModel? _subfolderTarget;
    private bool _isDragging;
    private bool _isClosingInternally;
    private DragGhostWindow? _dragGhostWindow;

    public event Action<string[]>? FilesDropped;
    public event Action? DismissRequested;
    public event Action? DeactivatedOutside;

    public FolderPopupWindow(QuickPanelViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        PopupRoot.LostMouseCapture += (_, _) =>
        {
            if (_isDragging)
            {
                CancelActiveDrag();
            }
        };
    }

    public void AdaptSizeAndPosition(int itemCount, Point anchorScreenPoint)
    {
        const double outerMargin = 28;
        const double gridVerticalPadding = 20;
        const double tileWidth = 102;
        const double tileHeight = 108;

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

        var desiredWidth = Math.Clamp(columns * tileWidth + 24 + outerMargin, MinWidth, MaxWidth);
        var desiredHeight = Math.Clamp(rows * tileHeight + gridVerticalPadding + outerMargin, MinHeight, MaxHeight);

        Width = desiredWidth;
        Height = desiredHeight;

        var workArea = SystemParameters.WorkArea;
        var targetLeft = anchorScreenPoint.X - (desiredWidth / 2);
        var targetTop = anchorScreenPoint.Y + 8;

        if (targetTop + desiredHeight > workArea.Bottom - 8)
        {
            targetTop = anchorScreenPoint.Y - desiredHeight - 64;
        }

        Left = Math.Clamp(targetLeft, workArea.Left + 8, Math.Max(workArea.Left + 8, workArea.Right - desiredWidth - 8));
        Top = Math.Clamp(targetTop, workArea.Top + 8, Math.Max(workArea.Top + 8, workArea.Bottom - desiredHeight - 8));
    }

    public void PlayOpenAnimation()
    {
        PopupRoot.BeginAnimation(OpacityProperty, null);
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        PopupRoot.BeginAnimation(OpacityProperty, fade);
    }

    public void CloseInternally()
    {
        if (_isClosingInternally)
        {
            return;
        }

        _isClosingInternally = true;

        if (_isDragging)
        {
            ResetDragState();
        }
        else if (_dragGhostWindow is not null)
        {
            _dragGhostWindow.Close();
            _dragGhostWindow = null;
        }

        if (IsVisible)
        {
            Hide();
        }

        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_dragGhostWindow is not null)
        {
            _dragGhostWindow.Close();
            _dragGhostWindow = null;
        }

        _isDragging = false;
        base.OnClosed(e);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.A && Keyboard.Modifiers.HasFlag(ModifierKeys.Control) &&
            DataContext is QuickPanelViewModel vm)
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

            e.Handled = true;
            DismissRequested?.Invoke();
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (_isClosingInternally)
        {
            return;
        }

        if (_isDragging)
        {
            CancelActiveDrag();
        }

        if (DataContext is QuickPanelViewModel { IsSuppressingDeactivate: true })
        {
            return;
        }

        DeactivatedOutside?.Invoke();
    }

    private void PopupIcon_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PanelItemViewModel item })
        {
            _pressPoint = e.GetPosition(PopupRoot);
            _pressedItem = item;
        }
    }

    private void EmptyArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            return;
        }

        if (DataContext is QuickPanelViewModel { HasSelection: true } viewModel)
        {
            if (e.OriginalSource is FrameworkElement { DataContext: PanelItemViewModel })
            {
                return;
            }

            viewModel.ClearSelection();
        }
    }

    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var currentPos = e.GetPosition(PopupRoot);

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

            StartPopupDrag(_pressedItem, currentPos);
            return;
        }

        UpdatePopupDrag(currentPos);
    }

    private async void Window_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging)
        {
            e.Handled = true;
            await CompletePopupDragAsync(e.GetPosition(PopupRoot));
        }
    }

    private void PopupIcon_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging)
        {
            return;
        }

        if (sender is FrameworkElement { DataContext: PanelItemViewModel item } &&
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

            item.LaunchCommand.Execute(null);
        }
    }

    private void StartPopupDrag(PanelItemViewModel item, Point startPos)
    {
        if (DataContext is not QuickPanelViewModel viewModel)
        {
            return;
        }

        _isDragging = true;
        _draggingItem = item;
        _originalOrder = viewModel.PopupItems.ToList();
        item.IsDraggingSource = true;

        var textBrush = TryFindResource("TextPrimaryBrush") as Brush;
        _dragGhostWindow = new DragGhostWindow(item.Icon, item.Title, textBrush);
        PositionDragGhost(startPos);
        _dragGhostWindow.Show();

        Mouse.Capture(PopupRoot, CaptureMode.SubTree);
    }

    private void PositionDragGhost(Point pos)
    {
        _dragGhostWindow?.MoveToVisualPoint(PopupRoot, pos);
    }

    private void UpdatePopupDrag(Point pos)
    {
        PositionDragGhost(pos);

        if (_draggingItem is null || DataContext is not QuickPanelViewModel viewModel)
        {
            return;
        }

        var hoveredItem = HitTestPopupSlot(pos, viewModel.PopupItems);
        if (hoveredItem is null || hoveredItem == _draggingItem)
        {
            ClearSubfolderTarget();
            return;
        }

        // Hovering over a nested subfolder highlights it to drop inside.
        if (hoveredItem.IsGroup && !_draggingItem.IsGroup)
        {
            SetSubfolderTarget(hoveredItem);
            return;
        }

        ClearSubfolderTarget();

        var oldIndex = viewModel.PopupItems.IndexOf(_draggingItem);
        var newIndex = viewModel.PopupItems.IndexOf(hoveredItem);
        if (oldIndex >= 0 && newIndex >= 0 && oldIndex != newIndex)
        {
            viewModel.PopupItems.Move(oldIndex, newIndex);
        }
    }

    private async Task CompletePopupDragAsync(Point releasePos)
    {
        var dragged = _draggingItem;
        var subfolder = _subfolderTarget;
        var originalOrder = _originalOrder;

        ResetDragState();

        if (dragged is null || DataContext is not QuickPanelViewModel viewModel)
        {
            return;
        }

        // Released outside the popup window bounds -> move item directly to the main panel!
        var insideBounds = releasePos.X >= 0 && releasePos.Y >= 0 &&
            releasePos.X <= PopupRoot.ActualWidth && releasePos.Y <= PopupRoot.ActualHeight;

        if (!insideBounds)
        {
            await viewModel.MoveItemToFolderAsync(dragged.Id, targetFolderId: null);
            return;
        }

        // Released onto a nested subfolder -> move inside that subfolder.
        if (subfolder is not null && subfolder != dragged)
        {
            await viewModel.MoveItemToFolderAsync(dragged.Id, subfolder.Id);
            return;
        }

        // Released at a new slot inside the folder -> persist reordered position.
        if (originalOrder is not null)
        {
            var oldIndex = originalOrder.IndexOf(dragged);
            var newIndex = viewModel.PopupItems.IndexOf(dragged);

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
        ResetDragState();

        if (originalOrder is not null && DataContext is QuickPanelViewModel viewModel)
        {
            viewModel.PopupItems.Clear();
            foreach (var item in originalOrder)
            {
                viewModel.PopupItems.Add(item);
            }
        }
    }

    private void ResetDragState()
    {
        ClearSubfolderTarget();

        if (_draggingItem is not null)
        {
            _draggingItem.IsDraggingSource = false;
            _draggingItem = null;
        }

        _isDragging = false;
        _pressPoint = null;
        _pressedItem = null;
        _originalOrder = null;

        if (_dragGhostWindow is not null)
        {
            _dragGhostWindow.Close();
            _dragGhostWindow = null;
        }

        if (Mouse.Captured == PopupRoot)
        {
            Mouse.Capture(null);
        }
    }

    private void SetSubfolderTarget(PanelItemViewModel target)
    {
        if (_subfolderTarget == target)
        {
            return;
        }

        ClearSubfolderTarget();
        _subfolderTarget = target;
        target.IsFolderDropTarget = true;
    }

    private void ClearSubfolderTarget()
    {
        if (_subfolderTarget is not null)
        {
            _subfolderTarget.IsFolderDropTarget = false;
            _subfolderTarget = null;
        }
    }

    private PanelItemViewModel? HitTestPopupSlot(Point rootPos, object expectedItemsSource)
    {
        var itemsControl = FindMainItemsControl(PopupGlass, expectedItemsSource);
        if (itemsControl is null)
        {
            return null;
        }

        for (var i = 0; i < itemsControl.Items.Count; i++)
        {
            if (itemsControl.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container ||
                itemsControl.Items[i] is not PanelItemViewModel item)
            {
                continue;
            }

            var topLeft = container.TranslatePoint(new Point(0, 0), PopupRoot);
            var rect = new Rect(topLeft, new Size(container.ActualWidth, container.ActualHeight));

            if (rect.Contains(rootPos))
            {
                return item;
            }
        }

        return null;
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

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] droppedPaths)
        {
            e.Handled = true;
            FilesDropped?.Invoke(droppedPaths);
        }
    }
}
