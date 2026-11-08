namespace Goldtech.Desktop.Core.Capabilities;

/// <summary>Workbench areas whose backend API may not exist yet.</summary>
public enum ModuleKind
{
    Assets,
    Rma,
    AiDraft,
}

public enum CapabilityState
{
    /// <summary>The backend has not published the API. Nothing is shown, nothing is simulated.</summary>
    Unavailable,

    /// <summary>Synthetic in-memory data selected with the explicit <c>--demo</c> flag. Never a fallback.</summary>
    Demo,

    /// <summary>A published, verified backend endpoint is wired through a real adapter.</summary>
    Available,
}

/// <summary>What the client can honestly offer for one module, and why.</summary>
public sealed record ModuleCapability(CapabilityState State, string Reason)
{
    public bool IsUsable => State != CapabilityState.Unavailable;

    public static ModuleCapability Unavailable(string reason) => new(CapabilityState.Unavailable, reason);

    public static ModuleCapability Demo(string reason) => new(CapabilityState.Demo, reason);

    public static ModuleCapability Available() => new(CapabilityState.Available, string.Empty);
}

/// <summary>Read-only lookup used by the shell and by contextual features such as the AI editor entry point.</summary>
public sealed class CapabilityCatalog
{
    private readonly Dictionary<ModuleKind, ModuleCapability> _items = [];

    public CapabilityCatalog Set(ModuleKind kind, ModuleCapability capability)
    {
        _items[kind] = capability;
        return this;
    }

    /// <summary>An unregistered module is unavailable by default, never usable by accident.</summary>
    public ModuleCapability Get(ModuleKind kind) =>
        _items.TryGetValue(kind, out var capability) ? capability : ModuleCapability.Unavailable("This module is not registered in this build.");
}
