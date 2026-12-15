using System;
using Fusion;
using UnityEngine;

/// <summary>
/// 내구도를 모두 소모한 아이템을 어떻게 처리할지 나타냅니다.
/// </summary>
public enum ItemDepletionBehavior : byte
{
    /// <summary>아이템은 남기고 사용만 막습니다.</summary>
    DisableUse,
    /// <summary>아이템을 인벤토리에서 제거하고 디스폰합니다.</summary>
    Destroy
}

/// <summary>
/// 아이템의 내구도를 State Authority(호스트)에서 관리하고 모든 클라이언트에 복제합니다.
/// 언제 얼마나 소모할지는 각 아이템이 결정하고, 이 컴포넌트는 값과 고갈 처리만 책임집니다.
/// 최대치와 고갈 처리 방식은 아이템의 ItemDefinition에서 읽습니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class ItemDurability : NetworkBehaviour
{
    private InventoryItem item;

    /// <summary>
    /// 모든 클라이언트에 동기화된 현재 내구도입니다.
    /// </summary>
    [Networked] public float Current { get; private set; }

    /// <summary>
    /// 정의에 설정된 최대 내구도입니다. 0이면 내구도를 사용하지 않습니다.
    /// </summary>
    public float Max => Item != null && Item.Definition != null
        ? Item.Definition.MaxDurability
        : 0f;

    public bool HasDurability => Max > 0f;

    /// <summary>
    /// 내구도를 모두 소모했는지 여부입니다. 내구도를 사용하지 않는 아이템은 항상 false입니다.
    /// </summary>
    public bool IsDepleted =>
        HasDurability &&
        Object != null &&
        Object.IsValid &&
        Current <= 0f;

    public float Normalized => HasDurability && Object != null && Object.IsValid
        ? Mathf.Clamp01(Current / Max)
        : 1f;

    /// <summary>
    /// 호스트에서 내구도가 0이 되는 순간 한 번 발생합니다.
    /// 고갈 처리 방식이 Destroy이면 이 이벤트가 끝난 뒤 아이템을 디스폰합니다.
    /// </summary>
    public event Action Depleted;

    private InventoryItem Item
    {
        get
        {
            item ??= GetComponent<InventoryItem>();
            return item;
        }
    }

    public override void Spawned()
    {
        // 새로 생성된 아이템은 최대치로 시작합니다.
        // 씬 전환 복원은 생성 직후 RestoreForSceneTransition으로 덮어씁니다.
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            Current = Max;
        }
    }

    /// <summary>
    /// 호스트에서 내구도를 소모합니다. 이미 고갈되었거나 내구도를 쓰지 않는 아이템이면 false를 반환합니다.
    /// </summary>
    public bool TryConsume(float amount)
    {
        if (!HasStateAuthority ||
            !HasDurability ||
            amount <= 0f ||
            Current <= 0f)
        {
            return false;
        }

        Current = Mathf.Max(0f, Current - amount);
        if (Current <= 0f)
        {
            HandleDepleted();
        }

        return true;
    }

    /// <summary>
    /// 호스트에서 내구도를 회복합니다. 손전등 배터리 교체 같은 회복 기능에서 사용합니다.
    /// </summary>
    public bool TryRestore(float amount)
    {
        if (!HasStateAuthority ||
            !HasDurability ||
            amount <= 0f ||
            Current >= Max)
        {
            return false;
        }

        Current = Mathf.Min(Max, Current + amount);
        return true;
    }

    /// <summary>
    /// 씬 전환 스냅샷에 저장된 내구도를 복원합니다.
    /// </summary>
    internal void RestoreForSceneTransition(float value)
    {
        if (HasStateAuthority && HasDurability)
        {
            Current = Mathf.Clamp(value, 0f, Max);
        }
    }

    private void HandleDepleted()
    {
        try
        {
            // 손전등 소등처럼 아이템별 고갈 반응을 디스폰 전에 먼저 실행합니다.
            Depleted?.Invoke();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }

        if (Item.Definition.DepletionBehavior == ItemDepletionBehavior.Destroy)
        {
            TryDestroyDepletedItem();
        }
    }

    /// <summary>
    /// 고갈된 아이템을 소유자의 인벤토리에서 분리한 뒤 디스폰합니다.
    /// 내구도는 손에 들고 사용하는 동안에만 소모되므로 휴대 중인 활성 아이템을 기준으로 처리합니다.
    /// </summary>
    private void TryDestroyDepletedItem()
    {
        if (Object == null || !Object.IsValid || Runner == null)
        {
            return;
        }

        if (Item.Location == ItemLocation.Carry)
        {
            if (Item.ContainerObject == null ||
                !Item.ContainerObject.TryGetComponent(out PlayerInventory inventory) ||
                !inventory.TryDetachActiveCarryItemForDespawn(Object))
            {
                Debug.LogWarning(
                    $"{nameof(ItemDurability)}: '{name}'을 인벤토리에서 분리하지 못해 사용 불가 상태로 남깁니다.",
                    this);
                return;
            }
        }
        else if (Item.Location != ItemLocation.World)
        {
            // 가방이나 장착 슬롯의 아이템은 컨테이너 참조가 남지 않도록 디스폰하지 않습니다.
            Debug.LogWarning(
                $"{nameof(ItemDurability)}: '{name}'이 {Item.Location} 위치에 있어 사용 불가 상태로 남깁니다.",
                this);
            return;
        }

        Runner.Despawn(Object);
    }
}
