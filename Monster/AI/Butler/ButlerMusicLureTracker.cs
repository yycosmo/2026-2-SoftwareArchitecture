using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// [오르골 유인] ButlerMonsterAI가 작동 중인 오르골 소리를 듣고 따라가는 데 필요한 판단을 담당합니다.
/// 들리는 오르골 찾기, 따라가는 오르골과 마지막 추적 위치, 추적 위치 갱신 주기,
/// 다시 반응하지 않을 오르골을 관리합니다. 상태 전이와 시야 규칙은 ButlerMonsterAI가 처리합니다.
/// 호스트(State Authority)에서만 쓰는 일반 C# 클래스로, ButlerMonsterAI가 인스턴스를 만들어 위임합니다.
/// </summary>
public sealed class ButlerMusicLureTracker
{
    private readonly MonsterMotor motor;
    private readonly float hearingRange;
    private readonly float hearingCheckInterval;
    private readonly float destinationRefreshInterval;
    private readonly float navMeshSampleDistance;
    private readonly float arrivalDistance;
    private readonly float arrivalWaitDuration;
    private readonly float lookAroundDuration;

    // 들고 있던 플레이어를 던졌거나 찾으러 갔다가 손이 닿지 않은 오르골과 그때의 작동 시작 틱입니다. 다시 켜기 전까지 반응하지 않습니다.
    private readonly Dictionary<MusicBoxItem, int> ignoredPlays = new();
    private readonly List<MusicBoxItem> staleEntries = new();
    // 들리는 오르골을 가까운 순서로 담아, 가까운 것부터 하나씩만 경로를 계산합니다.
    private readonly List<(MusicBoxItem musicBox, float sqrDistance)> audibleMusicBoxes = new();

    private MusicBoxItem target;
    private Vector3 destination;
    private bool isFollowingSound;
    private bool hasArrived;
    private TickTimer hearingCheckTimer;
    private TickTimer refreshTimer;
    private TickTimer arrivalTimer;
    private TickTimer lookAroundTimer;

    public ButlerMusicLureTracker(
        MonsterMotor motor,
        float hearingRange,
        float hearingCheckInterval,
        float destinationRefreshInterval,
        float navMeshSampleDistance,
        float arrivalDistance,
        float arrivalWaitDuration,
        float lookAroundDuration)
    {
        this.motor = motor;
        this.hearingRange = hearingRange;
        this.hearingCheckInterval = hearingCheckInterval;
        this.destinationRefreshInterval = destinationRefreshInterval;
        this.navMeshSampleDistance = navMeshSampleDistance;
        this.arrivalDistance = arrivalDistance;
        this.arrivalWaitDuration = arrivalWaitDuration;
        this.lookAroundDuration = lookAroundDuration;
    }

    /// <summary>
    /// 따라가는 오르골입니다. 없어졌으면 null입니다.
    /// </summary>
    public MusicBoxItem Target => target;

    /// <summary>
    /// 현재 추적 위치(NavMesh 위)입니다. 소리가 멈추면 마지막 추적 위치로 남습니다.
    /// </summary>
    public Vector3 Destination => destination;

    /// <summary>
    /// 아직 소리가 들려 추적 위치를 갱신하는 중인지 나타냅니다.
    /// </summary>
    public bool IsFollowingSound => isFollowingSound;

    public bool HasArrived => hasArrived;

    public float ArrivalDistance => arrivalDistance;

    /// <summary>
    /// 들리는 범위(직선거리) 안의 작동 중인 오르골 중 찾으러 갈 수 있는 가장 가까운 것을 찾습니다. 확인 주기마다 한 번만 검사합니다.
    /// 경로 계산은 비싸므로 가까운 오르골부터 하나씩 해 보고 처음 성공한 것을 씁니다.
    /// </summary>
    public bool TryFindAudibleMusicBox(
        NetworkRunner runner,
        Vector3 listenerPosition,
        out MusicBoxItem musicBox,
        out Vector3 navigationDestination)
    {
        musicBox = null;
        navigationDestination = default;
        if (!hearingCheckTimer.ExpiredOrNotRunning(runner))
        {
            return false;
        }

        hearingCheckTimer = TickTimer.CreateFromSeconds(runner, hearingCheckInterval);
        PurgeDespawnedEntries();

        audibleMusicBoxes.Clear();
        IReadOnlyList<MusicBoxItem> musicBoxes = MusicBoxItem.SpawnedMusicBoxes;
        for (int i = 0; i < musicBoxes.Count; i++)
        {
            if (IsAudible(musicBoxes[i], listenerPosition, out float sqrDistance))
            {
                audibleMusicBoxes.Add((musicBoxes[i], sqrDistance));
            }
        }

        audibleMusicBoxes.Sort((a, b) => a.sqrDistance.CompareTo(b.sqrDistance));
        foreach ((MusicBoxItem candidate, _) in audibleMusicBoxes)
        {
            if (TryGetNavigationDestination(candidate, out navigationDestination))
            {
                musicBox = candidate;
                return true;
            }
        }

        navigationDestination = default;
        return false;
    }

    public void Begin(
        NetworkRunner runner,
        MusicBoxItem musicBox,
        Vector3 initialDestination)
    {
        target = musicBox;
        destination = initialDestination;
        isFollowingSound = true;
        hasArrived = false;
        arrivalTimer = TickTimer.None;
        refreshTimer = TickTimer.CreateFromSeconds(runner, destinationRefreshInterval);
    }

    /// <summary>
    /// 소리를 따라가는 동안 주기적으로 추적 위치를 소리 위치로 갱신합니다.
    /// 소리가 멈추거나 들리는 범위를 벗어나거나 갈 수 없게 되면 갱신을 멈추고 마지막 추적 위치를 유지합니다.
    /// </summary>
    public void TickDestination(NetworkRunner runner, Vector3 listenerPosition)
    {
        if (!isFollowingSound)
        {
            return;
        }

        if (!IsAudible(target, listenerPosition, out _))
        {
            isFollowingSound = false;
            return;
        }

        if (!refreshTimer.ExpiredOrNotRunning(runner))
        {
            return;
        }

        refreshTimer = TickTimer.CreateFromSeconds(runner, destinationRefreshInterval);
        if (!TryGetNavigationDestination(target, out Vector3 nextDestination))
        {
            isFollowingSound = false;
            return;
        }

        // 소리 위치가 거의 그대로면 경로를 다시 계산하지 않습니다.
        if ((nextDestination - destination).sqrMagnitude <= arrivalDistance * arrivalDistance ||
            !motor.TrySetDestination(nextDestination))
        {
            return;
        }

        destination = nextDestination;
        hasArrived = false;
        arrivalTimer = TickTimer.None;
    }

    public void MarkArrived(NetworkRunner runner)
    {
        hasArrived = true;
        arrivalTimer = TickTimer.CreateFromSeconds(runner, arrivalWaitDuration);
    }

    public bool IsArrivalWaitFinished(NetworkRunner runner)
    {
        return hasArrived && arrivalTimer.ExpiredOrNotRunning(runner);
    }

    /// <summary>
    /// 소리가 끊긴 탐색 지점에서 둘러보기를 시작합니다. 따라가던 오르골은 놓습니다.
    /// </summary>
    public void BeginLookAround(NetworkRunner runner)
    {
        ClearTarget();
        lookAroundTimer = TickTimer.CreateFromSeconds(runner, lookAroundDuration);
    }

    public bool IsLookAroundFinished(NetworkRunner runner)
    {
        return lookAroundTimer.ExpiredOrNotRunning(runner);
    }

    /// <summary>
    /// 이 플레이어가 가진 작동 중인 오르골의 이번 작동을 무시합니다. 다시 켜면 다시 반응합니다.
    /// </summary>
    public void IgnoreCurrentPlays(NetworkObject holder)
    {
        if (holder == null)
        {
            return;
        }

        IReadOnlyList<MusicBoxItem> musicBoxes = MusicBoxItem.SpawnedMusicBoxes;
        for (int i = 0; i < musicBoxes.Count; i++)
        {
            MusicBoxItem musicBox = musicBoxes[i];
            if (musicBox != null &&
                musicBox.IsPlaying &&
                musicBox.TryGetHolder(out NetworkObject musicBoxHolder) &&
                musicBoxHolder == holder)
            {
                ignoredPlays[musicBox] = musicBox.PlayStartTick;
            }
        }
    }

    /// <summary>
    /// 찾으러 갔다가 손이 닿지 않은 오르골의 이번 작동을 무시합니다. 다시 켜면 다시 반응합니다.
    /// </summary>
    public void IgnoreCurrentPlay(MusicBoxItem musicBox)
    {
        if (musicBox != null && musicBox.IsPlaying)
        {
            ignoredPlays[musicBox] = musicBox.PlayStartTick;
        }
    }

    public void ClearTarget()
    {
        target = null;
        destination = default;
        isFollowingSound = false;
        hasArrived = false;
        refreshTimer = TickTimer.None;
        arrivalTimer = TickTimer.None;
        lookAroundTimer = TickTimer.None;
    }

    public void ResetForSpawn()
    {
        ClearTarget();
        ignoredPlays.Clear();
        hearingCheckTimer = TickTimer.None;
    }

    private bool IsAudible(
        MusicBoxItem musicBox,
        Vector3 listenerPosition,
        out float sqrDistance)
    {
        sqrDistance = float.PositiveInfinity;
        if (musicBox == null ||
            musicBox.Object == null ||
            !musicBox.Object.IsValid ||
            !musicBox.IsPlaying ||
            IsIgnored(musicBox))
        {
            return false;
        }

        sqrDistance = (musicBox.SoundPosition - listenerPosition).sqrMagnitude;
        return sqrDistance <= hearingRange * hearingRange;
    }

    private bool IsIgnored(MusicBoxItem musicBox)
    {
        if (ignoredPlays.TryGetValue(musicBox, out int ignoredStartTick))
        {
            if (musicBox.IsPlaying && musicBox.PlayStartTick == ignoredStartTick)
            {
                return true;
            }

            ignoredPlays.Remove(musicBox);
        }

        return false;
    }

    private bool TryGetNavigationDestination(
        MusicBoxItem musicBox,
        out Vector3 navigationDestination)
    {
        // 플레이어가 가진 오르골은 손 높이 대신 그 플레이어의 발밑을 목적지로 씁니다.
        Vector3 samplePosition = musicBox.TryGetHolder(out NetworkObject holder)
            ? holder.transform.position
            : musicBox.SoundPosition;
        // 바닥의 오르골은 길이 없어도 갈 수 있는 데까지 찾으러 가므로 갈 수 있는 곳 중 가장 가까운 지점을 씁니다.
        return motor.TryGetReachableDestination(
                   samplePosition,
                   navMeshSampleDistance,
                   out navigationDestination) ||
               (musicBox.Location == ItemLocation.World &&
                motor.TryGetClosestReachableDestination(samplePosition, out navigationDestination));
    }

    private void PurgeDespawnedEntries()
    {
        staleEntries.Clear();
        foreach (MusicBoxItem musicBox in ignoredPlays.Keys)
        {
            if (musicBox == null)
            {
                staleEntries.Add(musicBox);
            }
        }

        foreach (MusicBoxItem musicBox in staleEntries)
        {
            ignoredPlays.Remove(musicBox);
        }
    }
}
