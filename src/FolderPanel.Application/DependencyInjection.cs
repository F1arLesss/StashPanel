using FolderPanel.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FolderPanel.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton<IAppStartupService, AppStartupService>();
        services.AddSingleton<IPanelItemService, PanelItemService>();
        return services;
    }
}
