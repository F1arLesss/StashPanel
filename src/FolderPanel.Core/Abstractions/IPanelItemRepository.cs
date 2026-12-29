using FolderPanel.Core.Models;

namespace FolderPanel.Core.Abstractions;

/// <summary>
/// Persistence abstraction for storing and restoring panel item metadata.
/// </summary>
public interface IPanelItemRepository
{
    Task<IReadOnlyList<PanelItemModel>> LoadAllAsync(CancellationToken cancellationToken = default);
    Task SaveAllAsync(IReadOnlyCollection<PanelItemModel> items, CancellationToken cancellationToken = default);
}
