using Fusion;

/// <summary>
/// 선택된 아이템의 기본 동작을 실행할 때 필요한 플레이어 컨텍스트입니다.
/// </summary>
public readonly struct ItemActionContext
{
    public NetworkObject UserObject { get; }
    public IPlayerInventoryActions Inventory { get; }
    public IPlayerCombatActions Combat { get; }
    public NetworkObject ActiveItemObject { get; }

    public ItemActionContext(
        NetworkObject userObject,
        IPlayerInventoryActions inventory,
        IPlayerCombatActions combat,
        NetworkObject activeItemObject)
    {
        UserObject = userObject;
        Inventory = inventory;
        Combat = combat;
        ActiveItemObject = activeItemObject;
    }
}

/// <summary>
/// 좌클릭으로 실행하는 선택 아이템의 기본 동작 계약입니다.
/// </summary>
public interface IPrimaryItemAction
{
    bool CanExecute(ItemActionContext context);
    void Execute(ItemActionContext context);
}
