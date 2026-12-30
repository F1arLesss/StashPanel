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
    private bool _isSettlingAnimation;
    private bool _tiltLoopAttached;
    private Point _targetDragPos;
    private Point _lastRenderPos;
    private DateTime _lastRenderTimeUtc;
    private DateTime _lastReflowUtc;
    private double _smoothedVelocityX;
    private double _currentTiltAngle;
    private bool _popupRecededForDragExit;

    public PanelWindow(QuickPanelViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        _folderHoverTimer = new DispatcherTimer { Interval = FolderCreateDelay };
        _folderHoverTimer.Tick += FolderHoverTimer_Tick;

        RootContainer.LostMouseCapture += (_, _) =>
        {
            if (_isDragging && !_isSettlingAnimation)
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
        // Fixed centered position and 4x3 capacity (12 items) so the popover never jumps
        // around the panel when adding or removing items. Show scrollbar strictly after 12 items.
        PopupItemsScrollViewer.VerticalScrollBarVisibility = itemCount > 12
            ? ScrollBarVisibility.Auto
            : ScrollBarVisibility.Disabled;

        if (itemCount <= 12)
        {
            PopupItemsScrollViewer.ScrollToTop();
        }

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
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            return;
        }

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
        // Panel is fixed and centered on screen by default; dragging is disabled.
    }

    private Rect GetFolderPopoverRectInRoot()
    {
        var popupTopLeft = FolderPopoverHost.TranslatePoint(new Point(0, 0), RootContainer);
        return new Rect(popupTopLeft, new Size(FolderPopoverHost.ActualWidth, FolderPopoverHost.ActualHeight));
    }

    private void AnimateFolderPopoverState(double targetScale, double targetOpacity, int durationMs)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(durationMs);
        FolderPopoverHost.BeginAnimation(OpacityProperty, new DoubleAnimation(FolderPopoverHost.Opacity, targetOpacity, duration) { EasingFunction = ease });
        FolderPopoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(FolderPopoverScale.ScaleX, targetScale, duration) { EasingFunction = ease });
        FolderPopoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(FolderPopoverScale.ScaleY, targetScale, duration) { EasingFunction = ease });
    }

    private void RestoreFolderPopoverVisual()
    {
        if (_popupRecededForDragExit)
        {
            _popupRecededForDragExit = false;
            AnimateFolderPopoverState(1.0, 1.0, 140);
        }
    }

    private void AnimateMainItemPopIn(Guid itemId)
    {
        if (DataContext is not QuickPanelViewModel viewModel)
        {
            return;
        }

        var mainIc = FindMainItemsControl(GlassSurface, viewModel.FilteredItems);
        if (mainIc is null)
        {
            return;
        }

        mainIc.UpdateLayout();
        var item = viewModel.Items.FirstOrDefault(x => x.Id == itemId);
        if (item is null)
        {
            return;
        }

        var idx = mainIc.Items.IndexOf(item);
        if (idx < 0 || mainIc.ItemContainerGenerator.ContainerFromIndex(idx) is not FrameworkElement container)
        {
            return;
        }

        var scale = new ScaleTransform(0.72, 0.72);
        container.RenderTransformOrigin = new Point(0.5, 0.5);
        container.RenderTransform = scale;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(210);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.72, 1.0, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.72, 1.0, duration) { EasingFunction = ease });
        container.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, duration) { EasingFunction = ease });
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

            // Never start dragging while selecting (Ctrl held or any items currently selected).
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ||
                DataContext is QuickPanelViewModel { HasSelection: true })
            {
                return;
            }

            var diff = currentPos - _pressPoint.Value;
            if (Math.Abs(diff.X) < 10 && Math.Abs(diff.Y) < 10)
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

        if (item.IsGroup)
        {
            DragGhostImage.Visibility = Visibility.Collapsed;
            DragGhostImage.Source = null;

            DragGhostFolderCard.Source = item.Icon;
            DragGhostFolderCard.PreviewIcons = item.PreviewIcons;
            DragGhostFolderCard.HasPreviewIcons = item.HasPreviewIcons;
            DragGhostFolderCard.ItemCount = item.ChildCount;
            DragGhostFolderCard.ShowCountBadge = item.ShowChildCountBadge;
            DragGhostFolderCard.ShadowIntensity = viewModel.ShadowIntensity;
            DragGhostFolderCard.Visibility = Visibility.Visible;
        }
        else
        {
            DragGhostFolderCard.Visibility = Visibility.Collapsed;
            DragGhostFolderCard.Source = null;
            DragGhostFolderCard.PreviewIcons = null;

            DragGhostImage.Source = item.Icon;
            DragGhostImage.Visibility = Visibility.Visible;
        }

        DragGhostText.Text = item.Title;
        DragGhost.Opacity = 1.0;
        DragGhost.Visibility = Visibility.Visible;
        _targetDragPos = startPos;
        _lastRenderPos = startPos;
        _lastRenderTimeUtc = DateTime.UtcNow;
        _lastReflowUtc = DateTime.MinValue;
        _smoothedVelocityX = 0;
        _currentTiltAngle = 0;
        DragGhostRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        DragGhostRotate.Angle = 0;
        DragGhostTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        DragGhostTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        PositionDragGhost(startPos);
        AttachTiltLoop();

        // Lift animation: smooth scale-up and deeper shadow on pickup.
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        DragGhostScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, 1.12, TimeSpan.FromMilliseconds(130)) { EasingFunction = easeOut });
        DragGhostScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, 1.12, TimeSpan.FromMilliseconds(130)) { EasingFunction = easeOut });
        DragGhostShadow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty, new DoubleAnimation(0.24, 0.50, TimeSpan.FromMilliseconds(130)) { EasingFunction = easeOut });
        DragGhostShadow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.BlurRadiusProperty, new DoubleAnimation(10, 20, TimeSpan.FromMilliseconds(130)) { EasingFunction = easeOut });

        Mouse.Capture(RootContainer, CaptureMode.SubTree);
    }

    private void PositionDragGhost(Point pos)
    {
        _targetDragPos = pos;
        DragGhostTranslate.X = pos.X - (DragGhost.Width / 2);
        DragGhostTranslate.Y = pos.Y - 28;
    }

    private void AttachTiltLoop()
    {
        if (!_tiltLoopAttached)
        {
            _tiltLoopAttached = true;
            CompositionTarget.Rendering += OnDragTiltRendering;
        }
    }

    private void DetachTiltLoop()
    {
        if (_tiltLoopAttached)
        {
            _tiltLoopAttached = false;
            CompositionTarget.Rendering -= OnDragTiltRendering;
        }
    }

    private void OnDragTiltRendering(object? sender, EventArgs e)
    {
        if (!_isDragging || _isSettlingAnimation)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var dt = Math.Clamp((now - _lastRenderTimeUtc).TotalSeconds, 0.004, 0.05);
        _lastRenderTimeUtc = now;

        var rawVelocityX = (_targetDragPos.X - _lastRenderPos.X) / dt;
        _lastRenderPos = _targetDragPos;

        // Low-pass filter mouse velocity and apply frame-rate-independent spring damping.
        var velLerp = 1.0 - Math.Exp(-14.0 * dt);
        _smoothedVelocityX += (rawVelocityX - _smoothedVelocityX) * velLerp;

        var targetAngle = Math.Clamp(_smoothedVelocityX * 0.011, -12.0, 12.0);
        var angleLerp = 1.0 - Math.Exp(-16.0 * dt);
        _currentTiltAngle += (targetAngle - _currentTiltAngle) * angleLerp;

        if (Math.Abs(_currentTiltAngle) < 0.04 && Math.Abs(targetAngle) < 0.04)
        {
            _currentTiltAngle = 0;
        }

        DragGhostRotate.Angle = _currentTiltAngle;
    }

    private async Task AnimateMoveWithReflowAsync(ItemsControl? itemsControl, Func<Task> moveAction)
    {
        if (itemsControl is null)
        {
            await moveAction();
            return;
        }

        var oldVisualPositions = SnapshotVisualPositions(itemsControl);
        await moveAction();
        ApplyReflowAnimations(itemsControl, oldVisualPositions);
    }

    private Dictionary<PanelItemViewModel, Point> SnapshotVisualPositions(ItemsControl itemsControl)
    {
        var oldVisualPositions = new Dictionary<PanelItemViewModel, Point>();
        for (var i = 0; i < itemsControl.Items.Count; i++)
        {
            if (itemsControl.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement container &&
                itemsControl.Items[i] is PanelItemViewModel item)
            {
                oldVisualPositions[item] = container.TranslatePoint(new Point(0, 0), RootContainer);
            }
        }

        return oldVisualPositions;
    }

    private void ApplyReflowAnimations(ItemsControl itemsControl, Dictionary<PanelItemViewModel, Point> oldVisualPositions)
    {
        itemsControl.UpdateLayout();

        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        for (var i = 0; i < itemsControl.Items.Count; i++)
        {
            if (itemsControl.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container ||
                itemsControl.Items[i] is not PanelItemViewModel item ||
                item == _draggingItem ||
                !oldVisualPositions.TryGetValue(item, out var oldVisualPos))
            {
                continue;
            }

            if (container.RenderTransform is not TranslateTransform translate)
            {
                translate = new TranslateTransform();
                container.RenderTransform = translate;
            }

            // Compute logical layout position by subtracting the currently active transform offset.
            var currentVisualPos = container.TranslatePoint(new Point(0, 0), RootContainer);
            var layoutPos = new Point(currentVisualPos.X - translate.X, currentVisualPos.Y - translate.Y);

            var dx = oldVisualPos.X - layoutPos.X;
            var dy = oldVisualPos.Y - layoutPos.Y;
            if (Math.Abs(dx) < 1 && Math.Abs(dy) < 1)
            {
                continue;
            }

            translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = easeOut });
            translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = easeOut });
        }
    }

    private void AnimateMoveWithReflow(ItemsControl? itemsControl, Action moveAction)
    {
        if (itemsControl is null)
        {
            moveAction();
            return;
        }

        var oldVisualPositions = SnapshotVisualPositions(itemsControl);
        moveAction();
        _lastReflowUtc = DateTime.UtcNow;
        ApplyReflowAnimations(itemsControl, oldVisualPositions);
    }

    private Task AnimateGhostToTargetAsync(Point targetTopLeft, double targetScale, double targetOpacity, int durationMs, bool easeIn)
    {
        var tcs = new TaskCompletionSource();
        IEasingFunction ease = easeIn
            ? new CubicEase { EasingMode = EasingMode.EaseIn }
            : new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(durationMs);

        var xAnim = new DoubleAnimation(DragGhostTranslate.X, targetTopLeft.X, duration) { EasingFunction = ease };
        var yAnim = new DoubleAnimation(DragGhostTranslate.Y, targetTopLeft.Y, duration) { EasingFunction = ease };
        var scaleXAnim = new DoubleAnimation(DragGhostScale.ScaleX, targetScale, duration) { EasingFunction = ease };
        var scaleYAnim = new DoubleAnimation(DragGhostScale.ScaleY, targetScale, duration) { EasingFunction = ease };
        var rotateAnim = new DoubleAnimation(DragGhostRotate.Angle, 0, duration) { EasingFunction = ease };
        var opacityAnim = new DoubleAnimation(DragGhost.Opacity, targetOpacity, duration) { EasingFunction = ease };

        xAnim.Completed += (_, _) => tcs.TrySetResult();

        DragGhostTranslate.BeginAnimation(TranslateTransform.XProperty, xAnim);
        DragGhostTranslate.BeginAnimation(TranslateTransform.YProperty, yAnim);
        DragGhostScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleXAnim);
        DragGhostScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleYAnim);
        DragGhostRotate.BeginAnimation(RotateTransform.AngleProperty, rotateAnim);
        DragGhost.BeginAnimation(OpacityProperty, opacityAnim);

        return tcs.Task;
    }

    private Point? GetItemGhostTopLeft(PanelItemViewModel item, bool inPopup)
    {
        var itemsControl = inPopup
            ? PopupItemsControl
            : (DataContext is QuickPanelViewModel vm ? FindMainItemsControl(GlassSurface, vm.FilteredItems) : null);

        if (itemsControl is null)
        {
            return null;
        }

        var idx = itemsControl.Items.IndexOf(item);
        if (idx < 0 || itemsControl.ItemContainerGenerator.ContainerFromIndex(idx) is not FrameworkElement container)
        {
            return null;
        }

        var slotTopLeft = container.TranslatePoint(new Point(0, 0), RootContainer);
        return new Point(slotTopLeft.X + (container.ActualWidth - DragGhost.Width) / 2, slotTopLeft.Y + 6);
    }

    private void UpdateInternalDrag(Point pos)
    {
        PositionDragGhost(pos);

        if (_draggingItem is null || DataContext is not QuickPanelViewModel viewModel)
        {
            return;
        }

        var canReflow = (DateTime.UtcNow - _lastReflowUtc).TotalMilliseconds >= 95;

        if (_draggingFromPopup)
        {
            var insidePopup = GetFolderPopoverRectInRoot().Contains(pos);
            if (!insidePopup && !_popupRecededForDragExit)
            {
                _popupRecededForDragExit = true;
                AnimateFolderPopoverState(0.955, 0.68, 130);
            }
            else if (insidePopup && _popupRecededForDragExit)
            {
                _popupRecededForDragExit = false;
                AnimateFolderPopoverState(1.0, 1.0, 130);
            }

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
            if (!canReflow)
            {
                return;
            }

            var pOld = viewModel.PopupItems.IndexOf(_draggingItem);
            var pNew = viewModel.PopupItems.IndexOf(hoveredPopupItem);
            if (pOld >= 0 && pNew >= 0 && pOld != pNew)
            {
                AnimateMoveWithReflow(PopupItemsControl, () => viewModel.PopupItems.Move(pOld, pNew));
            }
            return;
        }

        var (hoveredItem, _) = HitTestItemSlot(pos);

        if (hoveredItem is null || hoveredItem == _draggingItem)
        {
            ClearFolderTarget();
            return;
        }

        // Dragging over an existing folder — highlight immediately to move into it on drop.
        // Never swap the folder away while the user is dragging an item onto it.
        if (hoveredItem.IsGroup && !_draggingItem.IsGroup)
        {
            SetFolderTarget(hoveredItem, startTimer: false, readyImmediately: true);
            return;
        }

        // Dragging over any other item -> smooth live reorder reflow (with cooldown hysteresis).
        ClearFolderTarget();
        if (!canReflow)
        {
            return;
        }

        var oldIndex = viewModel.Items.IndexOf(_draggingItem);
        var newIndex = viewModel.Items.IndexOf(hoveredItem);
        if (oldIndex >= 0 && newIndex >= 0 && oldIndex != newIndex)
        {
            var mainIc = FindMainItemsControl(GlassSurface, viewModel.FilteredItems);
            AnimateMoveWithReflow(mainIc, () => viewModel.Items.Move(oldIndex, newIndex));
        }
    }

    private async Task CompleteInternalDragAsync(Point releasePos)
    {
        if (_isSettlingAnimation)
        {
            return;
        }

        var dragged = _draggingItem;
        var fromPopup = _draggingFromPopup;
        var target = _folderTargetItem;
        var folderReady = _folderCreateReady;
        var originalOrder = _originalOrder;

        _isSettlingAnimation = true;
        DetachTiltLoop();
        RestoreFolderPopoverVisual();
        _folderHoverTimer.Stop();
        if (Mouse.Captured == RootContainer)
        {
            Mouse.Capture(null);
        }

        if (dragged is null || DataContext is not QuickPanelViewModel viewModel)
        {
            _isSettlingAnimation = false;
            ResetDragState();
            return;
        }

        try
        {
            if (fromPopup)
            {
                var popupTopLeft = FolderPopoverHost.TranslatePoint(new Point(0, 0), RootContainer);
                var popupRect = new Rect(popupTopLeft, new Size(FolderPopoverHost.ActualWidth, FolderPopoverHost.ActualHeight));

                if (!popupRect.Contains(releasePos))
                {
                    // Folder stays open; fade ghost out, smoothly slide remaining folder items, and pop item onto main panel.
                    RestoreFolderPopoverVisual();
                    await AnimateGhostToTargetAsync(new Point(releasePos.X - (DragGhost.Width / 2), releasePos.Y - 28), 0.88, 0.0, 125, easeIn: true);
                    ResetDragState();
                    await AnimateMoveWithReflowAsync(PopupItemsControl, () => viewModel.MoveItemToFolderAsync(dragged.Id, targetFolderId: null));
                    AnimateMainItemPopIn(dragged.Id);
                    return;
                }

                if (target is not null && target.IsGroup && target != dragged && folderReady)
                {
                    var folderDest = GetItemGhostTopLeft(target, inPopup: true);
                    if (folderDest.HasValue)
                    {
                        await AnimateGhostToTargetAsync(folderDest.Value, 0.22, 0.0, 150, easeIn: true);
                    }

                    ResetDragState();
                    await AnimateMoveWithReflowAsync(PopupItemsControl, () => viewModel.MoveItemToFolderAsync(dragged.Id, target.Id));
                    return;
                }

                var settlePopupDest = GetItemGhostTopLeft(dragged, inPopup: true);
                if (settlePopupDest.HasValue)
                {
                    await AnimateGhostToTargetAsync(settlePopupDest.Value, 1.0, 1.0, 155, easeIn: false);
                }

                ResetDragState();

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

            // Drop onto an existing folder -> suck-into-folder animation + smooth neighbor reflow!
            if (target is not null && target.IsGroup && folderReady)
            {
                var folderDest = GetItemGhostTopLeft(target, inPopup: false);
                if (folderDest.HasValue)
                {
                    await AnimateGhostToTargetAsync(folderDest.Value, 0.22, 0.0, 150, easeIn: true);
                }

                ResetDragState();
                var mainIc = FindMainItemsControl(GlassSurface, viewModel.FilteredItems);
                await AnimateMoveWithReflowAsync(mainIc, () => viewModel.MoveItemToFolderAsync(dragged.Id, target.Id));
                return;
            }

            // Settle smoothly into final slot before persisting.
            var settleDest = GetItemGhostTopLeft(dragged, inPopup: false);
            if (settleDest.HasValue)
            {
                await AnimateGhostToTargetAsync(settleDest.Value, 1.0, 1.0, 160, easeIn: false);
            }

            ResetDragState();

            // Persist the live-reordered slot if it changed from the original index.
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
        finally
        {
            _isSettlingAnimation = false;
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
        DetachTiltLoop();
        RestoreFolderPopoverVisual();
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
        _smoothedVelocityX = 0;
        _currentTiltAngle = 0;

        DragGhostTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        DragGhostTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        DragGhost.BeginAnimation(OpacityProperty, null);
        DragGhostScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        DragGhostScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        DragGhostRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        DragGhost.Opacity = 1.0;
        DragGhostScale.ScaleX = 1.0;
        DragGhostScale.ScaleY = 1.0;
        DragGhostRotate.Angle = 0;
        DragGhostTranslate.X = 0;
        DragGhostTranslate.Y = 0;

        DragGhost.Visibility = Visibility.Collapsed;
        DragGhostImage.Source = null;
        DragGhostFolderCard.Visibility = Visibility.Collapsed;
        DragGhostFolderCard.Source = null;
        DragGhostFolderCard.PreviewIcons = null;

        if (Mouse.Captured == RootContainer)
        {
            Mouse.Capture(null);
        }
    }

    private Rect GetLogicalSlotRect(FrameworkElement container)
    {
        var visualTopLeft = container.TranslatePoint(new Point(0, 0), RootContainer);
        if (container.RenderTransform is TranslateTransform translate)
        {
            visualTopLeft = new Point(visualTopLeft.X - translate.X, visualTopLeft.Y - translate.Y);
        }

        return new Rect(visualTopLeft, new Size(container.ActualWidth, container.ActualHeight));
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

            if (GetLogicalSlotRect(container).Contains(rootPos))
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

            var rect = GetLogicalSlotRect(container);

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
