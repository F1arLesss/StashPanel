using System.Windows;
using FolderPanel.Application;
using FolderPanel.Application.Services;
using FolderPanel.Core.Abstractions;
using FolderPanel.Core.Configuration;
using FolderPanel.Infrastructure;
using FolderPanel.Infrastructure.Logging;
using FolderPanel.Infrastructure.Storage;
using FolderPanel.Presentation.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace FolderPanel.Presentation;

public partial class App : System.Windows.Application
{
    private IHost? _host;
    private IExceptionHandler? _exceptionHandler;
    private QuickPanelController? _quickPanelController;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        try
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                Args = e.Args,
                ContentRootPath = AppContext.BaseDirectory
            });

            builder.Configuration
                .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
                .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true, reloadOnChange: true)
                .AddEnvironmentVariables(prefix: "FOLDERPANEL_");

            var appSettings = builder.Configuration
                .GetSection(AppSettings.SectionName)
                .Get<AppSettings>() ?? new AppSettings();

            var appPaths = new AppPaths(appSettings.Storage);
            Log.Logger = LoggingConfiguration.CreateLogger(builder.Configuration, appPaths);

            builder.Services.AddSerilog(Log.Logger, dispose: true);
            builder.Services
                .AddApplication()
                .AddInfrastructure(builder.Configuration)
                .AddPresentation();

            _host = builder.Build();
            await _host.StartAsync();

            _exceptionHandler = _host.Services.GetRequiredService<IExceptionHandler>();
            GlobalExceptionHandler.Attach(this, _exceptionHandler);

            var startupService = _host.Services.GetRequiredService<IAppStartupService>();
            startupService.Initialize();

            _quickPanelController = _host.Services.GetRequiredService<QuickPanelController>();
            await _quickPanelController.InitializeAsync();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Application failed to start.");
            MessageBox.Show(
                $"Failed to start StashPanel.\n\n{ex.Message}",
                "StashPanel — Startup Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown(1);
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        try
        {
            if (_quickPanelController is not null)
            {
                await _quickPanelController.ShutdownAsync();
                _quickPanelController = null;
            }

            if (_host is not null)
            {
                var startupService = _host.Services.GetService<IAppStartupService>();
                startupService?.Shutdown();

                await _host.StopAsync(TimeSpan.FromSeconds(5));
                _host.Dispose();
                _host = null;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error occurred during application shutdown.");
        }
        finally
        {
            Log.CloseAndFlush();
            base.OnExit(e);
        }
    }
}
