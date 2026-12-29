using System.Windows;
using System.Windows.Controls;

namespace FolderPanel.Presentation.Controls;

public partial class GlassPanel : UserControl
{
    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(GlassPanel),
            new PropertyMetadata(new CornerRadius(16)));

    public static readonly DependencyProperty GlowIntensityProperty =
        DependencyProperty.Register(nameof(GlowIntensity), typeof(double), typeof(GlassPanel),
            new PropertyMetadata(0.52));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public double GlowIntensity
    {
        get => (double)GetValue(GlowIntensityProperty);
        set => SetValue(GlowIntensityProperty, value);
    }

    public GlassPanel()
    {
        InitializeComponent();
    }

    public void ApplyBlurFallback(bool isBlurEnabled)
    {
        if (Template?.FindName("SurfaceBorder", this) is Border surface)
        {
            surface.SetResourceReference(
                Border.BackgroundProperty,
                isBlurEnabled ? "GlassSurfaceBrush" : "GlassSurfaceFallbackBrush");
        }
    }
}
