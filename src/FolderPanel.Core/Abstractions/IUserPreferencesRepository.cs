using FolderPanel.Core.Models;

namespace FolderPanel.Core.Abstractions;

public interface IUserPreferencesRepository
{
    Task<UserPreferencesModel> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(UserPreferencesModel preferences, CancellationToken cancellationToken = default);
}
