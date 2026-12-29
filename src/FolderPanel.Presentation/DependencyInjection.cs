using FolderPanel.Core.Abstractions;
using FolderPanel.Presentation.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FolderPanel.Presentation;

public static class DependencyInjection
{
    public static IServiceCollection AddPresentation(this IServiceCollection services)
    {
        services.AddSingleton<IApplicationInfo, ApplicationInfo>();
        services.AddSingleton<IExceptionHandler, GlobalExceptionHandler>();
        services.AddSingleton<ItemIconProvider>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<QuickPanelController>();

        return services;
    }
}
