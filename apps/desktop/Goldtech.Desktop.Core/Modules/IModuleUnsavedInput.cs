namespace Goldtech.Desktop.Core.Modules;

/// <summary>
/// Implemented by a module root view model that holds typed input. The shell asks it, through
/// <c>ShellViewModel.HasUnsavedInput</c>, before the window closes or the user signs out.
/// </summary>
public interface IModuleUnsavedInput
{
    bool HasUnsavedInput { get; }
}
