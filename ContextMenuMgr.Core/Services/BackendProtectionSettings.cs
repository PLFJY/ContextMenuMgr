using ContextMenuMgr.Contracts;

namespace ContextMenuMgr.Backend.Services;

/// <summary>
/// Represents the backend Protection Settings.
/// </summary>
public sealed class BackendProtectionSettings
{
    /// <summary>
    /// Gets or sets the lock New Context Menu Items.
    /// </summary>
    public bool LockNewContextMenuItems { get; set; }

    public InterceptionSettings Interception { get; set; } = new();
}
