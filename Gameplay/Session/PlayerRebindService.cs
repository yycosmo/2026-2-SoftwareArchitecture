using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// [재접속] 세션 Runner 오브젝트에 붙어, 플레이어 키로 아바타를 찾아 새 PlayerRef에 다시 연결합니다. 호스트에서만 동작합니다.
/// - 접속하면 접속 토큰의 플레이어 키를 PlayerRef별로 기억합니다.
/// - 연결이 끊기면 아바타의 입력 권한을 비우고 PlayerConnectionPresence의 유예를 시작합니다.
/// - 같은 키로 다시 들어오면 그 아바타의 입력 권한과 PlayerObject를 새 PlayerRef로 옮깁니다.
/// SessionCoordinator가 Runner를 만들 때 함께 추가하고 초기화합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerRebindService : MonoBehaviour
{
    // 호스트에 살아 있는 아바타를 키로 찾습니다. PlayerConnectionPresence가 Spawned/Despawned에서 등록·해제합니다.
    private readonly Dictionary<PlayerKey, PlayerConnectionPresence> avatars = new();

    // 접속한 PlayerRef의 키입니다. 나간 뒤에도 씬 전환 스냅샷 정리에 쓰도록 지우지 않고, 같은 PlayerRef가 다시 접속하면 덮어씁니다.
    private readonly Dictionary<PlayerRef, PlayerKey> playerKeys = new();

    private NetworkRunner runner;
    private RunnerCallbackHub callbackHub;
    private ISceneTransitionStateService transitionState;

    /// <summary>
    /// [호스트 승계] 이 Runner에서 스냅샷 복원(HostMigrationResumer.Resume)이 끝났는지 여부입니다.
    /// HostMigrationResumer.IsAwaitingSnapshotRestore가 읽습니다.
    /// </summary>
    public bool IsResumeCompleted { get; private set; }

    /// <summary>
    /// [호스트 승계] 씬 오브젝트(시계·생성기·차량 등)에 스냅샷 상태를 덮어쓰는 단계까지 끝났는지 여부입니다.
    /// 그 전에는 HostMigrationResumer.IsAwaitingSnapshotRestore가 true라 생성기 같은 Host 전용 초기화가 기다립니다.
    /// </summary>
    public bool IsSceneRestoreCompleted { get; private set; }

    /// <summary>
    /// [호스트 승계] 씬 오브젝트 복원이 끝났음을 기록합니다. HostMigrationResumer와 SessionCoordinator가 부릅니다.
    /// </summary>
    public void MarkSceneRestoreCompleted()
    {
        IsSceneRestoreCompleted = true;
    }

    /// <summary>
    /// [호스트 승계] 스냅샷의 아바타를 모두 되살리고 주인을 다시 정한 뒤 발생합니다.
    /// 그 전에는 스폰 매니저가 새 아바타를 만들지 않고 기다렸다가, 이때 접속 중인 플레이어를 다시 확인합니다.
    /// </summary>
    public event Action ResumeCompleted;

    /// <summary>
    /// [호스트 승계] 승계한 Runner에서 아직 아바타 복원이 끝나지 않았는지 여부입니다. 이 동안 새 아바타를 만들면 중복이 생깁니다.
    /// </summary>
    public bool IsAwaitingAvatarResume =>
        runner != null && runner.IsResume && runner.IsServer && !IsResumeCompleted;

    /// <summary>
    /// Runner 시작 전에 콜백을 구독해, 첫 접속부터 키를 기억합니다.
    /// 다른 PlayerJoined 구독자(스폰 매니저)보다 먼저 구독해 그쪽이 키를 바로 쓸 수 있게 합니다.
    /// </summary>
    public void Initialize(
        NetworkRunner networkRunner,
        RunnerCallbackHub callbacks,
        ISceneTransitionStateService activeTransitionState)
    {
        Unsubscribe();
        runner = networkRunner;
        callbackHub = callbacks;
        transitionState = activeTransitionState;
        avatars.Clear();
        playerKeys.Clear();
        if (callbackHub != null)
        {
            callbackHub.PlayerJoined += HandlePlayerJoined;
        }
    }

    private void OnDestroy() => Unsubscribe();

    /// <summary>
    /// 지금 끊긴 채 유예 중인 아바타들입니다. 씬 전환 때 이들의 소지품도 키로 들고 갑니다.
    /// </summary>
    public IEnumerable<PlayerConnectionPresence> DisconnectedAvatars
    {
        get
        {
            foreach (PlayerConnectionPresence presence in avatars.Values)
            {
                if (IsUsable(presence) && presence.IsDisconnected)
                {
                    yield return presence;
                }
            }
        }
    }

    internal void RegisterAvatar(PlayerKey key, PlayerConnectionPresence presence)
    {
        if (!key.IsValid || presence == null)
        {
            return;
        }

        if (avatars.TryGetValue(key, out PlayerConnectionPresence existing) &&
            existing != presence &&
            IsUsable(existing))
        {
            Debug.LogWarning(
                $"{nameof(PlayerRebindService)}: 키 {key}의 아바타가 이미 있어 새 아바타로 바꿉니다.",
                presence);
        }

        avatars[key] = presence;
    }

    internal void UnregisterAvatar(PlayerKey key, PlayerConnectionPresence presence)
    {
        if (avatars.TryGetValue(key, out PlayerConnectionPresence existing) &&
            existing == presence)
        {
            avatars.Remove(key);
        }
    }

    /// <summary>
    /// PlayerRef의 플레이어 키를 찾습니다. 호스트 자신은 로컬 키를, 다른 플레이어는 접속 토큰의 키를 씁니다.
    /// 토큰을 읽지 못하면 false를 반환합니다.
    /// </summary>
    public bool TryGetPlayerKey(PlayerRef player, out PlayerKey key)
    {
        if (playerKeys.TryGetValue(player, out key))
        {
            return true;
        }

        if (!TryResolvePlayerKey(player, out key))
        {
            return false;
        }

        playerKeys[player] = key;
        return true;
    }

    /// <summary>
    /// 이 세션이 기억하는 플레이어인지 확인합니다. 매치 중에는 기억하는 플레이어만 다시 들여보냅니다.
    /// 현재 씬에 그 키의 아바타가 남아 있거나, 씬 전환 스냅샷에 그 키의 소지품이 보관돼 있으면 기억하는 플레이어입니다.
    /// </summary>
    public bool IsKnownKey(PlayerKey key)
    {
        if (!key.IsValid || key.IsPlayerRefFallback)
        {
            return false;
        }

        if (avatars.TryGetValue(key, out PlayerConnectionPresence presence) &&
            IsUsable(presence))
        {
            return true;
        }

        return transitionState != null && transitionState.HasPlayerSnapshot(key);
    }

    /// <summary>
    /// 새로 접속한 플레이어의 키로 남아 있는 아바타를 찾아 그 플레이어에게 돌려줍니다.
    /// 같은 키의 이전 연결이 아직 끊기지 않았다면(호스트가 끊김을 늦게 알아챈 경우) 이전 연결을 끊고 새 연결에 넘깁니다.
    /// </summary>
    public bool TryRebind(PlayerRef player, out NetworkObject avatar)
    {
        avatar = null;
        if (runner == null ||
            !runner.IsRunning ||
            !runner.IsServer ||
            !TryGetPlayerKey(player, out PlayerKey key) ||
            key.IsPlayerRefFallback ||
            !avatars.TryGetValue(key, out PlayerConnectionPresence presence) ||
            !IsUsable(presence))
        {
            return false;
        }

        NetworkObject avatarObject = presence.Object;
        PlayerRef previousOwner = avatarObject.InputAuthority;
        try
        {
            if (previousOwner != player &&
                previousOwner != PlayerRef.None &&
                IsActivePlayer(previousOwner))
            {
                // 같은 사람이 새 연결로 들어왔으므로, 아직 남아 있는 이전 연결은 끊습니다.
                // 이전 연결의 PlayerLeft는 아바타 주인이 이미 바뀌어 있어 무시됩니다(TryHoldForReconnect 참고).
                if (runner.GetPlayerObject(previousOwner) == avatarObject)
                {
                    runner.SetPlayerObject(previousOwner, null);
                }

                runner.Disconnect(previousOwner);
            }

            avatarObject.AssignInputAuthority(player);
            runner.SetPlayerObject(player, avatarObject);
            presence.MarkReconnected();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
            return false;
        }

        Debug.Log(
            $"{nameof(PlayerRebindService)}: 플레이어 {key}가 {player}로 다시 접속해 기존 아바타를 돌려줍니다.",
            avatarObject);
        avatar = avatarObject;
        return true;
    }

    /// <summary>
    /// 나간 플레이어의 아바타를 재접속 유예 상태로 바꿉니다.
    /// 아바타에 PlayerConnectionPresence와 키가 없으면 false를 반환하며, 호출한 쪽이 예전처럼 바로 정리합니다.
    /// 아바타가 이미 다른 PlayerRef로 넘어갔다면(새 연결이 먼저 들어온 경우) 아무것도 하지 않고 true를 반환합니다.
    /// </summary>
    public bool TryHoldForReconnect(PlayerRef player, NetworkObject avatar)
    {
        if (runner == null ||
            !runner.IsServer ||
            runner.GameMode == GameMode.Single ||
            avatar == null ||
            !avatar.IsValid ||
            !avatar.TryGetComponent(out PlayerConnectionPresence presence) ||
            !presence.Key.IsValid ||
            presence.Key.IsPlayerRefFallback)
        {
            return false;
        }

        if (avatar.InputAuthority != player)
        {
            return true;
        }

        // 입력 권한을 비워 두면 PlayerRegistryEntry가 등록을 해제해, 출발 조건·관전 대상에서 빠집니다.
        avatar.AssignInputAuthority(PlayerRef.None);
        presence.MarkDisconnected(SessionRules.DisconnectGraceSeconds);
        Debug.Log(
            $"{nameof(PlayerRebindService)}: 플레이어 {presence.Key}({player})의 연결이 끊겨 아바타를 {SessionRules.DisconnectGraceSeconds}초 동안 보존합니다.",
            avatar);
        return true;
    }

    /// <summary>
    /// [호스트 승계] 스냅샷에서 아바타를 모두 되살린 직후 HostMigrationResumer가 부릅니다.
    /// 입력 권한(PlayerRef)은 스냅샷에서 이어지지 않으므로, 새 Host 자신의 키를 가진 아바타는 바로 새 Host에게 돌려주고,
    /// 나머지는 재접속 유예를 시작합니다. 다른 플레이어가 새 Host에 다시 붙으면 PlayerJoined → TryRebind로 자기 아바타를 되찾고,
    /// 떠난 이전 Host처럼 돌아오지 않는 아바타는 유예가 끝나면 정리됩니다.
    /// </summary>
    public void CompleteResume(PlayerRef localPlayer)
    {
        IsResumeCompleted = true;
        if (runner == null || !runner.IsServer)
        {
            return;
        }

        PlayerKey localKey = PlayerIdentity.Local;
        List<PlayerConnectionPresence> resumedAvatars = new(avatars.Values);
        foreach (PlayerConnectionPresence presence in resumedAvatars)
        {
            if (!IsUsable(presence))
            {
                continue;
            }

            NetworkObject avatarObject = presence.Object;
            try
            {
                if (presence.Key == localKey && localPlayer != PlayerRef.None)
                {
                    avatarObject.AssignInputAuthority(localPlayer);
                    runner.SetPlayerObject(localPlayer, avatarObject);
                    presence.MarkReconnected();
                    playerKeys[localPlayer] = localKey;
                    Debug.Log(
                        $"{nameof(PlayerRebindService)}: [호스트 승계] 새 Host 자신의 아바타 {avatarObject.Id}를 {localPlayer}에게 돌려줍니다.",
                        avatarObject);
                    continue;
                }

                avatarObject.AssignInputAuthority(PlayerRef.None);
                presence.MarkDisconnected(SessionRules.DisconnectGraceSeconds);
                Debug.Log(
                    $"{nameof(PlayerRebindService)}: [호스트 승계] 플레이어 {presence.Key}의 아바타 {avatarObject.Id}가 새 Host에 다시 붙기를 기다립니다.",
                    avatarObject);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, avatarObject);
            }
        }

        try
        {
            ResumeCompleted?.Invoke();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    /// <summary>
    /// 연결이 끊긴 채 살아 있는 아바타가 있는지 확인합니다. 그 플레이어가 돌아올 수 있으므로 전멸 판정을 미룹니다.
    /// </summary>
    public bool HasLivingDisconnectedAvatar()
    {
        foreach (PlayerConnectionPresence presence in DisconnectedAvatars)
        {
            if (presence.TryGetComponent(out PlayerStatus status) &&
                status.IsNetworkSpawned &&
                !status.IsDead)
            {
                return true;
            }
        }

        return false;
    }

    private void HandlePlayerJoined(NetworkRunner networkRunner, PlayerRef player)
    {
        if (networkRunner != runner)
        {
            return;
        }

        // PlayerRef 번호가 다시 쓰일 수 있으므로, 접속할 때마다 토큰에서 키를 새로 읽어 덮어씁니다.
        playerKeys.Remove(player);
        TryGetPlayerKey(player, out _);
    }

    private bool TryResolvePlayerKey(PlayerRef player, out PlayerKey key)
    {
        key = default;
        if (runner == null || !runner.IsRunning || player == PlayerRef.None)
        {
            return false;
        }

        if (player == runner.LocalPlayer)
        {
            key = PlayerIdentity.Local;
            return true;
        }

        // 접속 토큰은 호스트에서만 읽을 수 있습니다.
        if (!runner.IsServer)
        {
            return false;
        }

        return SessionConnectionToken.TryParse(
            runner.GetPlayerConnectionToken(player),
            out key,
            out _);
    }

    private bool IsActivePlayer(PlayerRef player)
    {
        foreach (PlayerRef activePlayer in runner.ActivePlayers)
        {
            if (activePlayer == player)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUsable(PlayerConnectionPresence presence)
    {
        return presence != null &&
               presence.Object != null &&
               presence.Object.IsValid;
    }

    private void Unsubscribe()
    {
        if (callbackHub != null)
        {
            callbackHub.PlayerJoined -= HandlePlayerJoined;
        }

        callbackHub = null;
    }
}
