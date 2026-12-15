using System.Collections.Generic;
using Fusion;

/// <summary>
/// 자동차 탑승자의 일반·강제 휴대 슬롯과 장착 가방, 짐칸 아이템 보상을 계산합니다.
/// </summary>
public static class ClearRewardCalculator
{
    public static ClearRewardResult Calculate(
        IReadOnlyList<PlayerInventory> boardedInventories,
        IReadOnlyList<NetworkObject> trunkItems)
    {
        ClearRewardResult result = new();
        HashSet<NetworkObject> visitedObjects = new();
        HashSet<PlayerInventory> visitedPlayers = new();

        if (boardedInventories != null)
        {
            foreach (PlayerInventory inventory in boardedInventories)
            {
                TryAddPlayerItems(
                    inventory,
                    visitedPlayers,
                    visitedObjects,
                    result);
            }
        }

        if (trunkItems != null)
        {
            foreach (NetworkObject trunkItem in trunkItems)
            {
                AddItemAndContents(trunkItem, visitedObjects, result);
            }
        }

        return result;
    }

    private static void TryAddPlayerItems(
        PlayerInventory inventory,
        HashSet<PlayerInventory> visitedPlayers,
        HashSet<NetworkObject> visitedObjects,
        ClearRewardResult result)
    {
        if (inventory == null || !visitedPlayers.Add(inventory))
        {
            return;
        }

        for (int i = 0; i < PlayerInventory.CarrySlotCount; i++)
        {
            AddItemAndContents(inventory.GetCarryItem(i), visitedObjects, result);
        }

        AddItemAndContents(inventory.ForcedCarryObject, visitedObjects, result);
        PlayerBackpack backpack = inventory.GetComponent<PlayerBackpack>();
        AddItemAndContents(
            backpack != null ? backpack.EquippedBackpackObject : null,
            visitedObjects,
            result);
    }

    private static void AddItemAndContents(
        NetworkObject itemObject,
        HashSet<NetworkObject> visitedObjects,
        ClearRewardResult result)
    {
        if (itemObject == null || !visitedObjects.Add(itemObject))
        {
            return;
        }

        if (itemObject.TryGetComponent(out IRewardableItem rewardableItem))
        {
            string displayName = itemObject.TryGetComponent(
                out InventoryItem inventoryItem)
                ? inventoryItem.DisplayName
                : itemObject.name;
            result.AddItem(new ClearRewardItemData(
                displayName,
                rewardableItem.Value));
        }

        if (!itemObject.TryGetComponent(out BackpackStorage storage))
        {
            return;
        }

        for (int i = 0; i < BackpackStorage.Capacity; i++)
        {
            AddItemAndContents(storage.GetItem(i), visitedObjects, result);
        }
    }
}
