using CommunityToolkit.Mvvm.Input;

namespace FolderPanel.Presentation.ViewModels;

/// <summary>
/// Represents one navigation segment in a panel's folder breadcrumb trail.
/// </summary>
public sealed class BreadcrumbItemViewModel
{
    public Guid? FolderId { get; }
    public string Title { get; }
    public bool IsCurrent { get; }
    public IRelayCommand NavigateCommand { get; }

    public BreadcrumbItemViewModel(Guid? folderId, string title, bool isCurrent, Action<Guid?> navigateAction)
    {
        FolderId = folderId;
        Title = title;
        IsCurrent = isCurrent;
        NavigateCommand = new RelayCommand(() => navigateAction(FolderId));
    }
}
