using System;
using Fusion;
using UnityEngine;

/// <summary>
/// 세션을 완전히 떠난 플레이어의 아바타를 정리합니다.
/// 들고 있던 아이템과 가방 내용물을 바닥에 내려놓고, 빈 가방과 아바타를 지웁니다.
/// 재접속 유예가 없는 경우(Player 프리팹에 PlayerConnectionPresence가 없을 때)와 유예가 끝났을 때 함께 씁니다.
/// </summary>
public static class PlayerDepartureCleanup
{
    /// <summary>
    /// 소지품을 내려놓은 뒤 아바타를 Despawn합니다. 아이템 처리에 실패해도 아바타 제거는 계속합니다.
    /// State Authority(호스트)에서만 호출합니다.
    /// </summary>
    public static void DropCarriedItemsAndDespawn(NetworkRunner runner, NetworkObject playerObject)
    {
        if (runner == null ||
            !runner.IsRunning ||
            playerObject == null ||
            !playerObject.IsValid)
        {
            return;
        }

        DropCarriedItems(playerObject);
        runner.Despawn(playerObject);
    }

    /// <summary>
    /// 사망 시와 같은 드롭 경로로 소지 아이템과 가방 내용물을 현재 위치 주변 바닥에 내려놓고, 빈 가방은 없앱니다.
    /// </summary>
    private static void DropCarriedItems(NetworkObject playerObject)
    {
        if (!playerObject.HasStateAuthority ||
            !playerObject.TryGetComponent(out PlayerInventory inventory))
        {
            return;
        }

        try
        {
            inventory.DropAllItem();
            if (playerObject.TryGetComponent(out PlayerBackpack backpack))
            {
                backpack.DespawnEquippedBackpack();
            }
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, playerObject);
        }
    }
}
