using FolderPanel.Core.Abstractions;
using FolderPanel.Core.Models;
using Microsoft.Extensions.Logging;

namespace FolderPanel.Application.Services;

public sealed class PanelItemService : IPanelItemService
{
    private readonly IPanelItemRepository _repository;
    private readonly IPathInfoService _pathInfoService;
    private readonly IItemLauncher _itemLauncher;
    private readonly ILogger<PanelItemService> _logger;
    private readonly List<PanelItemModel> _items = [];
    private readonly object _syncRoot = new();

    public PanelItemService(
        IPanelItemRepository repository,
        IPathInfoService pathInfoService,
        IItemLauncher itemLauncher,
        ILogger<PanelItemService> logger)
    {
        _repository = repository;
        _pathInfoService = pathInfoService;
        _itemLauncher = itemLauncher;
        _logger = logger;
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        var loaded = await _repository.LoadAllAsync(cancellationToken).ConfigureAwait(false);

        lock (_syncRoot)
        {
            _items.Clear();
            foreach (var item in loaded)
            {
                _items.Add(item.Clone());
            }
        }

        _logger.LogInformation("Loaded {Count} item(s) from storage.", loaded.Count);
    }

    public IReadOnlyList<PanelItemModel> GetItems(Guid? parentFolderId = null)
    {
        lock (_syncRoot)
        {
            return _items
                .Where(i => i.ParentFolderId == parentFolderId)
                .OrderBy(i => i.Order)
                .ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
                .Select(i => i.Clone())
                .ToList();
        }
    }

    public IReadOnlyList<PanelItemModel> GetFolderPath(Guid? folderId)
    {
        lock (_syncRoot)
        {
            var chain = new List<PanelItemModel>();
            var visited = new HashSet<Guid>();
            var currentId = folderId;

            while (currentId.HasValue && visited.Add(currentId.Value))
            {
                var folder = _items.FirstOrDefault(i =>
                    i.Id == currentId.Value &&
                    i.Type == PanelItemType.Group);

                if (folder is null)
                {
                    break;
                }

                chain.Add(folder.Clone());
                currentId = folder.ParentFolderId;
            }

            chain.Reverse();
            return chain;
        }
    }

    public int GetChildCount(Guid folderId)
    {
        lock (_syncRoot)
        {
            return _items.Count(i => i.ParentFolderId == folderId);
        }
    }

    public async Task<IReadOnlyList<PanelItemModel>> AddItemsAsync(
        IEnumerable<string> sourcePaths,
        Guid? parentFolderId = null,
        PanelItemType? typeOverride = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);

        var added = new List<PanelItemModel>();
        List<PanelItemModel> snapshot;

        lock (_syncRoot)
        {
            var nextOrder = GetNextOrderUnsafe(parentFolderId);

            foreach (var rawPath in sourcePaths)
            {
                if (string.IsNullOrWhiteSpace(rawPath))
                {
                    continue;
                }

                var normalizedPath = rawPath.Trim();
                if (!_pathInfoService.Exists(normalizedPath))
                {
                    _logger.LogWarning("Skipped adding non-existent path '{Path}'.", normalizedPath);
                    continue;
                }

                var type = typeOverride ?? _pathInfoService.DetectItemType(normalizedPath);
                var item = new PanelItemModel
                {
                    Id = Guid.NewGuid(),
                    ParentFolderId = parentFolderId,
                    Title = _pathInfoService.GetDefaultDisplayName(normalizedPath, type),
                    SourcePath = normalizedPath,
                    Type = type,
                    CustomIconPath = null,
                    Order = nextOrder++
                };

                _items.Add(item);
                added.Add(item.Clone());
            }

            if (added.Count == 0)
            {
                return [];
            }

            snapshot = SnapshotUnsafe();
        }

        await _repository.SaveAllAsync(snapshot, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Added {Count} item(s) to folder {FolderId}.", added.Count, parentFolderId);

        return added;
    }

    public async Task<PanelItemModel> CreateFolderAsync(
        Guid? parentFolderId,
        string title,
        CancellationToken cancellationToken = default)
    {
        var normalizedTitle = string.IsNullOrWhiteSpace(title) ? "Новая папка" : title.Trim();
        PanelItemModel folder;
        List<PanelItemModel> snapshot;

        lock (_syncRoot)
        {
            folder = new PanelItemModel
            {
                Id = Guid.NewGuid(),
                ParentFolderId = parentFolderId,
                Title = normalizedTitle,
                SourcePath = string.Empty,
                Type = PanelItemType.Group,
                CustomIconPath = null,
                Order = GetNextOrderUnsafe(parentFolderId)
            };

            _items.Add(folder);
            snapshot = SnapshotUnsafe();
        }

        await _repository.SaveAllAsync(snapshot, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Created folder {FolderId} ('{Title}').", folder.Id, folder.Title);

        return folder.Clone();
    }

    public async Task<PanelItemModel?> CreateFolderFromTwoItemsAsync(
        Guid draggedItemId,
        Guid targetItemId,
        string? title = null,
        CancellationToken cancellationToken = default)
    {
        if (draggedItemId == targetItemId)
        {
            return null;
        }

        PanelItemModel folder;
        List<PanelItemModel> snapshot;

        lock (_syncRoot)
        {
            var dragged = _items.FirstOrDefault(i => i.Id == draggedItemId);
            var target = _items.FirstOrDefault(i => i.Id == targetItemId);

            if (dragged is null || target is null || target.Type == PanelItemType.Group)
            {
                return null;
            }

            if (dragged.Type == PanelItemType.Group)
            {
                return null;
            }

            var parentId = target.ParentFolderId;
            var oldDraggedParentId = dragged.ParentFolderId;

            folder = new PanelItemModel
            {
                Id = Guid.NewGuid(),
                ParentFolderId = parentId,
                Title = string.IsNullOrWhiteSpace(title) ? "Новая папка" : title.Trim(),
                SourcePath = string.Empty,
                Type = PanelItemType.Group,
                CustomIconPath = null,
                Order = target.Order
            };

            _items.Add(folder);

            // Place target first, dragged second inside the new folder (preserving all metadata & IDs).
            target.ParentFolderId = folder.Id;
            target.Order = 0;

            dragged.ParentFolderId = folder.Id;
            dragged.Order = 1;

            NormalizeOrderUnsafe(parentId);
            if (oldDraggedParentId != parentId)
            {
                NormalizeOrderUnsafe(oldDraggedParentId);
            }

            snapshot = SnapshotUnsafe();
        }

        await _repository.SaveAllAsync(snapshot, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation(
            "Created folder {FolderId} ('{Title}') from items {DraggedId} and {TargetId}.",
            folder.Id, folder.Title, draggedItemId, targetItemId);

        return folder.Clone();
    }

    public async Task<PanelItemModel?> CreateFolderFromItemsAsync(
        IReadOnlyCollection<Guid> itemIds,
        string? title = null,
        CancellationToken cancellationToken = default)
    {
        if (itemIds is null || itemIds.Count < 2)
        {
            return null;
        }

        PanelItemModel folder;
        List<PanelItemModel> snapshot;

        lock (_syncRoot)
        {
            var idSet = itemIds.ToHashSet();
            var selected = _items
                .Where(i => idSet.Contains(i.Id) && i.Type != PanelItemType.Group)
                .OrderBy(i => i.Order)
                .ToList();

            if (selected.Count < 2)
            {
                return null;
            }

            var parentId = selected[0].ParentFolderId;
            var insertOrder = selected[0].Order;
            var touchedParents = selected.Select(i => i.ParentFolderId).Distinct().ToList();

            folder = new PanelItemModel
            {
                Id = Guid.NewGuid(),
                ParentFolderId = parentId,
                Title = string.IsNullOrWhiteSpace(title) ? "Новая папка" : title.Trim(),
                SourcePath = string.Empty,
                Type = PanelItemType.Group,
                CustomIconPath = null,
                Order = insertOrder
            };

            _items.Add(folder);

            for (var i = 0; i < selected.Count; i++)
            {
                selected[i].ParentFolderId = folder.Id;
                selected[i].Order = i;
            }

            foreach (var p in touchedParents)
            {
                NormalizeOrderUnsafe(p);
            }

            snapshot = SnapshotUnsafe();
        }

        await _repository.SaveAllAsync(snapshot, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Created folder {FolderId} ('{Title}') from {Count} selected items.", folder.Id, folder.Title, itemIds.Count);
        return folder.Clone();
    }

    public async Task<int> MoveItemsToFolderAsync(
        IReadOnlyCollection<Guid> itemIds,
        Guid? targetFolderId,
        CancellationToken cancellationToken = default)
    {
        if (itemIds is null || itemIds.Count == 0)
        {
            return 0;
        }

        var movedCount = 0;
        List<PanelItemModel> snapshot;

        lock (_syncRoot)
        {
            var touchedParents = new HashSet<Guid?>();
            var nextOrder = GetNextOrderUnsafe(targetFolderId);

            foreach (var id in itemIds)
            {
                if (!CanMoveToFolderUnsafe(id, targetFolderId))
                {
                    continue;
                }

                var item = _items.First(i => i.Id == id);
                if (item.ParentFolderId == targetFolderId)
                {
                    continue;
                }

                touchedParents.Add(item.ParentFolderId);
                item.ParentFolderId = targetFolderId;
                item.Order = nextOrder++;
                movedCount++;
            }

            if (movedCount == 0)
            {
                return 0;
            }

            foreach (var parentId in touchedParents)
            {
                NormalizeOrderUnsafe(parentId);
            }

            snapshot = SnapshotUnsafe();
        }

        await _repository.SaveAllAsync(snapshot, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Moved {Count} selected item(s) to folder {TargetFolderId}.", movedCount, targetFolderId);
        return movedCount;
    }

    public async Task<int> RemoveItemsAsync(
        IReadOnlyCollection<Guid> itemIds,
        CancellationToken cancellationToken = default)
    {
        if (itemIds is null || itemIds.Count == 0)
        {
            return 0;
        }

        var removedCount = 0;
        List<PanelItemModel> snapshot;

        lock (_syncRoot)
        {
            var idSet = itemIds.ToHashSet();
            var toRemove = _items
                .Where(i => idSet.Contains(i.Id) && i.Type != PanelItemType.Group)
                .ToList();

            if (toRemove.Count == 0)
            {
                return 0;
            }

            var touchedParents = toRemove.Select(i => i.ParentFolderId).Distinct().ToList();
            foreach (var item in toRemove)
            {
                _items.Remove(item);
                removedCount++;
            }

            foreach (var parentId in touchedParents)
            {
                NormalizeOrderUnsafe(parentId);
            }

            snapshot = SnapshotUnsafe();
        }

        await _repository.SaveAllAsync(snapshot, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Removed {Count} selected item(s) from panel.", removedCount);
        return removedCount;
    }

    public async Task<bool> RenameItemAsync(Guid itemId, string newTitle, CancellationToken cancellationToken = default)
    {
        var trimmed = newTitle?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return false;
        }

        List<PanelItemModel> snapshot;

        lock (_syncRoot)
        {
            var item = _items.FirstOrDefault(i => i.Id == itemId);
            if (item is null)
            {
                return false;
            }

            item.Title = trimmed;
            snapshot = SnapshotUnsafe();
        }

        await _repository.SaveAllAsync(snapshot, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Renamed item {ItemId} display title to '{Title}'.", itemId, trimmed);
        return true;
    }

    public async Task<bool> SetCustomIconAsync(
        Guid itemId,
        string? customIconPath,
        CancellationToken cancellationToken = default)
    {
        List<PanelItemModel> snapshot;

        lock (_syncRoot)
        {
            var item = _items.FirstOrDefault(i => i.Id == itemId);
            if (item is null)
            {
                return false;
            }

            item.CustomIconPath = string.IsNullOrWhiteSpace(customIconPath) ? null : customIconPath.Trim();
            snapshot = SnapshotUnsafe();
        }

        await _repository.SaveAllAsync(snapshot, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Updated custom icon for item {ItemId}.", itemId);
        return true;
    }

    public bool CanMoveToFolder(Guid itemId, Guid? targetFolderId)
    {
        lock (_syncRoot)
        {
            return CanMoveToFolderUnsafe(itemId, targetFolderId);
        }
    }

    public async Task<bool> MoveItemToFolderAsync(
        Guid itemId,
        Guid? targetFolderId,
        CancellationToken cancellationToken = default)
    {
        List<PanelItemModel> snapshot;

        lock (_syncRoot)
        {
            if (!CanMoveToFolderUnsafe(itemId, targetFolderId))
            {
                return false;
            }

            var item = _items.First(i => i.Id == itemId);
            var oldParentId = item.ParentFolderId;

            if (oldParentId == targetFolderId)
            {
                return false;
            }

            item.ParentFolderId = targetFolderId;
            item.Order = GetNextOrderUnsafe(targetFolderId);

            NormalizeOrderUnsafe(oldParentId);
            snapshot = SnapshotUnsafe();
        }

        await _repository.SaveAllAsync(snapshot, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Moved item {ItemId} into folder {TargetFolderId}.", itemId, targetFolderId);
        return true;
    }

    public async Task<bool> ReorderItemAsync(
        Guid draggedItemId,
        Guid targetItemId,
        CancellationToken cancellationToken = default)
    {
        if (draggedItemId == targetItemId)
        {
            return false;
        }

        List<PanelItemModel> snapshot;

        lock (_syncRoot)
        {
            var dragged = _items.FirstOrDefault(i => i.Id == draggedItemId);
            var target = _items.FirstOrDefault(i => i.Id == targetItemId);

            if (dragged is null || target is null || dragged.ParentFolderId != target.ParentFolderId)
            {
                return false;
            }

            var siblings = _items
                .Where(i => i.ParentFolderId == dragged.ParentFolderId)
                .OrderBy(i => i.Order)
                .ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            var oldIndex = siblings.IndexOf(dragged);
            var newIndex = siblings.IndexOf(target);
            if (oldIndex < 0 || newIndex < 0 || oldIndex == newIndex)
            {
                return false;
            }

            siblings.RemoveAt(oldIndex);
            siblings.Insert(newIndex, dragged);

            for (var i = 0; i < siblings.Count; i++)
            {
                siblings[i].Order = i;
            }

            snapshot = SnapshotUnsafe();
        }

        await _repository.SaveAllAsync(snapshot, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<IReadOnlyList<PanelItemModel>> SortItemsAsync(
        Guid? parentFolderId,
        PanelItemSortMode sortMode,
        CancellationToken cancellationToken = default)
    {
        List<PanelItemModel> sortedResult;
        List<PanelItemModel> snapshot;

        lock (_syncRoot)
        {
            var siblings = _items.Where(i => i.ParentFolderId == parentFolderId);

            var ordered = sortMode switch
            {
                PanelItemSortMode.NameDescending => siblings
                    .OrderByDescending(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
                    .ToList(),
                PanelItemSortMode.FoldersFirst => siblings
                    .OrderByDescending(i => i.Type == PanelItemType.Group)
                    .ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
                    .ToList(),
                PanelItemSortMode.Type => siblings
                    .OrderBy(i => i.Type)
                    .ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
                    .ToList(),
                _ => siblings
                    .OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
                    .ToList()
            };

            for (var i = 0; i < ordered.Count; i++)
            {
                ordered[i].Order = i;
            }

            sortedResult = ordered.Select(i => i.Clone()).ToList();
            snapshot = SnapshotUnsafe();
        }

        await _repository.SaveAllAsync(snapshot, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Sorted items in folder {FolderId} by {SortMode}.", parentFolderId, sortMode);

        return sortedResult;
    }

    public async Task<bool> RemoveItemAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        List<PanelItemModel> snapshot;

        lock (_syncRoot)
        {
            var item = _items.FirstOrDefault(i => i.Id == itemId);
            if (item is null || item.Type == PanelItemType.Group)
            {
                return false;
            }

            _items.Remove(item);
            NormalizeOrderUnsafe(item.ParentFolderId);
            snapshot = SnapshotUnsafe();
        }

        await _repository.SaveAllAsync(snapshot, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Removed item {ItemId} from panel.", itemId);
        return true;
    }

    public async Task<bool> RemoveFolderAsync(
        Guid folderId,
        bool moveContentsToParent,
        CancellationToken cancellationToken = default)
    {
        List<PanelItemModel> snapshot;

        lock (_syncRoot)
        {
            var folder = _items.FirstOrDefault(i => i.Id == folderId && i.Type == PanelItemType.Group);
            if (folder is null)
            {
                return false;
            }

            if (moveContentsToParent)
            {
                var nextOrder = GetNextOrderUnsafe(folder.ParentFolderId);
                foreach (var child in _items.Where(i => i.ParentFolderId == folderId).OrderBy(i => i.Order).ToList())
                {
                    child.ParentFolderId = folder.ParentFolderId;
                    child.Order = nextOrder++;
                }

                _items.Remove(folder);
            }
            else
            {
                var toDelete = new HashSet<Guid> { folderId };
                var queue = new Queue<Guid>();
                queue.Enqueue(folderId);

                while (queue.Count > 0)
                {
                    var current = queue.Dequeue();
                    foreach (var child in _items.Where(i => i.ParentFolderId == current))
                    {
                        if (toDelete.Add(child.Id) && child.Type == PanelItemType.Group)
                        {
                            queue.Enqueue(child.Id);
                        }
                    }
                }

                _items.RemoveAll(i => toDelete.Contains(i.Id));
            }

            NormalizeOrderUnsafe(folder.ParentFolderId);
            snapshot = SnapshotUnsafe();
        }

        await _repository.SaveAllAsync(snapshot, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Removed folder {FolderId} (moveContentsToParent: {MoveContents}).", folderId, moveContentsToParent);
        return true;
    }

    public bool LaunchItem(Guid itemId, out string? errorMessage)
    {
        PanelItemModel? item;
        lock (_syncRoot)
        {
            item = _items.FirstOrDefault(i => i.Id == itemId)?.Clone();
        }

        if (item is null)
        {
            errorMessage = "Элемент не найден.";
            return false;
        }

        if (item.Type == PanelItemType.Group)
        {
            errorMessage = null;
            return true;
        }

        if (!_pathInfoService.Exists(item.SourcePath))
        {
            errorMessage = $"Исходный путь не найден:\n{item.SourcePath}";
            _logger.LogWarning("Cannot launch item {ItemId}: path '{Path}' does not exist.", item.Id, item.SourcePath);
            return false;
        }

        try
        {
            _itemLauncher.Launch(item.SourcePath, item.Type);
            _logger.LogInformation("Launched item {ItemId} ('{Path}').", item.Id, item.SourcePath);
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to launch item {ItemId} ('{Path}').", item.Id, item.SourcePath);
            errorMessage = $"Не удалось запустить элемент:\n{ex.Message}";
            return false;
        }
    }

    public bool OpenItemLocation(Guid itemId, out string? errorMessage)
    {
        PanelItemModel? item;
        lock (_syncRoot)
        {
            item = _items.FirstOrDefault(i => i.Id == itemId)?.Clone();
        }

        if (item is null || item.Type == PanelItemType.Group)
        {
            errorMessage = "Расположение недоступно для данного элемента.";
            return false;
        }

        if (!_pathInfoService.Exists(item.SourcePath))
        {
            errorMessage = $"Исходный путь не найден:\n{item.SourcePath}";
            return false;
        }

        try
        {
            _itemLauncher.OpenContainingFolder(item.SourcePath);
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open location for item {ItemId} ('{Path}').", item.Id, item.SourcePath);
            errorMessage = $"Не удалось открыть расположение:\n{ex.Message}";
            return false;
        }
    }

    public bool CheckExists(string sourcePath) => _pathInfoService.Exists(sourcePath);

    private bool CanMoveToFolderUnsafe(Guid itemId, Guid? targetFolderId)
    {
        var item = _items.FirstOrDefault(i => i.Id == itemId);
        if (item is null)
        {
            return false;
        }

        if (!targetFolderId.HasValue)
        {
            return true;
        }

        if (targetFolderId.Value == itemId)
        {
            return false;
        }

        var targetFolder = _items.FirstOrDefault(i =>
            i.Id == targetFolderId.Value &&
            i.Type == PanelItemType.Group);

        if (targetFolder is null)
        {
            return false;
        }

        if (item.Type != PanelItemType.Group)
        {
            return true;
        }

        var visited = new HashSet<Guid>();
        var currentId = targetFolder.ParentFolderId;

        while (currentId.HasValue && visited.Add(currentId.Value))
        {
            if (currentId.Value == itemId)
            {
                return false;
            }

            var ancestor = _items.FirstOrDefault(i => i.Id == currentId.Value && i.Type == PanelItemType.Group);
            currentId = ancestor?.ParentFolderId;
        }

        return true;
    }

    private int GetNextOrderUnsafe(Guid? parentFolderId)
        => _items
            .Where(i => i.ParentFolderId == parentFolderId)
            .Select(i => i.Order)
            .DefaultIfEmpty(-1)
            .Max() + 1;

    private void NormalizeOrderUnsafe(Guid? parentFolderId)
    {
        var siblings = _items
            .Where(i => i.ParentFolderId == parentFolderId)
            .OrderBy(i => i.Order)
            .ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        for (var i = 0; i < siblings.Count; i++)
        {
            siblings[i].Order = i;
        }
    }

    private List<PanelItemModel> SnapshotUnsafe() => _items.Select(i => i.Clone()).ToList();
}
