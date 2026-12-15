using System;
using Fusion;
using UnityEngine;

/// <summary>
/// 아이템을 드는 손 자세입니다. 한 손 자세(Default, Weapon, Palm)의 값은 Animator oneHandPose 파라미터 값과 같습니다.
/// </summary>
public enum ItemCarryPose
{
    // 주먹으로 쥡니다(손전등 쥐기).
    Default,
    // 배트처럼 쥡니다.
    Weapon,
    // 손바닥을 위로 펴서 올려 듭니다.
    Palm,
    TwoHanded
}

public interface IInventoryItemState
{
    NetworkObject ItemObject { get; }
    ItemLocation Location { get; }
    NetworkObject ContainerObject { get; }
}

public interface IValuableItem : IInventoryItemState
{
}

public interface IPlayerInventoryView
{
    NetworkObject OwnerObject { get; }
    bool HasInputAuthority { get; }
    bool IsItemPresentationVisible { get; }
    /// <summary>
    /// 이 기기의 1인칭 화면에서 손에 든 아이템을 그릴 레이어입니다. 1인칭 팔이 없으면 -1이고 아이템은 원래 레이어를 유지합니다.
    /// </summary>
    int HeldItemLayer { get; }
    HotbarSlot ActiveHotbarSlot { get; }
    bool IsActiveCarryItem(NetworkObject itemObject);
    bool TryGetActiveCarryItem(out NetworkObject itemObject);
    bool TryGetCarryPose(
        ItemCarryPose pose,
        out Vector3 position,
        out Quaternion rotation);
    bool TryGetSimulationView(out Vector3 eyePosition, out Quaternion viewRotation);
    Vector3 GetViewAttachedPointVelocity(Vector3 worldPoint);
}

public interface IPlayerInventoryActions : IPlayerInventoryView
{
}

/// <summary>
/// 플레이어가 아닌 소지자(집사 등)가 손에 든(Carry) 아이템을 놓을 손 자세를 알려 줍니다.
/// </summary>
public interface IItemHolder
{
    bool TryGetHeldItemPose(out Vector3 position, out Quaternion rotation);
}

public interface IPlayerBackpackView
{
    NetworkObject EquippedBackpackObject { get; }
    bool IsOpen { get; }
    bool TryGetStorage(out BackpackStorage storage);
    bool TryGetEquippedPose(out Vector3 position, out Quaternion rotation);
}

public interface IPlayerCombatActions
{
    void WeaponAttack(IInventoryItemState item, IAttackItem weapon);
}
