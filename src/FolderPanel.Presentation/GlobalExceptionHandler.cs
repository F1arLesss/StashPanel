using System.Windows;
using System.Windows.Threading;
using FolderPanel.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace FolderPanel.Presentation;

/// <summary>
/// Centralizes unhandled exceptions from the WPF dispatcher, AppDomain, and TaskScheduler.
/// </summary>
public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }

    public static void Attach(System.Windows.Application application, IExceptionHandler handler)
    {
        application.DispatcherUnhandledException += (_, args) =>
        {
            handler.HandleException(args.Exception, nameof(System.Windows.Application.DispatcherUnhandledException), isTerminating: false);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            var exception = args.ExceptionObject as Exception
                ?? new InvalidOperationException($"Non-CLS unhandled exception: {args.ExceptionObject}");

            handler.HandleException(exception, nameof(AppDomain.UnhandledException), args.IsTerminating);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            handler.HandleException(args.Exception, nameof(TaskScheduler.UnobservedTaskException), isTerminating: false);
            args.SetObserved();
        };
    }

    public void HandleException(Exception exception, string source, bool isTerminating = false)
    {
        if (isTerminating)
        {
            _logger.LogCritical(exception, "Unhandled terminating exception from {Source}.", source);
        }
        else
        {
            _logger.LogError(exception, "Unhandled exception from {Source}.", source);
        }

        if (source == nameof(TaskScheduler.UnobservedTaskException))
        {
            return;
        }

        var message = isTerminating
            ? $"A fatal error occurred and the application must close.\n\n{exception.Message}"
            : $"An unexpected error occurred.\n\n{exception.Message}";

        ShowErrorDialog(message);
    }

    private static void ShowErrorDialog(string message)
    {
        var app = System.Windows.Application.Current;
        if (app?.Dispatcher is Dispatcher dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(() =>
                MessageBox.Show(message, "StashPanel — Error", MessageBoxButton.OK, MessageBoxImage.Error));
            return;
        }

        MessageBox.Show(message, "StashPanel — Error", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
