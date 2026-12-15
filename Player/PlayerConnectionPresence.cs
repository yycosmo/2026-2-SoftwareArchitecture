using Fusion;
using UnityEngine;

/// <summary>
/// [재접속 유예] 플레이어 아바타의 주인 키와 접속 끊김 상태를 복제합니다. Player 프리팹에 붙입니다.
/// 연결이 끊기면 호스트(State Authority)가 아바타를 바로 지우지 않고 유예 시간 동안 그 자리에 둡니다.
/// 같은 키로 다시 들어오면 PlayerRebindService가 이 아바타를 새 PlayerRef에 돌려주고,
/// 유예가 끝날 때까지 돌아오지 않으면 소지품을 바닥에 내려놓고 아바타를 지웁니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerConnectionPresence : NetworkBehaviour
{
    /// <summary>
    /// 이 아바타 주인의 플레이어 키입니다. 스폰 직전(onBeforeSpawned)에 한 번 정해집니다.
    /// 호스트 승계 스냅샷에도 실려, 새 호스트가 새 PlayerRef와 아바타를 다시 연결하는 열쇠가 됩니다.
    /// </summary>
    [Networked] public PlayerKey Key { get; private set; }

    /// <summary>
    /// 주인의 연결이 끊겨 재접속을 기다리는 중인지 여부입니다.
    /// </summary>
    [Networked] public NetworkBool IsDisconnected { get; private set; }

    // 끊긴 아바타를 보존할 남은 시간입니다. 만료되면 호스트가 아바타를 정리합니다.
    [Networked] private TickTimer DisconnectGrace { get; set; }

    private PlayerRebindService rebindService;
    private PlayerKey registeredKey;

    /// <summary>
    /// 유예가 남아 있는 동안 남은 초입니다. 끊긴 상태가 아니면 0입니다.
    /// </summary>
    public float RemainingGraceSeconds =>
        IsDisconnected && Runner != null
            ? DisconnectGrace.RemainingTime(Runner) ?? 0f
            : 0f;

    /// <summary>
    /// 스폰 직전에 주인의 키를 기록합니다. 키를 이미 정했으면 바꾸지 않습니다.
    /// </summary>
    public void AssignKey(PlayerKey key)
    {
        if (!Key.IsValid && key.IsValid)
        {
            Key = key;
        }
    }

    public override void Spawned()
    {
        // 키로 아바타를 찾는 일은 접속을 받는 호스트만 하므로 호스트에서만 등록합니다.
        if (!HasStateAuthority || !Key.IsValid)
        {
            return;
        }

        rebindService = Runner.GetComponent<PlayerRebindService>();
        if (rebindService != null)
        {
            registeredKey = Key;
            rebindService.RegisterAvatar(registeredKey, this);
        }
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        rebindService?.UnregisterAvatar(registeredKey, this);
        rebindService = null;
        registeredKey = default;
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority ||
            !IsDisconnected ||
            !DisconnectGrace.Expired(Runner))
        {
            return;
        }

        // 유예 안에 돌아오지 않았으므로, 예전에 나가자마자 하던 것처럼 소지품을 내려놓고 아바타를 지웁니다.
        IsDisconnected = false;
        DisconnectGrace = TickTimer.None;
        Debug.Log(
            $"{nameof(PlayerConnectionPresence)}: 플레이어 {Key}가 유예 시간 안에 돌아오지 않아 아바타를 정리합니다.",
            this);
        PlayerDepartureCleanup.DropCarriedItemsAndDespawn(Runner, Object);
    }

    /// <summary>
    /// 호스트가 주인의 연결 끊김을 기록하고 유예 시간을 시작합니다.
    /// </summary>
    internal void MarkDisconnected(float graceSeconds)
    {
        IsDisconnected = true;
        DisconnectGrace = TickTimer.CreateFromSeconds(Runner, graceSeconds);
    }

    /// <summary>
    /// 주인이 같은 키로 돌아와 아바타를 되찾았을 때 끊김 상태를 지웁니다.
    /// </summary>
    internal void MarkReconnected()
    {
        IsDisconnected = false;
        DisconnectGrace = TickTimer.None;
    }
}
