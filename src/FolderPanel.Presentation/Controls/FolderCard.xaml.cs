using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FolderPanel.Presentation.Controls;

public partial class FolderCard : UserControl
{
    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.Register(nameof(Source), typeof(ImageSource), typeof(FolderCard),
            new PropertyMetadata(null));

    public static readonly DependencyProperty ItemCountProperty =
        DependencyProperty.Register(nameof(ItemCount), typeof(int), typeof(FolderCard),
            new PropertyMetadata(0));

    public static readonly DependencyProperty ShowCountBadgeProperty =
        DependencyProperty.Register(nameof(ShowCountBadge), typeof(bool), typeof(FolderCard),
            new PropertyMetadata(false));

    public static readonly DependencyProperty ShadowIntensityProperty =
        DependencyProperty.Register(nameof(ShadowIntensity), typeof(double), typeof(FolderCard),
            new PropertyMetadata(0.45, OnShadowIntensityChanged));

    public static readonly DependencyProperty PreviewIconsProperty =
        DependencyProperty.Register(nameof(PreviewIcons), typeof(IEnumerable<ImageSource>), typeof(FolderCard),
            new PropertyMetadata(null));

    public static readonly DependencyProperty HasPreviewIconsProperty =
        DependencyProperty.Register(nameof(HasPreviewIcons), typeof(bool), typeof(FolderCard),
            new PropertyMetadata(false));

    public IEnumerable<ImageSource>? PreviewIcons
    {
        get => (IEnumerable<ImageSource>?)GetValue(PreviewIconsProperty);
        set => SetValue(PreviewIconsProperty, value);
    }

    public bool HasPreviewIcons
    {
        get => (bool)GetValue(HasPreviewIconsProperty);
        set => SetValue(HasPreviewIconsProperty, value);
    }

    public ImageSource? Source
    {
        get => (ImageSource?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public int ItemCount
    {
        get => (int)GetValue(ItemCountProperty);
        set => SetValue(ItemCountProperty, value);
    }

    public bool ShowCountBadge
    {
        get => (bool)GetValue(ShowCountBadgeProperty);
        set => SetValue(ShowCountBadgeProperty, value);
    }

    public double ShadowIntensity
    {
        get => (double)GetValue(ShadowIntensityProperty);
        set => SetValue(ShadowIntensityProperty, value);
    }

    public FolderCard()
    {
        InitializeComponent();
    }

    private static void OnShadowIntensityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FolderCard card && e.NewValue is double intensity)
        {
            card.ShadowEffect.Opacity = Math.Clamp(intensity, 0.0, 1.0);
        }
    }
}
