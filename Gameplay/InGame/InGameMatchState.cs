using System;
using Fusion;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

/// <summary>
/// 인게임 결과와 로비 복귀 시점을 State Authority에서 확정하고 복제합니다.
/// </summary>
[MovedFrom(true, sourceClassName: "InGameMatchEndSystem")]
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class InGameMatchState : NetworkBehaviour,
    IInGameMatchState,
    IInGameMatchCommands
{
    [Header("매치 종료 대기 시간")]
    [Tooltip("탈출 성공 후 로비로 복귀하기까지의 시간(초)입니다.")]
    [SerializeField] private float clearLobbyDelaySeconds = 2f;

    [Tooltip("전멸 화면을 유지한 뒤 로비로 복귀하기까지의 시간(초)입니다.")]
    [SerializeField] private float allPlayersDeadLobbyDelaySeconds = 4f;

    [Networked] public InGameMatchResult CurrentResult { get; private set; }
    [Networked] public TickTimer LobbyReturnTimer { get; private set; }

    private MatchSnapshot publishedSnapshot;
    private bool hasPublishedSnapshot;

    public MatchSnapshot Snapshot => StateBufferIsValid
        ? CreateSnapshot()
        : default;
    public bool IsLobbyReturnDue =>
        // Client는 이 오브젝트를 시뮬레이션하지 않지만, 복제된 타이머로 Host와 같은 복귀 시점을 알아야 화면을 먼저 덮을 수 있습니다.
        Object != null &&
        Object.IsValid &&
        CurrentResult != InGameMatchResult.None &&
        LobbyReturnTimer.Expired(Runner);

    public event Action<MatchSnapshot> SnapshotChanged;

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            CurrentResult = InGameMatchResult.None;
            LobbyReturnTimer = TickTimer.None;
        }

        PublishSnapshot(true);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        hasPublishedSnapshot = false;
        publishedSnapshot = default;
    }

    public override void FixedUpdateNetwork()
    {
        if (HasStateAuthority && CurrentResult == InGameMatchResult.None)
        {
            TryEndWhenAllPlayersDead();
        }
    }

    public override void Render()
    {
        PublishSnapshot(false);
    }

    public bool TryEndMatch(InGameMatchResult result)
    {
        if (!HasStateAuthority ||
            result == InGameMatchResult.None ||
            CurrentResult != InGameMatchResult.None)
        {
            return false;
        }

        CurrentResult = result;
        float delaySeconds = result == InGameMatchResult.Cleared
            ? clearLobbyDelaySeconds
            : allPlayersDeadLobbyDelaySeconds;
        LobbyReturnTimer = TickTimer.CreateFromSeconds(
            Runner,
            Mathf.Max(0f, delaySeconds));

        Debug.Log(
            $"{nameof(InGameMatchState)}: 매치 결과가 {result}(으)로 확정되었습니다.",
            this);
        return true;
    }

    private void TryEndWhenAllPlayersDead()
    {
        if (Runner == null || !Runner.IsRunning)
        {
            return;
        }

        int activePlayerCount = 0;
        foreach (PlayerRef player in Runner.ActivePlayers)
        {
            activePlayerCount++;
            NetworkObject playerObject = Runner.GetPlayerObject(player);
            if (playerObject == null ||
                !playerObject.TryGetComponent(out PlayerStatus status) ||
                !status.IsNetworkSpawned ||
                !status.IsDead)
            {
                return;
            }
        }

        // [재접속 유예] 연결이 끊긴 채 살아 있는 아바타가 있으면 그 플레이어가 돌아올 수 있으므로 전멸로 보지 않습니다.
        // 유예가 끝나 아바타가 정리되면 다음 확인에서 전멸로 끝납니다.
        PlayerRebindService rebindService = Runner.GetComponent<PlayerRebindService>();
        if (rebindService != null && rebindService.HasLivingDisconnectedAvatar())
        {
            return;
        }

        if (activePlayerCount >= SessionRules.MinimumPlayerCount)
        {
            TryEndMatch(InGameMatchResult.AllPlayersDead);
        }
    }

    private MatchSnapshot CreateSnapshot()
    {
        float remainingSeconds = 0f;
        if (Runner != null && CurrentResult != InGameMatchResult.None)
        {
            remainingSeconds = Mathf.Max(
                0f,
                LobbyReturnTimer.RemainingTime(Runner) ?? 0f);
        }

        return new MatchSnapshot(
            CurrentResult,
            IsLobbyReturnDue,
            remainingSeconds,
            LobbyReturnTimer.TargetTick ?? -1);
    }

    private void PublishSnapshot(bool force)
    {
        MatchSnapshot snapshot = CreateSnapshot();
        if (!force &&
            hasPublishedSnapshot &&
            publishedSnapshot.Result == snapshot.Result &&
            publishedSnapshot.IsLobbyReturnDue == snapshot.IsLobbyReturnDue &&
            publishedSnapshot.LobbyReturnTick == snapshot.LobbyReturnTick &&
            Mathf.Approximately(
                publishedSnapshot.LobbyReturnSecondsRemaining,
                snapshot.LobbyReturnSecondsRemaining))
        {
            return;
        }

        publishedSnapshot = snapshot;
        hasPublishedSnapshot = true;
        SnapshotChanged?.Invoke(snapshot);
    }

    private void OnValidate()
    {
        clearLobbyDelaySeconds = Mathf.Max(0f, clearLobbyDelaySeconds);
        allPlayersDeadLobbyDelaySeconds = Mathf.Max(
            0f,
            allPlayersDeadLobbyDelaySeconds);
    }
}
