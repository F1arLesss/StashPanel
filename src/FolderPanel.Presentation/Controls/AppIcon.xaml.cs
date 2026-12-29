using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FolderPanel.Presentation.Controls;

public partial class AppIcon : UserControl
{
    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.Register(nameof(Source), typeof(ImageSource), typeof(AppIcon),
            new PropertyMetadata(null));

    public static readonly DependencyProperty ShowMissingBadgeProperty =
        DependencyProperty.Register(nameof(ShowMissingBadge), typeof(bool), typeof(AppIcon),
            new PropertyMetadata(false));

    public static readonly DependencyProperty ShadowIntensityProperty =
        DependencyProperty.Register(nameof(ShadowIntensity), typeof(double), typeof(AppIcon),
            new PropertyMetadata(0.45, OnShadowIntensityChanged));

    public ImageSource? Source
    {
        get => (ImageSource?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public bool ShowMissingBadge
    {
        get => (bool)GetValue(ShowMissingBadgeProperty);
        set => SetValue(ShowMissingBadgeProperty, value);
    }

    public double ShadowIntensity
    {
        get => (double)GetValue(ShadowIntensityProperty);
        set => SetValue(ShadowIntensityProperty, value);
    }

    public AppIcon()
    {
        InitializeComponent();
    }

    private static void OnShadowIntensityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AppIcon icon && e.NewValue is double intensity)
        {
            icon.ShadowEffect.Opacity = Math.Clamp(intensity, 0.0, 1.0);
        }
    }
}
