using Goldtech.Desktop.Core.Capabilities;

namespace Goldtech.Desktop.Core.Modules;

/// <summary>Content shown for a module that cannot be used. It carries no data, only the honest reason.</summary>
public sealed record UnavailableModuleViewModel(string Title, string Reason);

/// <summary>
/// One navigation entry. <see cref="Content"/> is the module's root view model when the capability is usable, otherwise an
/// <see cref="UnavailableModuleViewModel"/>. The shell never substitutes demo content for an unavailable module.
/// </summary>
public sealed class WorkbenchModule
{
    public WorkbenchModule(ModuleKind kind, string title, ModuleCapability capability, object? content)
    {
        if (capability.IsUsable && content is null)
        {
            throw new ArgumentException("A usable module needs content.", nameof(content));
        }

        Kind = kind;
        Title = title;
        Capability = capability;
        Content = capability.IsUsable ? content! : new UnavailableModuleViewModel(title, capability.Reason);
    }

    public ModuleKind Kind { get; }

    public string Title { get; }

    public ModuleCapability Capability { get; }

    public object Content { get; }

    public static WorkbenchModule Unavailable(ModuleKind kind, string title, string reason) =>
        new(kind, title, ModuleCapability.Unavailable(reason), null);
}
