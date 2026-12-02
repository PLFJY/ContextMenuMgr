namespace ContextMenuMgr.Contracts;

/// <summary>Service monitoring preferences, independent of physical registry ACL protection.</summary>
public sealed record InterceptionSettings
{
    public bool NewMenuItems { get; init; } = true;
    public bool OpenWith { get; init; } = true;
    public bool WpsOpenWith { get; init; } = true;
}
