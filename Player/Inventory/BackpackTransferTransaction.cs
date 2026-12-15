using Fusion;
using UnityEngine;

public enum BackpackTransferResult
{
    Succeeded,
    InvalidRequest,
    ForcedCarryActive,
    InvalidItem,
    StateChanged,
    MoveRejected
}

/// <summary>
/// 가방 저장소에 아이템을 넣고 빼는 권위 있는 처리를 원자적으로 수행합니다.
/// 대상 저장소는 플레이어가 멘 가방일 수도, 바닥에 놓였거나 다른 플레이어가 멘 가방일 수도 있습니다.
/// 가방 창이 열려 있어야 하는 요청인지는 호출하는 쪽이 확인합니다.
/// </summary>
internal static class BackpackTransferTransaction
{
    /// <summary>
    /// 휴대 슬롯 한 칸과 가방 한 칸의 아이템을 맞바꿉니다. 한쪽이 비어 있으면 그 칸으로 옮깁니다.
    /// </summary>
    public static BackpackTransferResult Execute(
        PlayerInventory inventory,
        BackpackStorage storage,
        int backpackSlotIndex,
        int carrySlotIndex)
    {
        if (inventory == null || storage == null ||
            !inventory.HasStateAuthority ||
            !storage.HasStateAuthority ||
            carrySlotIndex < 0 || carrySlotIndex >= PlayerInventory.CarrySlotCount ||
            backpackSlotIndex < 0 || backpackSlotIndex >= BackpackStorage.Capacity)
        {
            return BackpackTransferResult.InvalidRequest;
        }

        if (inventory.ForcedCarryObject != null)
        {
            return BackpackTransferResult.ForcedCarryActive;
        }

        NetworkObject carryObject = inventory.GetCarryItem(carrySlotIndex);
        NetworkObject storedObject = storage.GetItem(backpackSlotIndex);
        if (!IsValidItem(
                carryObject,
                ItemLocation.Carry,
                inventory.Object) ||
            !IsValidItem(
                storedObject,
                ItemLocation.Backpack,
                storage.Object))
        {
            return BackpackTransferResult.InvalidItem;
        }

        InventoryItem carryItem = carryObject != null
            ? carryObject.GetComponent<InventoryItem>()
            : null;
        InventoryItem storedItem = storedObject != null
            ? storedObject.GetComponent<InventoryItem>()
            : null;

        if (carryItem != null &&
            !carryItem.TryMoveToContainer(
                ItemLocation.Backpack,
                storage.Object))
        {
            return BackpackTransferResult.MoveRejected;
        }

        if (storedItem != null &&
            !storedItem.TryMoveToContainer(
                ItemLocation.Carry,
                inventory.Object))
        {
            carryItem?.TryMoveToContainer(
                ItemLocation.Carry,
                inventory.Object);
            return BackpackTransferResult.MoveRejected;
        }

        if (!storage.TryReplaceItem(
                backpackSlotIndex,
                storedObject,
                carryObject))
        {
            RollBackLocations(
                carryItem,
                storedItem,
                inventory.Object,
                storage.Object);
            return BackpackTransferResult.StateChanged;
        }

        if (!inventory.TryReplaceCarrySlotFromBackpack(
                carrySlotIndex,
                carryObject,
                storedObject))
        {
            storage.TryReplaceItem(
                backpackSlotIndex,
                carryObject,
                storedObject);
            RollBackLocations(
                carryItem,
                storedItem,
                inventory.Object,
                storage.Object);
            return BackpackTransferResult.StateChanged;
        }

        TurnOffFlashlight(carryObject);
        inventory.HandleBackpackContentsChanged();
        RefreshWearer(storage, inventory);
        return BackpackTransferResult.Succeeded;
    }

    /// <summary>
    /// 손에 든 아이템을 가방의 첫 빈 칸에 넣습니다. 가방 창을 열지 않고 E로 넣을 때 씁니다.
    /// </summary>
    public static BackpackTransferResult Deposit(
        PlayerInventory inventory,
        BackpackStorage storage)
    {
        if (inventory == null || storage == null ||
            inventory.GetCarryItem(inventory.ActiveCarrySlotIndex) == null ||
            !storage.TryGetFirstEmptySlot(out int backpackSlotIndex))
        {
            return BackpackTransferResult.InvalidRequest;
        }

        return Execute(
            inventory,
            storage,
            backpackSlotIndex,
            inventory.ActiveCarrySlotIndex);
    }

    /// <summary>
    /// 월드에 놓인 아이템을 손 칸을 거치지 않고 가방의 첫 빈 칸에 넣습니다.
    /// 가방이 가득 찼거나 넣을 수 없는 아이템이면 아무것도 바꾸지 않고 false를 반환합니다.
    /// </summary>
    public static bool StoreWorldItem(
        BackpackStorage storage,
        NetworkObject itemObject)
    {
        if (storage == null ||
            !storage.TryGetFirstEmptySlot(out int backpackSlotIndex) ||
            !storage.TryAssignRestoredItem(backpackSlotIndex, itemObject))
        {
            return false;
        }

        TurnOffFlashlight(itemObject);
        RefreshWearer(storage, null);
        return true;
    }

    /// <summary>
    /// 가방 칸의 아이템을, 꺼낸 플레이어의 시선 기준 방향으로 팔 거리만큼 떨어진 곳에서 그 방향으로 던집니다.
    /// </summary>
    /// <param name="viewDirection">시선 기준으로 내려놓을 방향입니다.</param>
    /// <param name="tossSpeed">내려놓는 방향으로 던지는 속력입니다. 0이면 던지지 않습니다.</param>
    public static bool DropToWorld(
        BackpackStorage storage,
        int backpackSlotIndex,
        NetworkObject playerObject,
        Vector3 viewDirection,
        float tossSpeed)
    {
        NetworkObject itemObject = storage != null
            ? storage.GetItem(backpackSlotIndex)
            : null;
        if (itemObject == null ||
            !itemObject.TryGetComponent(out InventoryItem item) ||
            !item.TryDropFromContainer(
                playerObject,
                ItemLocation.Backpack,
                storage.Object,
                viewDirection,
                tossSpeed))
        {
            return false;
        }

        storage.TryReplaceItem(backpackSlotIndex, itemObject, null);
        RefreshWearer(storage, null);
        return true;
    }

    private static bool IsValidItem(
        NetworkObject itemObject,
        ItemLocation expectedLocation,
        NetworkObject expectedContainer)
    {
        if (itemObject == null)
        {
            return true;
        }

        return BackpackStorage.CanHold(itemObject) &&
               itemObject.TryGetComponent(out InventoryItem item) &&
               item.HasStateAuthority &&
               item.Location == expectedLocation &&
               item.ContainerObject == expectedContainer;
    }

    private static void TurnOffFlashlight(NetworkObject itemObject)
    {
        if (itemObject != null &&
            itemObject.TryGetComponent(out FlashlightItem flashlight))
        {
            flashlight.SetLit(false);
        }
    }

    /// <summary>
    /// 가방을 멘 플레이어의 이동 속도에 바뀐 내용물 무게를 반영합니다.
    /// 다른 플레이어가 넣고 뺀 경우에도 멘 사람 쪽을 갱신해야 합니다.
    /// </summary>
    private static void RefreshWearer(
        BackpackStorage storage,
        PlayerInventory alreadyRefreshed)
    {
        if (storage.TryGetOwningPlayer(out IPlayerInventoryView wearer) &&
            wearer is PlayerInventory wearerInventory &&
            wearerInventory != alreadyRefreshed)
        {
            wearerInventory.HandleBackpackContentsChanged();
        }
    }

    private static void RollBackLocations(
        InventoryItem carryItem,
        InventoryItem storedItem,
        NetworkObject playerObject,
        NetworkObject storageObject)
    {
        storedItem?.TryMoveToContainer(
            ItemLocation.Backpack,
            storageObject);
        carryItem?.TryMoveToContainer(
            ItemLocation.Carry,
            playerObject);
    }
}
