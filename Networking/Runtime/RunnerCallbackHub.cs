using System;
using System.Collections.Generic;
using Fusion;
using Fusion.Sockets;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class RunnerCallbackHub : NetworkRunnerCallbacksAdapter
{
    public event Action<NetworkRunner> ConnectedToServer;
    public event Action<NetworkRunner, NetworkInput> InputRequested;
    public event Action<NetworkRunner, PlayerRef> PlayerJoined;
    public event Action<NetworkRunner, PlayerRef> PlayerLeft;
    public event Action<NetworkRunner, ShutdownReason> Shutdown;
    public event Action<NetworkRunner> SceneLoadStarted;
    public event Action<NetworkRunner> SceneLoadCompleted;
    public event Action<NetworkRunner, NetworkRunnerCallbackArgs.ConnectRequest, byte[]> ConnectRequested;
    public event Action<NetworkRunner, IReadOnlyList<SessionInfo>> SessionListUpdated;
    public event Action<NetworkRunner, PlayerRef, ReliableKey, ArraySegment<byte>> ReliableDataReceived;

    /// <summary>
    /// [호스트 승계] Host가 떠나 Photon Cloud가 새 Host를 정했을 때, 남은 모든 피어에서 발생합니다.
    /// 받은 쪽은 지금 Runner를 끄고 토큰으로 새 Runner를 시작해야 합니다(SessionCoordinator가 처리).
    /// </summary>
    public event Action<NetworkRunner, HostMigrationToken> HostMigration;

    public override void OnConnectedToServer(NetworkRunner runner) =>
        ConnectedToServer?.Invoke(runner);

    public override void OnInput(NetworkRunner runner, NetworkInput input) =>
        InputRequested?.Invoke(runner, input);

    public override void OnPlayerJoined(NetworkRunner runner, PlayerRef player) =>
        PlayerJoined?.Invoke(runner, player);

    public override void OnPlayerLeft(NetworkRunner runner, PlayerRef player) =>
        PlayerLeft?.Invoke(runner, player);

    public override void OnShutdown(NetworkRunner runner, ShutdownReason shutdownReason) =>
        Shutdown?.Invoke(runner, shutdownReason);

    public override void OnSceneLoadStart(NetworkRunner runner) =>
        SceneLoadStarted?.Invoke(runner);

    public override void OnSceneLoadDone(NetworkRunner runner) =>
        SceneLoadCompleted?.Invoke(runner);

    public override void OnConnectRequest(
        NetworkRunner runner,
        NetworkRunnerCallbackArgs.ConnectRequest request,
        byte[] token) =>
        ConnectRequested?.Invoke(runner, request, token);

    public override void OnSessionListUpdated(
        NetworkRunner runner,
        List<SessionInfo> sessionList) =>
        SessionListUpdated?.Invoke(runner, sessionList);

    public override void OnHostMigration(
        NetworkRunner runner,
        HostMigrationToken hostMigrationToken) =>
        HostMigration?.Invoke(runner, hostMigrationToken);

    public override void OnReliableDataReceived(
        NetworkRunner runner,
        PlayerRef player,
        ReliableKey key,
        ArraySegment<byte> data) =>
        ReliableDataReceived?.Invoke(runner, player, key, data);
}
