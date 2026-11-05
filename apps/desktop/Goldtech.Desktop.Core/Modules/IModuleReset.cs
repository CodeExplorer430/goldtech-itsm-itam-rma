namespace Goldtech.Desktop.Core.Modules;

/// <summary>
/// Implemented by a module root view model that holds user data. The shell calls <see cref="Reset"/> on sign-out and when a
/// different person signs in, so one user's records and unsaved input never reach the next user.
/// </summary>
public interface IModuleReset
{
    void Reset();
}
