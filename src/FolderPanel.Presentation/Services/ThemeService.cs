using System.Windows;
using FolderPanel.Core.Abstractions;
using FolderPanel.Core.Models;
using Microsoft.Extensions.Logging;

namespace FolderPanel.Presentation.Services;

/// <summary>
/// Manages dynamic visual themes without requiring component rewrites or app restarts.
/// </summary>
public sealed class ThemeService
{
    private readonly IUserPreferencesRepository _preferencesRepository;
    private readonly ILogger<ThemeService> _logger;
    private UserPreferencesModel _preferences = new();

    public IReadOnlyList<AppThemeInfo> AvailableThemes { get; } =
    [
        new("dark-glass", "Dark Glass", "Themes/Colors.xaml"),
        new("midnight-plum", "Midnight Plum", "Themes/ThemeMidnightPlum.xaml"),
        new("frost-slate", "Frost Slate", "Themes/ThemeFrostSlate.xaml")
    ];

    public string CurrentThemeId => _preferences.ThemeId;

    public ThemeService(
        IUserPreferencesRepository preferencesRepository,
        ILogger<ThemeService> logger)
    {
        _preferencesRepository = preferencesRepository;
        _logger = logger;
    }

    public async Task InitializeAsync()
    {
        _preferences = await _preferencesRepository.LoadAsync();
        ApplyThemeDictionary(_preferences.ThemeId);
    }

    public async Task SetThemeAsync(string themeId)
    {
        var theme = AvailableThemes.FirstOrDefault(t => t.Id == themeId) ?? AvailableThemes[0];
        _preferences.ThemeId = theme.Id;

        ApplyThemeDictionary(theme.Id);
        await _preferencesRepository.SaveAsync(_preferences);
        _logger.LogInformation("Applied visual theme '{ThemeId}'.", theme.Id);
    }

    private void ApplyThemeDictionary(string themeId)
    {
        var app = System.Windows.Application.Current;
        if (app is null)
        {
            return;
        }

        var theme = AvailableThemes.FirstOrDefault(t => t.Id == themeId) ?? AvailableThemes[0];
        var dictionaryUri = new Uri(theme.ResourceUri, UriKind.Relative);
        var newDictionary = new ResourceDictionary { Source = dictionaryUri };

        var merged = app.Resources.MergedDictionaries;
        if (merged.Count > 0)
        {
            merged[0] = newDictionary;
        }
        else
        {
            merged.Add(newDictionary);
        }
    }
}
