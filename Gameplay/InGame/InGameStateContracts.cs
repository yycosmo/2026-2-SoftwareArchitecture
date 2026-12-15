using System;

public enum InGameMatchResult : byte
{
    None,
    Cleared,
    AllPlayersDead
}

public readonly struct MatchSnapshot
{
    public MatchSnapshot(
        InGameMatchResult result,
        bool isLobbyReturnDue,
        float lobbyReturnSecondsRemaining,
        int lobbyReturnTick)
    {
        Result = result;
        IsLobbyReturnDue = isLobbyReturnDue;
        LobbyReturnSecondsRemaining = lobbyReturnSecondsRemaining;
        LobbyReturnTick = lobbyReturnTick;
    }

    public InGameMatchResult Result { get; }
    public bool IsLobbyReturnDue { get; }
    public float LobbyReturnSecondsRemaining { get; }
    public int LobbyReturnTick { get; }
}

public interface IInGameMatchState
{
    MatchSnapshot Snapshot { get; }
    event Action<MatchSnapshot> SnapshotChanged;
}

public interface IInGameMatchCommands
{
    bool TryEndMatch(InGameMatchResult result);
}

public enum InGameTimePhase : byte
{
    Day,
    Dusk,
    Night
}

public readonly struct ClockSnapshot
{
    public ClockSnapshot(
        float elapsedSeconds,
        bool isRunning,
        InGameTimePhase phase,
        float dayNightProgress,
        float duskProgress,
        float nightProgress,
        float dangerMultiplier,
        string formattedTime)
    {
        ElapsedSeconds = elapsedSeconds;
        IsRunning = isRunning;
        Phase = phase;
        DayNightProgress = dayNightProgress;
        DuskProgress = duskProgress;
        NightProgress = nightProgress;
        DangerMultiplier = dangerMultiplier;
        FormattedTime = formattedTime ?? string.Empty;
    }

    public float ElapsedSeconds { get; }
    public bool IsRunning { get; }
    public InGameTimePhase Phase { get; }
    public float DayNightProgress { get; }
    public float DuskProgress { get; }
    public float NightProgress { get; }
    public float DangerMultiplier { get; }
    public string FormattedTime { get; }
}

public interface IInGameClockSource
{
    ClockSnapshot Snapshot { get; }
    event Action<ClockSnapshot> SnapshotChanged;
}

public interface IInGameClockCommands
{
    bool TrySetElapsedSeconds(float seconds);
}
