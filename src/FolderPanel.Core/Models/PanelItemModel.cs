namespace FolderPanel.Core.Models;

/// <summary>
/// Metadata describing a shortcut, file, folder, or virtual group inside the quick-access panel.
/// Original file contents are never stored here — only paths and display metadata.
/// </summary>
public sealed class PanelItemModel
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid? ParentFolderId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string SourcePath { get; set; } = string.Empty;
    public PanelItemType Type { get; set; } = PanelItemType.File;
    public string? CustomIconPath { get; set; }
    public int Order { get; set; }

    public PanelItemModel Clone() => new()
    {
        Id = Id,
        ParentFolderId = ParentFolderId,
        Title = Title,
        SourcePath = SourcePath,
        Type = Type,
        CustomIconPath = CustomIconPath,
        Order = Order
    };
}
