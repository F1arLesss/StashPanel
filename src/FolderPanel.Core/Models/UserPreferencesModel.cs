namespace FolderPanel.Core.Models;

/// <summary>
/// Persistent settings for the single universal floating quick-access panel.
/// </summary>
public sealed class UserPreferencesModel
{
    public const string DefaultHotkeyGesture = "Win+Alt+Space";

    public const double DefaultWidth = 680;
    public const double DefaultHeight = 450;
    public const double MinWidth = 680;
    public const double MinHeight = 450;
    public const double MinOpacity = 0.35;
    public const double MaxOpacity = 1.0;
    public const double MinCornerRadius = 6;
    public const double MaxCornerRadius = 28;
    public const double MinSpacing = 0;
    public const double MaxSpacing = 20;
    public const int MinColumns = 0;
    public const int MaxColumns = 8;

    public string ThemeId { get; set; } = "dark-glass";
    public string HotkeyGesture { get; set; } = DefaultHotkeyGesture;
    public bool HotkeysEnabled { get; set; } = true;
    public bool StartWithWindows { get; set; }

    // Single universal panel geometry and behavior
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double Width { get; set; } = DefaultWidth;
    public double Height { get; set; } = DefaultHeight;
    public bool IsTopmost { get; set; } = true;
    public bool HideOnDeactivate { get; set; } = true;

    // Glassmorphism appearance
    public double Opacity { get; set; } = 0.96;
    public double CornerRadius { get; set; } = 16;
    public double GlowIntensity { get; set; } = 0.28;
    public double ShadowIntensity { get; set; } = 0.48;
    public int Columns { get; set; }
    public double ItemSpacing { get; set; } = 5;

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(ThemeId))
        {
            ThemeId = "dark-glass";
        }

        if (string.IsNullOrWhiteSpace(HotkeyGesture))
        {
            HotkeyGesture = DefaultHotkeyGesture;
        }

        if (double.IsNaN(Width) || double.IsInfinity(Width) || Width < MinWidth)
        {
            Width = DefaultWidth;
        }

        if (double.IsNaN(Height) || double.IsInfinity(Height) || Height < MinHeight)
        {
            Height = DefaultHeight;
        }

        if (Left.HasValue && (double.IsNaN(Left.Value) || double.IsInfinity(Left.Value)))
        {
            Left = null;
        }

        if (Top.HasValue && (double.IsNaN(Top.Value) || double.IsInfinity(Top.Value)))
        {
            Top = null;
        }

        Opacity = double.IsNaN(Opacity) || double.IsInfinity(Opacity)
            ? 0.96
            : Math.Clamp(Opacity, MinOpacity, MaxOpacity);

        CornerRadius = double.IsNaN(CornerRadius) || double.IsInfinity(CornerRadius)
            ? 16
            : Math.Clamp(CornerRadius, MinCornerRadius, MaxCornerRadius);

        GlowIntensity = double.IsNaN(GlowIntensity) || double.IsInfinity(GlowIntensity)
            ? 0.28
            : Math.Clamp(GlowIntensity, 0.0, 1.0);

        ShadowIntensity = double.IsNaN(ShadowIntensity) || double.IsInfinity(ShadowIntensity)
            ? 0.48
            : Math.Clamp(ShadowIntensity, 0.0, 1.0);

        Columns = Math.Clamp(Columns, MinColumns, MaxColumns);

        ItemSpacing = double.IsNaN(ItemSpacing) || double.IsInfinity(ItemSpacing)
            ? 5
            : Math.Clamp(ItemSpacing, MinSpacing, MaxSpacing);
    }
}
