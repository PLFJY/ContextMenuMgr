using ContextMenuMgr.Contracts;

namespace ContextMenuMgr.Frontend.Services;

public sealed class BackendRequestException : InvalidOperationException
{
    public BackendRequestException(
        string message,
        string? errorCode,
        bool? registryProtectionEnabled = null,
        IReadOnlyList<string>? removedItemIds = null,
        RegistryProtectionState? registryProtectionState = null)
        : base(message)
    {
        ErrorCode = errorCode;
        RegistryProtectionEnabled = registryProtectionEnabled;
        RegistryProtectionState = registryProtectionState;
        RemovedItemIds = removedItemIds ?? [];
    }

    public string? ErrorCode { get; }

    public bool? RegistryProtectionEnabled { get; }

    public RegistryProtectionState? RegistryProtectionState { get; }

    public IReadOnlyList<string> RemovedItemIds { get; }
}
