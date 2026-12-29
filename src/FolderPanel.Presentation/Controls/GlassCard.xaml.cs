using System.Windows;
using System.Windows.Controls;

namespace FolderPanel.Presentation.Controls;

public partial class GlassCard : UserControl
{
    public static readonly DependencyProperty CardPaddingProperty =
        DependencyProperty.Register(nameof(CardPadding), typeof(Thickness), typeof(GlassCard),
            new PropertyMetadata(new Thickness(14, 11, 14, 11)));

    public Thickness CardPadding
    {
        get => (Thickness)GetValue(CardPaddingProperty);
        set => SetValue(CardPaddingProperty, value);
    }

    public GlassCard()
    {
        InitializeComponent();
    }
}
