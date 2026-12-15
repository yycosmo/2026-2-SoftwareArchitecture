using System;
using Fusion;
using UnityEngine;

/// <summary>
/// 로컬 플레이어의 가방 도메인을 UI용 읽기 모델과 명령 포트로 변환합니다.
/// </summary>
internal sealed class LocalBackpackAdapter :
    IBackpackReadModel,
    IBackpackCommands,
    IDisposable
{
    private readonly PlayerInventory inventory;
    private readonly PlayerBackpack backpack;
    private BackpackStorage subscribedStorage;

    public LocalBackpackAdapter(
        PlayerInventory playerInventory,
        PlayerBackpack playerBackpack)
    {
        inventory = playerInventory ??
                    throw new ArgumentNullException(nameof(playerInventory));
        backpack = playerBackpack ??
                   throw new ArgumentNullException(nameof(playerBackpack));
        inventory.StateChanged += HandleStateChanged;
        backpack.StateChanged += HandleStateChanged;
        UpdateStorageSubscription();
        BackpackSnapshot = CreateSnapshot();
    }

    public BackpackSnapshot BackpackSnapshot { get; private set; }

    public event Action<BackpackSnapshot> BackpackSnapshotChanged;

    public void RequestBackpackSwap(
        int backpackSlotIndex,
        int carrySlotIndex)
    {
        backpack.RequestSwap(backpackSlotIndex, carrySlotIndex);
    }

    public void RequestBackpackSlotSwap(
        int firstSlotIndex,
        int secondSlotIndex)
    {
        backpack.RequestSwapBackpackSlots(firstSlotIndex, secondSlotIndex);
    }

    public void RequestCarrySlotSwap(
        int firstSlotIndex,
        int secondSlotIndex)
    {
        backpack.RequestSwapCarrySlots(firstSlotIndex, secondSlotIndex);
    }

    public void RequestDropFromBackpack(
        int backpackSlotIndex,
        Vector3 viewDirection)
    {
        backpack.RequestDropFromOpenedBackpack(
            backpackSlotIndex,
            viewDirection);
    }

    public void RequestDropFromCarry(int carrySlotIndex, Vector3 viewDirection)
    {
        backpack.RequestDropCarrySlot(carrySlotIndex, viewDirection);
    }

    public void RequestOpenBackpack()
    {
        backpack.RequestOpen();
    }

    public void RequestCloseBackpack()
    {
        backpack.RequestClose();
    }

    public void Dispose()
    {
        inventory.StateChanged -= HandleStateChanged;
        backpack.StateChanged -= HandleStateChanged;
        UnsubscribeStorage();
    }

    private void HandleStateChanged()
    {
        UpdateStorageSubscription();
        PublishSnapshot();
    }

    private void HandleStorageChanged(BackpackStorage storage)
    {
        if (storage == subscribedStorage)
        {
            PublishSnapshot();
        }
    }

    private void PublishSnapshot()
    {
        BackpackSnapshot = CreateSnapshot();
        BackpackSnapshotChanged?.Invoke(BackpackSnapshot);
    }

    private BackpackSnapshot CreateSnapshot()
    {
        InventoryItemSnapshot[] backpackItems =
            new InventoryItemSnapshot[BackpackStorage.Capacity];
        bool hasBackpack = backpack.TryGetStorage(out _);
        if (TryGetShownStorage(out BackpackStorage storage))
        {
            for (int i = 0; i < backpackItems.Length; i++)
            {
                backpackItems[i] = CreateItemSnapshot(storage.GetItem(i));
            }
        }

        InventoryItemSnapshot[] carryItems =
            new InventoryItemSnapshot[PlayerInventory.CarrySlotCount];
        for (int i = 0; i < carryItems.Length; i++)
        {
            carryItems[i] = CreateItemSnapshot(inventory.GetCarryItem(i));
        }

        return new BackpackSnapshot(
            backpackItems,
            carryItems,
            hasBackpack,
            backpack.IsOpen);
    }

    /// <summary>
    /// 가방 창에 보여 줄 저장소입니다. 창을 열어 둔 가방이 있으면 그 가방(바닥에 놓였거나 다른 플레이어가 멘 가방일 수 있음),
    /// 없으면 자신이 멘 가방입니다.
    /// </summary>
    private bool TryGetShownStorage(out BackpackStorage storage)
    {
        return backpack.TryGetOpenedStorage(out storage) ||
               backpack.TryGetStorage(out storage);
    }

    private void UpdateStorageSubscription()
    {
        TryGetShownStorage(out BackpackStorage nextStorage);
        if (subscribedStorage == nextStorage)
        {
            return;
        }

        UnsubscribeStorage();
        subscribedStorage = nextStorage;
        if (subscribedStorage != null)
        {
            subscribedStorage.SnapshotChanged += HandleStorageChanged;
        }
    }

    private void UnsubscribeStorage()
    {
        if (subscribedStorage != null)
        {
            subscribedStorage.SnapshotChanged -= HandleStorageChanged;
        }

        subscribedStorage = null;
    }

    private static InventoryItemSnapshot CreateItemSnapshot(
        NetworkObject itemObject)
    {
        if (itemObject == null ||
            !itemObject.TryGetComponent(out InventoryItem item))
        {
            return default;
        }

        return new InventoryItemSnapshot(
            item.transform,
            item.GetItemIcon(),
            CreateDurabilityRatioReader(itemObject));
    }

    private static Func<float> CreateDurabilityRatioReader(NetworkObject itemObject)
    {
        if (!itemObject.TryGetComponent(out ItemDurability durability) ||
            !durability.HasDurability)
        {
            return null;
        }

        // 아이템이 디스폰된 뒤에 읽히면 빈 게이지로 표시합니다.
        return () => durability != null ? durability.Normalized : 0f;
    }
}
