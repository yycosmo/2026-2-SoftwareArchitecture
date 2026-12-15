using System;
using Fusion;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class SessionRunnerContext : MonoBehaviour
{
    private bool wasLobbySessionReady;

    public RunnerCallbackHub Callbacks { get; private set; }
    public IPlayerRegistry Players { get; private set; }
    public LobbySessionRuntime LobbySession { get; private set; }

    public event Action<LobbySessionRuntime> LobbySessionChanged;

    public void Initialize(RunnerCallbackHub callbacks, IPlayerRegistry players)
    {
        Callbacks = callbacks;
        Players = players;
    }

    public void RegisterLobbySession(LobbySessionRuntime runtime)
    {
        if (runtime.State == null || runtime.Commands == null)
        {
            return;
        }

        UnsubscribeLobbyState();
        LobbySession = runtime;
        wasLobbySessionReady = LobbySession.IsReady;
        LobbySession.State.StateChanged += HandleLobbyStateChanged;
        LobbySessionChanged?.Invoke(LobbySession);
    }

    public void UnregisterLobbySession(ILobbySessionCommands commands)
    {
        if (LobbySession.Commands != commands)
        {
            return;
        }

        UnsubscribeLobbyState();
        LobbySession = default;
        wasLobbySessionReady = false;
        LobbySessionChanged?.Invoke(LobbySession);
    }

    private void OnDestroy()
    {
        UnsubscribeLobbyState();
        LobbySession = default;
    }

    private void HandleLobbyStateChanged()
    {
        bool isReady = LobbySession.IsReady;
        if (wasLobbySessionReady == isReady)
        {
            return;
        }

        wasLobbySessionReady = isReady;
        LobbySessionChanged?.Invoke(LobbySession);
    }

    private void UnsubscribeLobbyState()
    {
        if (LobbySession.State != null)
        {
            LobbySession.State.StateChanged -= HandleLobbyStateChanged;
        }
    }
}
