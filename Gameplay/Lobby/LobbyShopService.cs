using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// State Authority에서 로비 구매와 판매 규칙을 적용합니다.
/// </summary>
public sealed class LobbyShopService
{
    private readonly NetworkRunner runner;
    private readonly LobbySessionState state;
    private readonly LobbySessionCatalog catalog;

    // [의뢰] 판매한 아이템이 납품하지 않은 의뢰의 목표면 의뢰를 납품 완료로 바꾸고 보수를 지급합니다. 없으면 의뢰 없이 판매만 합니다.
    private readonly LobbyRequestBoard requestBoard;

    // 판매 한 번에 완료할 의뢰 ID를 모으는 재사용 목록입니다.
    private readonly List<int> matchedRequestIds = new();

    public LobbyShopService(
        NetworkRunner runner,
        LobbySessionState state,
        LobbySessionCatalog catalog,
        LobbyRequestBoard requestBoard = null)
    {
        this.runner = runner;
        this.state = state;
        this.catalog = catalog;
        this.requestBoard = requestBoard;
    }

    public LobbyCommandResultCode TryBuy(
        PlayerRef requester,
        LobbyProductId productId)
    {
        if (!HasStateAuthority())
        {
            return LobbyCommandResultCode.NotStateAuthority;
        }

        if (!TryGetPlayerInventory(requester, out PlayerInventory inventory))
        {
            return LobbyCommandResultCode.InvalidPlayer;
        }

        if (catalog == null ||
            !catalog.TryGetProduct(productId, out LobbyProductDefinition product))
        {
            return LobbyCommandResultCode.InvalidProduct;
        }

        if (product.Prefab == null ||
            !product.Prefab.TryGetComponent<InventoryItem>(out _))
        {
            return LobbyCommandResultCode.MissingPurchasePrefab;
        }

        if (state.PartyFunds < product.Price)
        {
            return LobbyCommandResultCode.InsufficientFunds;
        }

        if (!inventory.TryGetFirstEmptyCarrySlot(out int slotIndex))
        {
            return LobbyCommandResultCode.NoEmptyCarrySlot;
        }

        if (!TrySpawnAndAssign(product.Prefab, inventory, slotIndex))
        {
            return LobbyCommandResultCode.PurchaseSpawnFailed;
        }

        if (state.TrySpendFunds(product.Price))
        {
            return LobbyCommandResultCode.Success;
        }

        NetworkObject assignedItem = inventory.GetCarryItem(slotIndex);
        if (assignedItem != null &&
            inventory.TryDetachCarryItemForDespawn(slotIndex, assignedItem))
        {
            TryDespawn(assignedItem);
        }

        return LobbyCommandResultCode.NotStateAuthority;
    }

    public LobbyCommandResultCode TrySell(PlayerRef requester)
    {
        if (!HasStateAuthority())
        {
            return LobbyCommandResultCode.NotStateAuthority;
        }

        if (!TryGetPlayerInventory(requester, out PlayerInventory inventory))
        {
            return LobbyCommandResultCode.InvalidPlayer;
        }

        if (!inventory.TryGetActiveCarryItem(out NetworkObject activeItem))
        {
            return LobbyCommandResultCode.EmptyActiveSlot;
        }

        if (!activeItem.TryGetComponent(out InventoryItem item) ||
            item.Location != ItemLocation.Carry ||
            item.ContainerObject != inventory.Object ||
            !activeItem.TryGetComponent(out IRewardableItem rewardableItem))
        {
            return LobbyCommandResultCode.UnsellableItem;
        }

        int originalCarrySlot = inventory.ActiveCarrySlotIndex;
        bool wasForcedCarry = originalCarrySlot < 0;
        int rewardValue = Mathf.Max(0, rewardableItem.Value);
        if (!inventory.TryDetachActiveCarryItemForDespawn(activeItem))
        {
            return LobbyCommandResultCode.InvalidPlayer;
        }

        // [의뢰] Despawn 뒤에는 아이템 상태를 읽을 수 없으므로 완료할 의뢰를 먼저 찾아 둡니다.
        // 의뢰 아이템은 판매가 대신 의뢰 보수만 받습니다.
        matchedRequestIds.Clear();
        if (requestBoard != null && requestBoard.CollectMatches(item, matchedRequestIds) > 0)
        {
            rewardValue = 0;
        }

        if (!TryDespawn(activeItem))
        {
            RestoreDetachedItem(
                inventory,
                activeItem,
                originalCarrySlot,
                wasForcedCarry);
            matchedRequestIds.Clear();
            return LobbyCommandResultCode.SaleDespawnFailed;
        }

        if (!state.TryAddFunds(rewardValue))
        {
            matchedRequestIds.Clear();
            return LobbyCommandResultCode.NotStateAuthority;
        }

        CompleteMatchedRequests();
        return LobbyCommandResultCode.Success;
    }

    /// <summary>
    /// 판매대 위에 바닥 상태로 놓인 아이템들을 회수하고 판매 가치의 합만큼 공동 자금을 올립니다.
    /// 판매 연출 동안 누군가 주웠거나 이미 사라진 아이템은 판매하지 않고 건너뜁니다.
    /// </summary>
    public LobbyCommandResultCode TrySellWorldItems(
        IReadOnlyList<InventoryItem> items,
        out int soldValue)
    {
        soldValue = 0;
        if (!HasStateAuthority())
        {
            return LobbyCommandResultCode.NotStateAuthority;
        }

        if (items == null || items.Count == 0)
        {
            return LobbyCommandResultCode.EmptySalePlate;
        }

        long totalValue = 0;
        int soldCount = 0;
        bool hasDespawnFailure = false;
        matchedRequestIds.Clear();
        foreach (InventoryItem item in items)
        {
            // 디스폰된 아이템은 네트워크 상태를 읽지 않고, 손이나 가방으로 옮겨진 아이템은 판매하지 않습니다.
            if (item == null ||
                item.Object == null ||
                !item.Object.IsValid ||
                !item.IsWorldItemReadyAndFree ||
                !item.TryGetComponent(out IRewardableItem rewardableItem))
            {
                continue;
            }

            // TrySell과 같은 기준으로 판매 가치를 계산합니다.
            int rewardValue = Mathf.Max(0, rewardableItem.Value);

            // [의뢰] Despawn 뒤에는 아이템 상태를 읽을 수 없으므로 완료할 의뢰를 먼저 찾아 두고, 회수에 실패하면 되돌립니다.
            // 의뢰 아이템(포장 상자 포함)은 판매가 대신 의뢰 보수만 받습니다.
            int matchedCountBefore = matchedRequestIds.Count;
            if (requestBoard != null && requestBoard.CollectMatches(item, matchedRequestIds) > 0)
            {
                rewardValue = 0;
            }

            if (!TryDespawn(item.Object))
            {
                matchedRequestIds.RemoveRange(
                    matchedCountBefore,
                    matchedRequestIds.Count - matchedCountBefore);
                hasDespawnFailure = true;
                continue;
            }

            totalValue += rewardValue;
            soldCount++;
        }

        if (soldCount == 0)
        {
            matchedRequestIds.Clear();
            return hasDespawnFailure
                ? LobbyCommandResultCode.SaleDespawnFailed
                : LobbyCommandResultCode.EmptySalePlate;
        }

        // 판매 금액(soldValue)은 의뢰 아이템이 아닌 아이템의 가치만 담고, 의뢰 보수는 CompleteMatchedRequests가 지급합니다.
        soldValue = (int)Math.Min(int.MaxValue, totalValue);
        if (!state.TryAddFunds(soldValue))
        {
            matchedRequestIds.Clear();
            return LobbyCommandResultCode.NotStateAuthority;
        }

        CompleteMatchedRequests();
        return LobbyCommandResultCode.Success;
    }

    // [의뢰] 판매가 확정된 뒤 모아 둔 의뢰를 납품 완료로 바꾸고 보수를 지급합니다.
    private void CompleteMatchedRequests()
    {
        if (requestBoard != null && matchedRequestIds.Count > 0)
        {
            requestBoard.DeliverRequests(matchedRequestIds);
        }

        matchedRequestIds.Clear();
    }

    private bool HasStateAuthority()
    {
        return runner != null &&
               runner.IsRunning &&
               state != null &&
               state.HasStateAuthority &&
               state.IsInitialized;
    }

    private bool TryGetPlayerInventory(
        PlayerRef player,
        out PlayerInventory inventory)
    {
        inventory = null;
        if (!player.IsRealPlayer)
        {
            return false;
        }

        NetworkObject playerObject = runner.GetPlayerObject(player);
        return playerObject != null &&
               playerObject.TryGetComponent(out inventory) &&
               inventory.HasStateAuthority;
    }

    private bool TrySpawnAndAssign(
        NetworkObject prefab,
        PlayerInventory inventory,
        int slotIndex)
    {
        if (inventory == null ||
            inventory.Object == null ||
            !inventory.TryGetCarryPose(
                ItemCarryPose.Default,
                out Vector3 spawnPosition,
                out Quaternion spawnRotation))
        {
            return false;
        }

        NetworkObject spawnedItem = null;
        bool slotAssigned = false;
        try
        {
            spawnedItem = runner.Spawn(
                prefab,
                spawnPosition,
                spawnRotation);
            if (spawnedItem == null ||
                !spawnedItem.TryGetComponent<InventoryItem>(out _))
            {
                TryDespawn(spawnedItem);
                return false;
            }

            if (!inventory.TryAssignSpawnedCarryItem(slotIndex, spawnedItem))
            {
                TryDespawn(spawnedItem);
                return false;
            }

            slotAssigned = true;
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            if (slotAssigned)
            {
                inventory.TryDetachCarryItemForDespawn(
                    slotIndex,
                    spawnedItem);
            }

            TryDespawn(spawnedItem);
            return false;
        }
    }

    private bool TryDespawn(NetworkObject itemObject)
    {
        if (itemObject == null || runner == null || !runner.IsRunning)
        {
            return itemObject == null;
        }

        try
        {
            runner.Despawn(itemObject);
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            return false;
        }
    }

    private static void RestoreDetachedItem(
        PlayerInventory inventory,
        NetworkObject itemObject,
        int carrySlotIndex,
        bool wasForcedCarry)
    {
        if (inventory == null || itemObject == null)
        {
            return;
        }

        bool restored = wasForcedCarry
            ? inventory.TryAssignRestoredForcedCarryItem(itemObject)
            : inventory.TryAssignSpawnedCarryItem(carrySlotIndex, itemObject);
        if (restored && wasForcedCarry)
        {
            inventory.FinalizeRestoredLoadout();
        }

        if (!restored)
        {
            Debug.LogError(
                $"{nameof(LobbyShopService)}: 판매 실패 아이템을 원래 슬롯으로 복원하지 못했습니다.",
                inventory);
        }
    }
}
