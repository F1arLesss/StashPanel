using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace FolderPanel.Presentation.Views;

/// <summary>
/// Lightweight, click-through floating window that renders the dragged item icon and label
/// without being clipped by the bounds of a smaller popover window.
/// </summary>
internal sealed class DragGhostWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    private readonly Image _iconImage;
    private readonly TextBlock _labelText;

    public DragGhostWindow(ImageSource? icon, string title, Brush? textForeground)
    {
        Width = 128;
        Height = 120;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;

        _iconImage = new Image
        {
            Source = icon,
            Width = 48,
            Height = 48,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 16,
                ShadowDepth = 6,
                Direction = 270,
                Opacity = 0.45
            }
        };
        RenderOptions.SetBitmapScalingMode(_iconImage, BitmapScalingMode.HighQuality);

        _labelText = new TextBlock
        {
            Text = title,
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Foreground = textForeground ?? Brushes.White,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            LineHeight = 14.5,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            MaxHeight = 29,
            Margin = new Thickness(0, 5, 0, 0)
        };
        TextOptions.SetTextFormattingMode(_labelText, TextFormattingMode.Display);

        var stack = new StackPanel
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Width = 92,
            Margin = new Thickness(0, 12, 0, 0),
            RenderTransformOrigin = new Point(0.5, 0.35),
            RenderTransform = new ScaleTransform(1.10, 1.10)
        };
        stack.Children.Add(_iconImage);
        stack.Children.Add(_labelText);

        Content = stack;
    }

    public void MoveToVisualPoint(Visual relativeTo, Point localPoint)
    {
        var screenPx = relativeTo.PointToScreen(localPoint);
        var source = PresentationSource.FromVisual(relativeTo);
        var dipPoint = source?.CompositionTarget is not null
            ? source.CompositionTarget.TransformFromDevice.Transform(screenPx)
            : screenPx;

        Left = dipPoint.X - (Width / 2);
        Top = dipPoint.Y - 38;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        var exStyle = GetWindowLong(hwnd, GwlExStyle);
        SetWindowLong(hwnd, GwlExStyle, exStyle | WsExTransparent | WsExToolWindow | WsExNoActivate);
    }

    protected override void OnClosed(EventArgs e)
    {
        _iconImage.Source = null;
        base.OnClosed(e);
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
