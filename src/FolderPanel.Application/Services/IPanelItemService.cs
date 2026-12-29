using FolderPanel.Core.Models;

namespace FolderPanel.Application.Services;

/// <summary>
/// Manages items and virtual folders inside the single universal quick-access panel.
/// Removing, moving, or renaming an item never modifies the original file on disk.
/// </summary>
public interface IPanelItemService
{
    Task LoadAsync(CancellationToken cancellationToken = default);
    IReadOnlyList<PanelItemModel> GetItems(Guid? parentFolderId = null);
    IReadOnlyList<PanelItemModel> GetFolderPath(Guid? folderId);
    int GetChildCount(Guid folderId);

    Task<IReadOnlyList<PanelItemModel>> AddItemsAsync(
        IEnumerable<string> sourcePaths,
        Guid? parentFolderId = null,
        PanelItemType? typeOverride = null,
        CancellationToken cancellationToken = default);

    Task<PanelItemModel> CreateFolderAsync(
        Guid? parentFolderId,
        string title,
        CancellationToken cancellationToken = default);

    Task<PanelItemModel?> CreateFolderFromTwoItemsAsync(
        Guid draggedItemId,
        Guid targetItemId,
        string? title = null,
        CancellationToken cancellationToken = default);

    Task<PanelItemModel?> CreateFolderFromItemsAsync(
        IReadOnlyCollection<Guid> itemIds,
        string? title = null,
        CancellationToken cancellationToken = default);

    Task<int> MoveItemsToFolderAsync(
        IReadOnlyCollection<Guid> itemIds,
        Guid? targetFolderId,
        CancellationToken cancellationToken = default);

    Task<int> RemoveItemsAsync(
        IReadOnlyCollection<Guid> itemIds,
        CancellationToken cancellationToken = default);

    Task<bool> RenameItemAsync(Guid itemId, string newTitle, CancellationToken cancellationToken = default);
    Task<bool> SetCustomIconAsync(Guid itemId, string? customIconPath, CancellationToken cancellationToken = default);
    Task<bool> MoveItemToFolderAsync(Guid itemId, Guid? targetFolderId, CancellationToken cancellationToken = default);
    bool CanMoveToFolder(Guid itemId, Guid? targetFolderId);
    Task<bool> ReorderItemAsync(Guid draggedItemId, Guid targetItemId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PanelItemModel>> SortItemsAsync(
        Guid? parentFolderId,
        PanelItemSortMode sortMode,
        CancellationToken cancellationToken = default);

    Task<bool> RemoveItemAsync(Guid itemId, CancellationToken cancellationToken = default);
    Task<bool> RemoveFolderAsync(Guid folderId, bool moveContentsToParent, CancellationToken cancellationToken = default);

    bool LaunchItem(Guid itemId, out string? errorMessage);
    bool OpenItemLocation(Guid itemId, out string? errorMessage);
    bool CheckExists(string sourcePath);
}
