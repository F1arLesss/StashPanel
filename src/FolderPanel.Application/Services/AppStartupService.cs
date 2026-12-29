using FolderPanel.Core.Abstractions;
using FolderPanel.Core.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FolderPanel.Application.Services;

public sealed class AppStartupService : IAppStartupService
{
    private readonly ILogger<AppStartupService> _logger;
    private readonly IApplicationInfo _applicationInfo;
    private readonly IPlatformService _platformService;
    private readonly AppSettings _settings;

    public AppStartupService(
        ILogger<AppStartupService> logger,
        IApplicationInfo applicationInfo,
        IPlatformService platformService,
        IOptions<AppSettings> settings)
    {
        _logger = logger;
        _applicationInfo = applicationInfo;
        _platformService = platformService;
        _settings = settings.Value;
    }

    public void Initialize()
    {
        _logger.LogInformation(
            "Starting {AppName} v{Version} ({Environment}) on {Platform} {OsVersion} ({Architecture}). Data directory name: {DataDirectoryName}",
            _settings.ApplicationName,
            _applicationInfo.Version,
            _applicationInfo.EnvironmentName,
            _platformService.PlatformName,
            _platformService.OsVersion,
            _platformService.Architecture,
            _settings.Storage.DataDirectoryName);
    }

    public void Shutdown()
    {
        _logger.LogInformation("Shutting down {AppName} v{Version}.", _settings.ApplicationName, _applicationInfo.Version);
    }
}
