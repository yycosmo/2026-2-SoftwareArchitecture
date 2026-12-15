using System;
using Fusion;
using UnityEngine;

/// <summary>
/// 복제된 매치 종료 시점에 Scene Authority의 로비 전환을 실행합니다.
/// 나머지 피어는 같은 시점에 화면을 먼저 덮어, Host의 로드로 플레이어가 지워지는 장면이 보이지 않게 합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class InGameFlowCoordinator : MonoBehaviour
{
    private IInGameMatchState matchState;
    private ISessionCoordinator sessionService;
    private ISceneFlowService sceneFlowService;
    private ISessionRuntime runtime;
    private bool isReturningToLobby;

    public void Bind(
        IInGameMatchState state,
        ISessionCoordinator session,
        ISceneFlowService sceneFlow,
        ISessionRuntime activeRuntime)
    {
        Unbind();
        matchState = state;
        sessionService = session;
        sceneFlowService = sceneFlow;
        runtime = activeRuntime;
    }

    public void Unbind()
    {
        matchState = null;
        sessionService = null;
        sceneFlowService = null;
        runtime = null;
        isReturningToLobby = false;
    }

    private void OnDisable()
    {
        Unbind();
    }

    private void Update()
    {
        if (isReturningToLobby ||
            matchState == null ||
            !matchState.Snapshot.IsLobbyReturnDue)
        {
            return;
        }

        NetworkRunner runner = runtime?.Runner;
        if (runner == null ||
            !runner.IsRunning ||
            sessionService?.CurrentRuntime != runtime)
        {
            return;
        }

        if (!runner.IsSceneAuthority)
        {
            isReturningToLobby = true;
            sceneFlowService.FadeOutForHostSceneLoad();
            return;
        }

        ReturnToLobbyAsync();
    }

    private async void ReturnToLobbyAsync()
    {
        isReturningToLobby = true;
        try
        {
            bool didLoadLobby =
                await sceneFlowService.LoadNetworkLobbyWhenReadyAsync();
            if (!didLoadLobby && this != null)
            {
                Debug.LogError(
                    $"{nameof(InGameFlowCoordinator)}: 네트워크 로비 복귀 요청이 거부되었습니다.",
                    this);
                if (sessionService != null)
                {
                    await sessionService.LeaveSessionAsync();
                }
            }
        }
        catch (Exception exception)
        {
            if (this != null)
            {
                Debug.LogException(exception, this);
                if (sessionService != null)
                {
                    await sessionService.LeaveSessionAsync();
                }
            }
        }
    }
}
