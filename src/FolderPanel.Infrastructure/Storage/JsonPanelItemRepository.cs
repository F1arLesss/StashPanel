using System.Text.Json;
using System.Text.Json.Serialization;
using FolderPanel.Core.Abstractions;
using FolderPanel.Core.Models;
using Microsoft.Extensions.Logging;

namespace FolderPanel.Infrastructure.Storage;

/// <summary>
/// Persists panel item metadata as JSON in the per-user application data directory.
/// </summary>
public sealed class JsonPanelItemRepository : IPanelItemRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly AppPaths _appPaths;
    private readonly ILogger<JsonPanelItemRepository> _logger;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    public JsonPanelItemRepository(AppPaths appPaths, ILogger<JsonPanelItemRepository> logger)
    {
        _appPaths = appPaths;
        _logger = logger;
    }

    public async Task<IReadOnlyList<PanelItemModel>> LoadAllAsync(CancellationToken cancellationToken = default)
    {
        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var filePath = _appPaths.PanelItemsFilePath;
            if (!File.Exists(filePath))
            {
                return [];
            }

            await using var stream = File.OpenRead(filePath);
            var items = await JsonSerializer.DeserializeAsync<List<PanelItemModel>>(
                stream,
                SerializerOptions,
                cancellationToken).ConfigureAwait(false);

            return items ?? [];
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to deserialize panel items file. Returning empty list.");
            return [];
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveAllAsync(IReadOnlyCollection<PanelItemModel> items, CancellationToken cancellationToken = default)
    {
        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _appPaths.EnsureDirectoriesExist();

            var targetPath = _appPaths.PanelItemsFilePath;
            var tempPath = targetPath + ".tmp";

            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(
                    stream,
                    items,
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
