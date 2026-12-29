using FolderPanel.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Core;

namespace FolderPanel.Infrastructure.Logging;

public static class LoggingConfiguration
{
    public static Logger CreateLogger(IConfiguration configuration, AppPaths appPaths)
    {
        appPaths.EnsureDirectoriesExist();

        var logFilePath = Path.Combine(appPaths.LogsDirectory, "folderpanel-.log");

        return new LoggerConfiguration()
            .ReadFrom.Configuration(configuration)
            .Enrich.FromLogContext()
            .WriteTo.Debug(
                outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
            .WriteTo.File(
                path: logFilePath,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
    }
}
