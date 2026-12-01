namespace ContextMenuMgr.Contracts;

/// <summary>Physical protection state observed from the applicable registry ACLs.</summary>
public enum RegistryProtectionState
{
    Unknown,
    Disabled,
    Partial,
    Enabled
}
