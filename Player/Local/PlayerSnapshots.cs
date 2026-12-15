using System;
using Fusion;
using UnityEngine;

/// <summary>
/// 플레이어 컴포넌트의 복제 상태를 UI가 읽는 스냅샷으로 만듭니다.
/// 로컬 플레이어(LocalPlayerManager)와 관전 대상(SpectatedPlayerAdapter)이 같은 변환을 씁니다.
/// </summary>
internal static class PlayerSnapshots
{
    public static PlayerStatusSnapshot CreateStatus(PlayerStatus playerStatus)
    {
        if (playerStatus == null)
        {
            return default;
        }

        float hpRatio = playerStatus.MaxHealth > 0
            ? Mathf.Clamp01(
                (float)playerStatus.CurrentHealth / playerStatus.MaxHealth)
            : 0f;
        float staminaRatio = playerStatus.MaxStamina > 0f
            ? Mathf.Clamp01(
                playerStatus.Stamina / playerStatus.MaxStamina)
            : 0f;
        // [음료] 강화 타이머는 Runner가 있어야 읽을 수 있으므로 스폰된 뒤에만 확인합니다.
        bool isBoosted = playerStatus.IsNetworkSpawned && playerStatus.IsBoosted;
        return new PlayerStatusSnapshot(
            hpRatio,
            staminaRatio,
            playerStatus.PlayerName,
            playerStatus.IsDead,
            playerStatus.IsBoarded,
            playerStatus.MissedDeparture,
            isBoosted,
            isBoosted ? playerStatus.BoostRemainingSeconds : 0f);
    }

    public static PlayerInventorySnapshot CreateInventory(PlayerInventory inventory)
    {
        if (inventory == null)
        {
            return default;
        }

        InventoryItemSnapshot[] carryItems =
            new InventoryItemSnapshot[PlayerInventory.CarrySlotCount];
        for (int i = 0; i < carryItems.Length; i++)
        {
            carryItems[i] = CreateItem(inventory.GetCarryItem(i));
        }

        inventory.TryGetActiveHotbarItem(out NetworkObject activeItemObject);
        return new PlayerInventorySnapshot(
            carryItems,
            CreateItem(inventory.ForcedCarryObject),
            MapHotbarSlot(inventory.ActiveHotbarSlot),
            CreateItem(activeItemObject));
    }

    private static InventoryItemSnapshot CreateItem(NetworkObject itemObject)
    {
        if (itemObject == null ||
            !itemObject.TryGetComponent(out InventoryItem item))
        {
            return default;
        }

        return new InventoryItemSnapshot(
            item.transform,
            item.GetItemIcon(),
            CreateDurabilityRatioReader(itemObject),
            item.Definition != null ? item.Definition.ControlHints : null);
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

    private static PlayerHotbarSlot MapHotbarSlot(HotbarSlot slot)
    {
        return slot switch
        {
            HotbarSlot.Carry1 => PlayerHotbarSlot.Carry1,
            HotbarSlot.Carry2 => PlayerHotbarSlot.Carry2,
            HotbarSlot.Carry3 => PlayerHotbarSlot.Carry3,
            HotbarSlot.Backpack => PlayerHotbarSlot.Backpack,
            HotbarSlot.ForcedCarry => PlayerHotbarSlot.ForcedCarry,
            _ => PlayerHotbarSlot.Unarmed
        };
    }
}
