using System;
using Fusion;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

/// <summary>
/// 모든 참가자가 공유할 인게임 시간을 State Authority에서 진행하고 복제합니다.
/// </summary>
[MovedFrom(true, sourceClassName: "InGameTimeManager")]
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class InGameClockState : NetworkBehaviour,
    IInGameClockSource,
    IInGameClockCommands
{
    private const float HoursPerDay = 24f;
    private const int MinutesPerDay = 24 * 60;

    [Header("Settings")]
    [Tooltip("인게임 시간 진행과 표시 시각, 위험도 규칙을 정의한 설정입니다.")]
    [SerializeField] private InGameClockSettings settings;

    [Header("Debug")]
    [Tooltip("State Authority의 Play Mode에서만 복제 시간을 변경할 진행도입니다.")]
    [Range(0f, 1f)]
    [SerializeField] private float inspectorTimeProgress;

    [Networked] public float ElapsedSeconds { get; private set; }
    [Networked] public NetworkBool IsRunning { get; private set; }

    private float previousInspectorTimeProgress;
    private ClockSnapshot publishedSnapshot;
    private bool hasPublishedSnapshot;

    public bool HasRequiredReferences => settings != null;
    public ClockSnapshot Snapshot =>
        StateBufferIsValid && HasRequiredReferences
            ? CreateSnapshot()
            : default;
    public event Action<ClockSnapshot> SnapshotChanged;

    /// <summary>
    /// 밤 진행도입니다. 낮·황혼엔 0이고, 밤이 시작된 뒤 위험도가 최대가 될 때 1입니다.
    /// Snapshot과 달리 시각 문자열을 만들지 않아 몬스터가 매 틱 읽어도 됩니다.
    /// </summary>
    public float NightProgress =>
        StateBufferIsValid && HasRequiredReferences
            ? CalculateNightDangerProgress(Mathf.Max(0f, ElapsedSeconds))
            : 0f;

    public override void Spawned()
    {
        if (!HasRequiredReferences)
        {
            Debug.LogError(
                $"{nameof(InGameClockState)}: 인게임 시계 설정이 연결되지 않았습니다.",
                this);
            return;
        }

        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            ElapsedSeconds = 0f;
            IsRunning = settings.PlayOnStart;
        }

        SyncInspectorProgress();
        PublishSnapshot(true);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        hasPublishedSnapshot = false;
        publishedSnapshot = default;
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasRequiredReferences || !HasStateAuthority)
        {
            return;
        }

        if (TryApplyInspectorProgress())
        {
            return;
        }

        if (IsRunning)
        {
            ElapsedSeconds = Mathf.Max(
                0f,
                ElapsedSeconds + Runner.DeltaTime);
            SyncInspectorProgress();
        }
    }

    public override void Render()
    {
        if (!HasRequiredReferences)
        {
            return;
        }

        if (!HasStateAuthority)
        {
            SyncInspectorProgress();
        }

        PublishSnapshot(false);
    }

    public bool TrySetElapsedSeconds(float seconds)
    {
        if (!HasRequiredReferences || !HasStateAuthority)
        {
            return false;
        }

        ElapsedSeconds = Mathf.Max(0f, seconds);
        SyncInspectorProgress();
        return true;
    }

    private ClockSnapshot CreateSnapshot()
    {
        float elapsedSeconds = Mathf.Max(0f, ElapsedSeconds);
        float dayNightProgress = CalculateDayNightProgress(elapsedSeconds);
        float duskProgress = CalculateDuskProgress(elapsedSeconds);
        InGameTimePhase phase = CalculatePhase(elapsedSeconds);
        float dangerProgress = CalculateNightDangerProgress(elapsedSeconds);
        AnimationCurve dangerCurve = settings.DangerCurve;
        float dangerMultiplier = dangerCurve == null
            ? 1f
            : dangerCurve.Evaluate(dangerProgress);
        float inGameHour = CalculateInGameHour(
            elapsedSeconds,
            phase,
            dayNightProgress);

        int totalMinutes =
            Mathf.FloorToInt(inGameHour * 60f) % MinutesPerDay;
        string formattedTime = string.Format(
            "{0:00}:{1:00}",
            totalMinutes / 60,
            totalMinutes % 60);

        return new ClockSnapshot(
            elapsedSeconds,
            IsRunning,
            phase,
            dayNightProgress,
            duskProgress,
            dangerProgress,
            dangerMultiplier,
            formattedTime);
    }

    private InGameTimePhase CalculatePhase(float elapsedSeconds)
    {
        if (elapsedSeconds < settings.DayDurationSeconds)
        {
            return InGameTimePhase.Day;
        }

        if (elapsedSeconds < SecondsUntilNightStart)
        {
            return InGameTimePhase.Dusk;
        }

        return InGameTimePhase.Night;
    }

    private float CalculateDayNightProgress(float elapsedSeconds)
    {
        float duration = SecondsUntilNightStart;
        return duration <= 0f
            ? 1f
            : Mathf.Clamp01(elapsedSeconds / duration);
    }

    private float CalculateDuskProgress(float elapsedSeconds)
    {
        if (elapsedSeconds < settings.DayDurationSeconds)
        {
            return 0f;
        }

        if (settings.DuskDurationSeconds <= 0f ||
            elapsedSeconds >= SecondsUntilNightStart)
        {
            return 1f;
        }

        return Mathf.Clamp01(
            (elapsedSeconds - settings.DayDurationSeconds) /
            settings.DuskDurationSeconds);
    }

    private float CalculateNightDangerProgress(float elapsedSeconds)
    {
        float nightElapsedSeconds = Mathf.Max(
            0f,
            elapsedSeconds - SecondsUntilNightStart);
        return settings.NightEscalationDurationSeconds <= 0f
            ? (nightElapsedSeconds > 0f ? 1f : 0f)
            : Mathf.Clamp01(
                nightElapsedSeconds /
                settings.NightEscalationDurationSeconds);
    }

    private float CalculateInGameHour(
        float elapsedSeconds,
        InGameTimePhase phase,
        float dayNightProgress)
    {
        float hourDeltaUntilNight = Mathf.Repeat(
            settings.NightStartHour - settings.DayStartHour,
            HoursPerDay);
        float secondsUntilNight = SecondsUntilNightStart;
        float hoursPerSecond = secondsUntilNight <= 0f
            ? 0f
            : hourDeltaUntilNight / secondsUntilNight;
        float nightElapsedSeconds = Mathf.Max(
            0f,
            elapsedSeconds - secondsUntilNight);
        float elapsedGameHours = phase == InGameTimePhase.Night
            ? hourDeltaUntilNight + nightElapsedSeconds * hoursPerSecond
            : hourDeltaUntilNight * dayNightProgress;

        return Mathf.Repeat(
            settings.DayStartHour + elapsedGameHours,
            HoursPerDay);
    }

    private float SecondsUntilNightStart =>
        settings.DayDurationSeconds + settings.DuskDurationSeconds;

    private float SecondsUntilMaxDanger =>
        SecondsUntilNightStart +
        settings.NightEscalationDurationSeconds;

    private bool TryApplyInspectorProgress()
    {
        float progress = Mathf.Clamp01(inspectorTimeProgress);
        inspectorTimeProgress = progress;
        if (Mathf.Approximately(progress, previousInspectorTimeProgress))
        {
            return false;
        }

        float duration = SecondsUntilMaxDanger;
        ElapsedSeconds = duration <= 0f ? 0f : duration * progress;
        previousInspectorTimeProgress = progress;
        return true;
    }

    private void SyncInspectorProgress()
    {
        float duration = SecondsUntilMaxDanger;
        inspectorTimeProgress = duration <= 0f
            ? 0f
            : Mathf.Clamp01(ElapsedSeconds / duration);
        previousInspectorTimeProgress = inspectorTimeProgress;
    }

    private void PublishSnapshot(bool force)
    {
        ClockSnapshot snapshot = CreateSnapshot();
        if (!force &&
            hasPublishedSnapshot &&
            Mathf.Approximately(
                publishedSnapshot.ElapsedSeconds,
                snapshot.ElapsedSeconds) &&
            publishedSnapshot.IsRunning == snapshot.IsRunning &&
            publishedSnapshot.Phase == snapshot.Phase)
        {
            return;
        }

        publishedSnapshot = snapshot;
        hasPublishedSnapshot = true;
        SnapshotChanged?.Invoke(snapshot);
    }

    private void OnValidate()
    {
        inspectorTimeProgress = Mathf.Clamp01(inspectorTimeProgress);
    }
}
