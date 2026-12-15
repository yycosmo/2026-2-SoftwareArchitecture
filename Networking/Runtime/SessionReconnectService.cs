using System;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// [재접속] Client의 연결이 끊겨 세션이 끝나면 같은 세션에 자동으로 다시 참가합니다.
/// 흐름: SessionCoordinator가 끊긴 세션의 재참가 정보를 남김 → 세션 종료 후 메인 메뉴가 뜨는 동안 기다림
/// → 2초·4초·8초 간격으로 최대 3번 다시 참가 → 모두 실패하면 메인 메뉴 안내에서 "다시 참가" 버튼을 기다림.
/// 다시 참가하면 접속 토큰의 플레이어 키로 Host가 보존해 둔 아바타와 소지품을 돌려줍니다.
/// PersistentRoot가 만들고 소유하는 일반 C# 객체입니다.
/// </summary>
public sealed class SessionReconnectService : ISessionReconnectService, IDisposable
{
    // 시도마다 앞서 기다리는 시간(초)입니다. 첫 대기는 메인 메뉴가 뜨고 Host가 끊김을 알아챌 시간을 줍니다.
    private static readonly float[] RetryDelaysSeconds = { 2f, 4f, 8f };

    private readonly ISessionCoordinator session;
    private readonly ISceneFlowService sceneFlow;
    private readonly ILobbyEntryService lobbyEntry;

    private SessionRejoinTicket ticket;

    // 진행 중인 재시도 흐름의 세대입니다. 취소하거나 새 흐름을 시작하면 올려, 이전 흐름의 대기가 끝나도 이어 가지 않게 합니다.
    private int runGeneration;
    private bool isDisposed;

    public SessionReconnectStatus Status { get; private set; } = SessionReconnectStatus.None;
    public int Attempt { get; private set; }
    public int MaxAttempts => RetryDelaysSeconds.Length;

    public event Action<SessionReconnectStatus> StatusChanged;

    internal SessionReconnectService(
        ISessionCoordinator sessionCoordinator,
        ISceneFlowService sceneFlowService,
        ILobbyEntryService lobbyEntryService)
    {
        session = sessionCoordinator ?? throw new ArgumentNullException(nameof(sessionCoordinator));
        sceneFlow = sceneFlowService ?? throw new ArgumentNullException(nameof(sceneFlowService));
        lobbyEntry = lobbyEntryService ?? throw new ArgumentNullException(nameof(lobbyEntryService));
        session.SessionEnded += HandleSessionEnded;
        session.CurrentRuntimeChanged += HandleCurrentRuntimeChanged;
    }

    public void Dispose()
    {
        if (isDisposed)
        {
            return;
        }

        isDisposed = true;
        runGeneration++;
        session.SessionEnded -= HandleSessionEnded;
        session.CurrentRuntimeChanged -= HandleCurrentRuntimeChanged;
    }

    public void RequestManualRejoin()
    {
        if (isDisposed ||
            Status != SessionReconnectStatus.Failed ||
            !ticket.IsValid)
        {
            return;
        }

        RunManualRejoinAsync(++runGeneration);
    }

    public void Dismiss()
    {
        runGeneration++;
        ticket = default;
        Attempt = 0;
        SetStatus(SessionReconnectStatus.None);
    }

    /// <summary>
    /// 세션이 끝날 때마다 불립니다. 연결이 끊겨 끝난 Client 세션만 재참가 정보가 있어 자동 재시도를 시작합니다.
    /// </summary>
    private void HandleSessionEnded()
    {
        if (isDisposed ||
            !session.TryTakeRejoinTicket(out SessionRejoinTicket rejoinTicket))
        {
            return;
        }

        ticket = rejoinTicket;
        RunAutoRetryAsync(++runGeneration);
    }

    /// <summary>
    /// 재시도를 기다리는 동안 사용자가 다른 세션을 시작하면 재참가를 포기합니다.
    /// 재참가 시도 중(Connecting)에 생기는 Runtime은 이 서비스가 만든 것이므로 무시합니다.
    /// </summary>
    private void HandleCurrentRuntimeChanged(ISessionRuntime runtime)
    {
        if (runtime != null &&
            Status != SessionReconnectStatus.None &&
            Status != SessionReconnectStatus.Connecting)
        {
            Dismiss();
        }
    }

    private async void RunAutoRetryAsync(int generation)
    {
        try
        {
            for (int index = 0; index < RetryDelaysSeconds.Length; index++)
            {
                Attempt = index + 1;
                SetStatus(SessionReconnectStatus.Waiting);
                await Task.Delay(TimeSpan.FromSeconds(RetryDelaysSeconds[index]));
                if (generation != runGeneration)
                {
                    return;
                }

                if (await TryRejoinOnceAsync(generation) ||
                    generation != runGeneration)
                {
                    return;
                }
            }

            SetStatus(SessionReconnectStatus.Failed);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            if (generation == runGeneration)
            {
                SetStatus(SessionReconnectStatus.Failed);
            }
        }
    }

    private async void RunManualRejoinAsync(int generation)
    {
        try
        {
            if (!await TryRejoinOnceAsync(generation) &&
                generation == runGeneration)
            {
                SetStatus(SessionReconnectStatus.Failed);
            }
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            if (generation == runGeneration)
            {
                SetStatus(SessionReconnectStatus.Failed);
            }
        }
    }

    /// <summary>
    /// 메인 메뉴 로드와 이전 세션 정리가 끝나기를 기다렸다가 한 번 다시 참가합니다. 성공하면 재참가 정보를 비웁니다.
    /// </summary>
    private async Task<bool> TryRejoinOnceAsync(int generation)
    {
        // 씬 전환 중이거나 다른 세션 작업이 남아 있으면 참가를 시작할 수 없으므로 끝날 때까지 기다립니다.
        while (sceneFlow.IsLoading ||
               session.State != SessionLifecycleState.Idle)
        {
            if (generation != runGeneration)
            {
                return false;
            }

            // 메인 메뉴의 공개 방 목록 조회가 켜져 있으면 끝내야 참가를 시작할 수 있습니다.
            if (session.State == SessionLifecycleState.Browsing)
            {
                await session.StopPublicRoomBrowserAsync();
                continue;
            }

            await Task.Yield();
        }

        if (generation != runGeneration || !ticket.IsValid)
        {
            return false;
        }

        SetStatus(SessionReconnectStatus.Connecting);
        SessionStartResult result = await lobbyEntry.RejoinAsync(ticket);
        if (generation != runGeneration)
        {
            return result.IsSuccess;
        }

        if (result.IsSuccess)
        {
            Debug.Log($"{nameof(SessionReconnectService)}: 세션 '{ticket.SessionName}'에 다시 참가했습니다.");
            ticket = default;
            Attempt = 0;
            SetStatus(SessionReconnectStatus.None);
            return true;
        }

        Debug.LogWarning(
            $"{nameof(SessionReconnectService)}: 세션 '{ticket.SessionName}' 재참가 {Attempt}회차 실패. {result.ErrorMessage} ({result.FailureReason})");
        return false;
    }

    private void SetStatus(SessionReconnectStatus status)
    {
        Status = status;
        try
        {
            StatusChanged?.Invoke(status);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }
}
