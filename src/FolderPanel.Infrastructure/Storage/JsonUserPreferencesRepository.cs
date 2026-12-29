using System.Text.Json;
using FolderPanel.Core.Abstractions;
using FolderPanel.Core.Models;
using Microsoft.Extensions.Logging;

namespace FolderPanel.Infrastructure.Storage;

public sealed class JsonUserPreferencesRepository : IUserPreferencesRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly AppPaths _appPaths;
    private readonly ILogger<JsonUserPreferencesRepository> _logger;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    public JsonUserPreferencesRepository(AppPaths appPaths, ILogger<JsonUserPreferencesRepository> logger)
    {
        _appPaths = appPaths;
        _logger = logger;
    }

    public async Task<UserPreferencesModel> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var filePath = _appPaths.UserPreferencesFilePath;
            if (!File.Exists(filePath))
            {
                return new UserPreferencesModel();
            }

            await using var stream = File.OpenRead(filePath);
            var prefs = await JsonSerializer.DeserializeAsync<UserPreferencesModel>(
                stream,
                SerializerOptions,
                cancellationToken).ConfigureAwait(false) ?? new UserPreferencesModel();

            prefs.Normalize();
            return prefs;
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to deserialize user preferences. Using defaults.");
            return new UserPreferencesModel();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveAsync(UserPreferencesModel preferences, CancellationToken cancellationToken = default)
    {
        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _appPaths.EnsureDirectoriesExist();

            var targetPath = _appPaths.UserPreferencesFilePath;
            var tempPath = targetPath + ".tmp";

            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(
                    stream,
                    preferences,
                    SerializerOptions,
                    cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            _ioLock.Release();
        }
    }
}
