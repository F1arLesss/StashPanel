namespace FolderPanel.Core.Abstractions;

/// <summary>
/// Contract for centralized exception handling across application boundaries.
/// </summary>
public interface IExceptionHandler
{
    void HandleException(Exception exception, string source, bool isTerminating = false);
}
