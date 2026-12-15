using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

[Serializable]
internal sealed class SceneTransitionItemSnapshot
{
    public string PersistenceId;
    public SceneTransitionItemSnapshot[] StorageSlots;

    // 내구도를 쓰지 않는 아이템은 음수로 남겨 복원을 건너뜁니다.
    public float Durability = -1f;

    // [로비 컴퓨터 포장] 판매 상자의 포장 가치·무게와 개수입니다. 판매 상자가 아니면 PackedValue를 음수로 남겨 복원을 건너뜁니다.
    public int PackedValue = -1;
    public float PackedWeight;
    public int PackedItemCount;

    // [의뢰] 판매 상자에 기록된 의뢰 ID입니다. 판매 상자가 아니면 비어 있습니다.
    public int[] RequestIds;

    // [의뢰] 아이템을 얻은 탐험 번호(InventoryItem.FoundExpedition)입니다. 0이면 탐험에서 얻지 않은 아이템입니다.
    public int FoundExpedition;
}

[Serializable]
internal sealed class SceneTransitionPlayerSnapshot
{
    public SceneTransitionItemSnapshot[] CarrySlots;
    public SceneTransitionItemSnapshot ForcedCarry;
    public SceneTransitionItemSnapshot EquippedBackpack;
    public bool HasDied;

    // 씬 전환 직전에 앉아 있던 차량 좌석입니다. 음수면 미탑승입니다.
    public int VehicleSeatIndex = -1;

    // 로비에서 고른 외형입니다. 음수면 기록되지 않아 다음 Spawn에서 새로 고릅니다.
    public int AppearanceIndex = -1;
}

/// <summary>
/// 출발한 차량 짐칸에 실려 있던 아이템 하나와 짐칸 기준 위치입니다.
/// </summary>
[Serializable]
internal sealed class SceneTransitionCargoSnapshot
{
    public SceneTransitionItemSnapshot Item;
    public Vector3 LocalPosition;
    public Quaternion LocalRotation;
}

/// <summary>
/// 씬 전환 때 소지품을 캡처할 아바타 하나입니다.
/// 접속 중인 플레이어와, 연결이 끊긴 채 재접속 유예 중인 아바타가 모두 대상입니다.
/// </summary>
internal readonly struct SceneTransitionCaptureTarget
{
    public SceneTransitionCaptureTarget(
        PlayerKey key,
        NetworkObject playerObject,
        bool isConnected,
        float remainingGraceSeconds,
        string label)
    {
        Key = key;
        PlayerObject = playerObject;
        IsConnected = isConnected;
        RemainingGraceSeconds = remainingGraceSeconds;
        Label = label;
    }

    public PlayerKey Key { get; }
    public NetworkObject PlayerObject { get; }

    /// <summary>접속 중이면 다음 씬 Spawn에서 바로 복원하고, 끊긴 아바타면 재접속 유예 보관함에 넣습니다.</summary>
    public bool IsConnected { get; }

    /// <summary>끊긴 아바타의 남은 유예 시간(초)입니다. 보관함에서도 이 시간이 지나면 버립니다.</summary>
    public float RemainingGraceSeconds { get; }

    /// <summary>로그에 쓸 이름입니다.</summary>
    public string Label { get; }
}

internal interface IPlayerLoadoutTransitionAdapter
{
    bool HasSceneAuthority { get; }

    /// <summary>
    /// 지금 씬에서 소지품을 캡처할 아바타들입니다.
    /// </summary>
    IEnumerable<SceneTransitionCaptureTarget> CaptureTargets { get; }

    /// <summary>
    /// PlayerRef의 플레이어 키를 찾습니다. 접속 토큰을 읽지 못하면 PlayerRef로 만든 대체 키를 돌려줍니다.
    /// </summary>
    PlayerKey ResolveKey(PlayerRef player);

    bool TryCapturePlayer(
        SceneTransitionCaptureTarget target,
        out SceneTransitionPlayerSnapshot snapshot);
    bool TryRestorePlayer(
        PlayerRef player,
        SceneTransitionPlayerSnapshot snapshot);
    SceneTransitionCargoSnapshot[] CaptureVehicleCargo();
    void RestoreVehicleCargo(SceneTransitionCargoSnapshot[] cargo);
}

/// <summary>
/// 하나의 세션에서 씬 전환 세대와 플레이어별 로드아웃 스냅샷의 생명주기를 관리합니다.
/// 스냅샷은 PlayerRef가 아니라 플레이어 키로 보관합니다. 연결이 끊겼다 돌아온 플레이어는 PlayerRef가 바뀌기 때문입니다.
/// [재접속 유예] 전환 중 나갔거나 끊긴 채 전환된 플레이어의 스냅샷은 보관함에 따로 두어,
/// 다음 전환을 막지 않고 유예 시간 안에 돌아오면 복원합니다.
/// </summary>
public sealed class SceneTransitionStateService : ISceneTransitionStateService
{
    private sealed class TransitionSnapshot
    {
        public int Generation;
        public readonly Dictionary<PlayerKey, SceneTransitionPlayerSnapshot>
            Players = new();

        // 다음 씬 차량 짐칸에 복원할 아이템입니다. 복원하면 비웁니다.
        public SceneTransitionCargoSnapshot[] VehicleCargo;
    }

    private sealed class ParkedPlayerSnapshot
    {
        public SceneTransitionPlayerSnapshot Snapshot;

        // 이 항목을 만든 전환 세대입니다. 전환이 취소되면(DiscardCapture) 아바타가 그대로 남으므로 같은 세대 항목을 버립니다.
        public int Generation;

        // Time.realtimeSinceStartup 기준 만료 시각입니다. Runner Tick은 씬 전환과 무관하게 흐르지만, 보관함은 Runner 밖에 있어 실시간을 씁니다.
        public float ExpiresAt;
    }

    private readonly IPlayerLoadoutTransitionAdapter loadoutAdapter;
    private readonly Dictionary<PlayerKey, ParkedPlayerSnapshot> parkedPlayers = new();
    private TransitionSnapshot pendingSnapshot;
    private int nextGeneration;

    internal SceneTransitionStateService(
        IPlayerLoadoutTransitionAdapter activeLoadoutAdapter)
    {
        loadoutAdapter = activeLoadoutAdapter ??
                         throw new ArgumentNullException(
                             nameof(activeLoadoutAdapter));
    }

    public bool CaptureCurrentState(out int generation)
    {
        generation = 0;
        if (!loadoutAdapter.HasSceneAuthority)
        {
            Debug.LogError(
                $"{nameof(SceneTransitionStateService)}: 씬 권한이 있는 Runner가 준비되지 않았습니다.");
            return false;
        }

        TryCompleteGeneration();
        if (pendingSnapshot != null)
        {
            Debug.LogError(
                $"{nameof(SceneTransitionStateService)}: 이전 세대 복원이 끝나기 전에 다음 전환을 요청했습니다.");
            return false;
        }

        TransitionSnapshot snapshot = new()
        {
            Generation = ++nextGeneration
        };

        foreach (SceneTransitionCaptureTarget target in loadoutAdapter.CaptureTargets)
        {
            if (!loadoutAdapter.TryCapturePlayer(
                    target,
                    out SceneTransitionPlayerSnapshot playerSnapshot))
            {
                continue;
            }

            if (target.IsConnected)
            {
                snapshot.Players[target.Key] = playerSnapshot;
            }
            else
            {
                // 끊긴 아바타는 다음 씬에 함께 가지 못하므로, 남은 유예 동안 보관함에서 주인을 기다립니다.
                Park(
                    target.Key,
                    playerSnapshot,
                    target.RemainingGraceSeconds,
                    snapshot.Generation);
            }
        }

        snapshot.VehicleCargo = loadoutAdapter.CaptureVehicleCargo();
        pendingSnapshot = snapshot;
        generation = snapshot.Generation;
        TryCompleteGeneration();
        return true;
    }

    public void DiscardCapture(int generation)
    {
        if (pendingSnapshot != null &&
            pendingSnapshot.Generation == generation)
        {
            pendingSnapshot = null;
        }

        // 전환이 취소되면 끊긴 아바타가 그대로 남으므로, 같은 세대에 보관한 소지품을 버려 아이템이 두 번 생기지 않게 합니다.
        List<PlayerKey> discardedKeys = null;
        foreach (KeyValuePair<PlayerKey, ParkedPlayerSnapshot> entry in parkedPlayers)
        {
            if (entry.Value.Generation == generation)
            {
                discardedKeys ??= new List<PlayerKey>();
                discardedKeys.Add(entry.Key);
            }
        }

        if (discardedKeys == null)
        {
            return;
        }

        foreach (PlayerKey key in discardedKeys)
        {
            parkedPlayers.Remove(key);
        }
    }

    public bool TryPeekAppearance(PlayerRef player, out int appearanceIndex)
    {
        appearanceIndex = -1;
        if (!TryFindSnapshot(
                loadoutAdapter.ResolveKey(player),
                out SceneTransitionPlayerSnapshot snapshot,
                out _))
        {
            return false;
        }

        appearanceIndex = snapshot.AppearanceIndex;
        return appearanceIndex >= 0;
    }

    public bool TryRestorePlayer(PlayerRef player)
    {
        PlayerKey key = loadoutAdapter.ResolveKey(player);
        if (!loadoutAdapter.HasSceneAuthority ||
            !TryFindSnapshot(
                key,
                out SceneTransitionPlayerSnapshot snapshot,
                out bool isParked))
        {
            return false;
        }

        bool didRestore = false;
        try
        {
            didRestore = loadoutAdapter.TryRestorePlayer(player, snapshot);
        }
        catch (Exception exception)
        {
            Debug.LogError(
                $"{nameof(SceneTransitionStateService)}: Player {player} 로드아웃 복원 중 오류가 발생했습니다.");
            Debug.LogException(exception);
        }
        finally
        {
            // 한 번 복원을 시도한 스냅샷은 다시 쓰지 않습니다(아이템이 두 번 생기지 않게).
            if (isParked)
            {
                parkedPlayers.Remove(key);
            }
            else
            {
                pendingSnapshot.Players.Remove(key);
                TryCompleteGeneration();
            }
        }

        return didRestore;
    }

    public void RestoreVehicleCargo()
    {
        if (!loadoutAdapter.HasSceneAuthority ||
            pendingSnapshot?.VehicleCargo == null)
        {
            return;
        }

        try
        {
            loadoutAdapter.RestoreVehicleCargo(pendingSnapshot.VehicleCargo);
        }
        catch (Exception exception)
        {
            Debug.LogError(
                $"{nameof(SceneTransitionStateService)}: 차량 짐칸 복원 중 오류가 발생했습니다.");
            Debug.LogException(exception);
        }
        finally
        {
            pendingSnapshot.VehicleCargo = null;
            TryCompleteGeneration();
        }
    }

    public void RemovePlayer(PlayerRef player)
    {
        if (pendingSnapshot == null)
        {
            return;
        }

        PlayerKey key = loadoutAdapter.ResolveKey(player);
        if (pendingSnapshot.Players.TryGetValue(
                key,
                out SceneTransitionPlayerSnapshot snapshot))
        {
            pendingSnapshot.Players.Remove(key);

            // [재접속 유예] 전환 도중 끊긴 플레이어도 유예 안에 돌아오면 소지품을 되찾도록 보관함으로 옮깁니다.
            // PlayerRef로 만든 대체 키는 재접속에서 같은 사람으로 알아볼 수 없으므로 버립니다.
            if (!key.IsPlayerRefFallback)
            {
                Park(
                    key,
                    snapshot,
                    SessionRules.DisconnectGraceSeconds,
                    pendingSnapshot.Generation);
            }
        }

        TryCompleteGeneration();
    }

    public bool HasPlayerSnapshot(PlayerKey key)
    {
        return TryFindSnapshot(key, out _, out _);
    }

    public void Clear()
    {
        pendingSnapshot = null;
        parkedPlayers.Clear();
    }

    private void Park(
        PlayerKey key,
        SceneTransitionPlayerSnapshot snapshot,
        float graceSeconds,
        int generation)
    {
        if (!key.IsValid || snapshot == null || graceSeconds <= 0f)
        {
            return;
        }

        parkedPlayers[key] = new ParkedPlayerSnapshot
        {
            Snapshot = snapshot,
            Generation = generation,
            ExpiresAt = Time.realtimeSinceStartup + graceSeconds
        };
    }

    /// <summary>
    /// 대기 중인 세대 스냅샷을 먼저 찾고, 없으면 재접속 유예 보관함에서 찾습니다. 만료된 보관 항목은 이때 버립니다.
    /// </summary>
    private bool TryFindSnapshot(
        PlayerKey key,
        out SceneTransitionPlayerSnapshot snapshot,
        out bool isParked)
    {
        isParked = false;
        snapshot = null;
        if (!key.IsValid)
        {
            return false;
        }

        if (pendingSnapshot != null &&
            pendingSnapshot.Players.TryGetValue(key, out snapshot))
        {
            return true;
        }

        if (!parkedPlayers.TryGetValue(key, out ParkedPlayerSnapshot parked))
        {
            return false;
        }

        if (Time.realtimeSinceStartup > parked.ExpiresAt)
        {
            parkedPlayers.Remove(key);
            Debug.Log(
                $"{nameof(SceneTransitionStateService)}: 플레이어 {key}가 유예 시간 안에 돌아오지 않아 보관한 소지품을 버립니다.");
            return false;
        }

        snapshot = parked.Snapshot;
        isParked = true;
        return true;
    }

    private void TryCompleteGeneration()
    {
        if (pendingSnapshot == null ||
            pendingSnapshot.Players.Count > 0 ||
            pendingSnapshot.VehicleCargo != null)
        {
            return;
        }

        pendingSnapshot = null;
    }
}
