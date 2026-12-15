using System;
using Fusion;
using UnityEngine;


public interface IPlayerOwnable
{
    bool TryGetOwningPlayer(out IPlayerInventoryView owner);
}

/// <summary>
/// 가방 오브젝트에 귀속되는 고정 6칸 네트워크 저장소입니다.
/// 슬롯 변경은 검증된 가방 트랜잭션을 통해서만 수행합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class BackpackStorage : NetworkBehaviour, IPlayerOwnable
{
    public const int Capacity = 6;

    [Networked, Capacity(Capacity)]
    private NetworkArray<NetworkObject> StorageSlots => default;
    [Networked] public float currentWeight { get; set; }

    private readonly NetworkObject[] publishedStorageSlots =
        new NetworkObject[Capacity];
    private float publishedCurrentWeight;
    private bool hasPublishedSnapshot;
    public event Action<BackpackStorage> SnapshotChanged;

    public override void Spawned()
    {
        PublishSnapshotIfChanged(true);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        hasPublishedSnapshot = false;
        Array.Clear(
            publishedStorageSlots,
            0,
            publishedStorageSlots.Length);
    }

    public override void Render()
    {
        PublishSnapshotIfChanged(false);
    }

    private void PublishSnapshotIfChanged(bool force)
    {
        bool didChange = force ||
                         !hasPublishedSnapshot ||
                         publishedCurrentWeight != currentWeight;
        for (int index = 0; index < Capacity; index++)
        {
            if (publishedStorageSlots[index] != StorageSlots[index])
            {
                didChange = true;
            }
        }

        if (!didChange)
        {
            return;
        }

        for (int index = 0; index < Capacity; index++)
        {
            publishedStorageSlots[index] = StorageSlots[index];
        }

        publishedCurrentWeight = currentWeight;
        hasPublishedSnapshot = true;
        SnapshotChanged?.Invoke(this);
    }

    public NetworkObject GetItem(int index)
    {
        return IsValidSlot(index) ? StorageSlots[index] : null;
    }

    public bool TryGetFirstEmptySlot(out int index)
    {
        for (index = 0; index < Capacity; index++)
        {
            if (StorageSlots[index] == null)
            {
                return true;
            }
        }

        index = -1;
        return false;
    }

    /// <summary>
    /// 가방에 넣을 수 있는 종류의 아이템인지 반환합니다. 가방과 양손 아이템은 넣을 수 없습니다.
    /// </summary>
    public static bool CanHold(NetworkObject itemObject)
    {
        return itemObject != null &&
               itemObject.TryGetComponent(out InventoryItem item) &&
               item is not BackpackItem &&
               !itemObject.TryGetComponent<ITwoHandedItem>(out _);
    }

    public bool TryGetOwningPlayer(out IPlayerInventoryView owner)
    {
        owner = null;
        return TryGetComponent(out BackpackItem backpackItem) &&
               backpackItem.TryGetOwningPlayer(out owner);
    }

    public float GetContainedWeight()
    {
        return currentWeight;
    }

    void SetContainedWeight()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        float total = 0f;

        for (int i = 0; i < Capacity; i++)
        {
            NetworkObject itemObject = GetItem(i);
            if (itemObject != null && itemObject.TryGetComponent(out InventoryItem item))
            {
                total += item.Weight;
            }
        }

        currentWeight = total;
    }

    // 적재량은 칸 수로만 제한하므로, 슬롯이 기대한 아이템을 그대로 들고 있는지만 봅니다.
    private bool CanReplaceItem(int index, NetworkObject expectedItem)
    {
        return HasStateAuthority &&
               IsValidSlot(index) &&
               StorageSlots[index] == expectedItem;
    }

    internal bool TryReplaceItem(
        int index,
        NetworkObject expectedItem,
        NetworkObject replacementItem)
    {
        if (!CanReplaceItem(index, expectedItem))
        {
            return false;
        }

        StorageSlots.Set(index, replacementItem);
        SetContainedWeight();
        return true;
    }

    /// <summary>
    /// 두 칸의 아이템을 맞바꿉니다. 담긴 아이템은 그대로라 무게는 바뀌지 않습니다.
    /// </summary>
    internal void SwapItems(int firstIndex, int secondIndex)
    {
        if (!HasStateAuthority ||
            !IsValidSlot(firstIndex) ||
            !IsValidSlot(secondIndex))
        {
            return;
        }

        NetworkObject firstItem = StorageSlots[firstIndex];
        StorageSlots.Set(firstIndex, StorageSlots[secondIndex]);
        StorageSlots.Set(secondIndex, firstItem);
    }

    /// <summary>
    /// 월드에 놓인 아이템을 빈 칸에 바로 넣습니다. 씬 전환 복원과, 가방을 든 채 줍는 경우에 씁니다.
    /// 가방이 장착 상태든 월드에 놓인 상태든 같은 규칙으로 넣습니다.
    /// </summary>
    internal bool TryAssignRestoredItem(int index, NetworkObject itemObject)
    {
        if (!HasStateAuthority ||
            GetItem(index) != null ||
            !CanHold(itemObject) ||
            !itemObject.TryGetComponent(out InventoryItem item) ||
            !item.HasStateAuthority ||
            !item.IsWorldItemReadyAndFree ||
            !CanReplaceItem(index, null))
        {
            return false;
        }

        Vector3 previousPosition = item.WorldPosition;
        Quaternion previousRotation = item.WorldRotation;
        if (!item.TryMoveToContainer(ItemLocation.Backpack, Object))
        {
            return false;
        }

        if (!TryReplaceItem(index, null, itemObject))
        {
            item.TryPlaceInWorld(
                ItemLocation.Backpack,
                Object,
                previousPosition,
                previousRotation);
            return false;
        }

        return true;
    }

    private static bool IsValidSlot(int index)
    {
        return index >= 0 && index < Capacity;
    }
}
