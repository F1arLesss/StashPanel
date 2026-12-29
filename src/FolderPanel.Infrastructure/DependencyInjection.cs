using FolderPanel.Core.Abstractions;
using FolderPanel.Core.Configuration;
using FolderPanel.Infrastructure.Platform;
using FolderPanel.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FolderPanel.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var appSettings = configuration
            .GetSection(AppSettings.SectionName)
            .Get<AppSettings>() ?? new AppSettings();

        var appPaths = new AppPaths(appSettings.Storage);
        appPaths.EnsureDirectoriesExist();

        services.Configure<AppSettings>(configuration.GetSection(AppSettings.SectionName));
        services.AddSingleton(appPaths);
        services.AddSingleton<IPlatformService, WindowsPlatformService>();
        services.AddSingleton<IPathInfoService, WindowsPathInfoService>();
        services.AddSingleton<IItemLauncher, WindowsItemLauncher>();
        services.AddSingleton<IGlobalHotkeyService, WindowsGlobalHotkeyService>();
        services.AddSingleton<IAutoStartService, WindowsAutoStartService>();
        services.AddSingleton<IPanelItemRepository, JsonPanelItemRepository>();
        services.AddSingleton<IUserPreferencesRepository, JsonUserPreferencesRepository>();

        return services;
    }
}
