using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// Fusion 세션에 참가한 플레이어를 참가 순서대로 관리하고 변경 이벤트를 제공합니다.
/// </summary>
public sealed class LobbyPlayerRoster : MonoBehaviour
{
    private readonly List<PlayerRef> players = new();
    private NetworkRunner runner;
    private ISessionCoordinator sessionService;
    private RunnerCallbackHub callbackHub;
    // [재접속] 매치 중 접속 요청이 이 세션이 기억하는 플레이어인지 확인할 때 씁니다.
    private PlayerRebindService rebindService;
    // 공개 방 비밀번호 해시입니다. null이면 비밀번호 없이 받습니다.
    private byte[] requiredPasswordHash;

    public IReadOnlyList<PlayerRef> Players => players;

    public void Initialize(
        NetworkRunner networkRunner,
        ISessionCoordinator ownerSessionService,
        RunnerCallbackHub callbacks,
        PlayerRebindService playerRebindService,
        byte[] passwordHash = null)
    {
        Unsubscribe();
        runner = networkRunner;
        sessionService = ownerSessionService;
        callbackHub = callbacks;
        rebindService = playerRebindService;
        requiredPasswordHash = passwordHash != null
            ? (byte[])passwordHash.Clone()
            : null;
        players.Clear();

        if (runner == null || callbackHub == null)
        {
            return;
        }

        callbackHub.PlayerJoined += HandlePlayerJoined;
        callbackHub.PlayerLeft += HandlePlayerLeft;
        callbackHub.Shutdown += HandleShutdown;
        callbackHub.ConnectRequested += HandleConnectRequest;
        foreach (PlayerRef activePlayer in runner.ActivePlayers)
        {
            HandlePlayerJoined(runner, activePlayer);
        }
    }

    private void OnDestroy() => Unsubscribe();

    private void HandlePlayerJoined(NetworkRunner networkRunner, PlayerRef player)
    {
        if (networkRunner != runner || players.Contains(player))
        {
            return;
        }

        players.Add(player);
        players.Sort((left, right) => left.RawEncoded.CompareTo(right.RawEncoded));
    }

    private void HandlePlayerLeft(NetworkRunner networkRunner, PlayerRef player)
    {
        if (networkRunner == runner)
        {
            players.Remove(player);
        }
    }

    private void HandleShutdown(NetworkRunner networkRunner, ShutdownReason reason)
    {
        if (networkRunner != runner)
        {
            return;
        }

        players.Clear();
    }

    private void HandleConnectRequest(
        NetworkRunner networkRunner,
        NetworkRunnerCallbackArgs.ConnectRequest request,
        byte[] token)
    {
        if (networkRunner != runner)
        {
            return;
        }

        // 접속 토큰에는 플레이어 키와 (공개 방이면) 비밀번호 해시가 들어 있습니다. 형식이 다르면 이전 버전 클라이언트이므로 거절합니다.
        if (!SessionConnectionToken.TryParse(
                token,
                out PlayerKey playerKey,
                out byte[] passwordHash))
        {
            request.Refuse();
            return;
        }

        if (requiredPasswordHash != null &&
            !ArePasswordHashesEqual(requiredPasswordHash, passwordHash))
        {
            request.Refuse();
            return;
        }

        // 매치 중에는 새 플레이어를 받지 않습니다.
        // [재접속] 다만 이 세션에서 연결이 끊겨 아바타나 소지품이 보존된 플레이어는 같은 키로 돌아오면 받아 줍니다.
        if (sessionService != null &&
            sessionService.IsMatchInProgress &&
            (rebindService == null || !rebindService.IsKnownKey(playerKey)))
        {
            request.Refuse();
            return;
        }

        request.Accept();
    }

    private void Unsubscribe()
    {
        if (callbackHub != null)
        {
            callbackHub.PlayerJoined -= HandlePlayerJoined;
            callbackHub.PlayerLeft -= HandlePlayerLeft;
            callbackHub.Shutdown -= HandleShutdown;
            callbackHub.ConnectRequested -= HandleConnectRequest;
        }

        callbackHub = null;
        runner = null;
        sessionService = null;
        rebindService = null;
    }

    private static bool ArePasswordHashesEqual(byte[] expected, byte[] actual)
    {
        if (actual == null || expected.Length != actual.Length)
        {
            return false;
        }

        int difference = 0;
        for (int index = 0; index < expected.Length; index++)
        {
            difference |= expected[index] ^ actual[index];
        }

        return difference == 0;
    }
}
