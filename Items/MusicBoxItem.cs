using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// [오르골] 플레이어가 지금 선택한 손 슬롯에 들고 있는 동안 모형이 돌고 음악이 나오는 수집품입니다.
/// 손에 든 동안은 음악을 계속 반복하고, 다른 칸·가방으로 옮기거나 차량에 타면 바로 멈춥니다.
/// 손에서 울리던 채로 바닥에 내려놓으면 정의의 바닥 재생 시간만큼 이어서 울린 뒤 멈춥니다.
/// 새로 재생할 때는 항상 곡의 처음부터 나옵니다. 사용 기능은 없습니다.
/// 재생 여부는 호스트가 정해 네트워크로 복제하고, 각 클라이언트가 Render에서 애니메이션과 음악에 반영합니다.
/// 수집품(ValuableItem)이므로 값어치로 판매할 수 있습니다. 내구도는 쓰지 않습니다(ItemDurability를 붙이지 않습니다).
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class MusicBoxItem :
    ValuableItem,
    IResettableItemState
{
    [Header("오르골 연결")]
    [Tooltip("[오르골] 모형을 돌리는 회전 애니메이션의 Animator입니다. 평상시에는 멈춰 두고 음악이 나오는 동안만 재생합니다. 비워 두면 자식에서 찾습니다.")]
    [SerializeField] private Animator spinAnimator;

    [Tooltip("[오르골] 오르골 음악을 재생할 AudioSource입니다. 음량·3D 거리·믹서 그룹은 여기서 조절합니다. 비워 두면 자식에서 찾습니다.")]
    [SerializeField] private AudioSource musicSource;

    /// <summary>
    /// 모든 클라이언트에 동기화된 오르골의 재생 여부입니다.
    /// </summary>
    [Networked] public NetworkBool IsPlaying { get; private set; }

    // 이번 재생을 시작한 틱입니다. 재생 중에 들어온 플레이어도 같은 위치부터 음악을 듣게 합니다.
    // [오르골 유인] 집사가 "이번 재생"을 구분해 무시할 때도 씁니다.
    [Networked] public int PlayStartTick { get; private set; }

    // 손에서 울리던 오르골을 바닥에 내려놓은 뒤 더 울리는 시간입니다. 바닥을 떠나면 끕니다.
    [Networked] private TickTimer FloorPlayTimer { get; set; }

    // Render()에서 재생 상태가 이전에 반영한 값과 달라졌을 때만 애니메이션·음악을 갱신하기 위한 캐시입니다.
    private bool hasAppliedState;
    private bool appliedPlaying;
    private int appliedStartTick;
    private bool hasWarnedMissingMusic;
    private bool hasWarnedMissingSource;

    // [오르골 유인] 스폰된 오르골 목록입니다. 집사가 들리는 오르골을 찾을 때 씁니다.
    private static readonly List<MusicBoxItem> spawnedMusicBoxes = new();

    /// <summary>
    /// [오르골 유인] 현재 스폰된 모든 오르골입니다. 재생 여부는 IsPlaying으로 확인합니다.
    /// </summary>
    public static IReadOnlyList<MusicBoxItem> SpawnedMusicBoxes => spawnedMusicBoxes;

    /// <summary>
    /// [오르골 유인] 소리가 실제로 나는 위치입니다. 손에 들었거나 바닥에 놓인 오르골 위치입니다.
    /// </summary>
    public Vector3 SoundPosition => transform.position;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ClearSpawnedMusicBoxes()
    {
        spawnedMusicBoxes.Clear();
    }

    private MusicBoxItemDefinition MusicBoxDefinition => Definition as MusicBoxItemDefinition;

    private void Awake()
    {
        EnsureReferences();
        if (musicSource != null)
        {
            musicSource.playOnAwake = false;
            musicSource.Stop();
        }

        // 평상시에는 애니메이션을 멈춰 둡니다.
        SetAnimatorPlaying(false);
    }

    public override void Spawned()
    {
        base.Spawned();
        EnsureReferences();
        if (!spawnedMusicBoxes.Contains(this))
        {
            spawnedMusicBoxes.Add(this);
        }

        hasAppliedState = false;
        ApplyPresentation();
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        base.Despawned(runner, hasState);
        spawnedMusicBoxes.Remove(this);
        StopMusic();
    }

    public override void FixedUpdateNetwork()
    {
        base.FixedUpdateNetwork();
        if (HasStateAuthority)
        {
            UpdatePlayback();
        }
    }

    /// <summary>
    /// 재생 상태가 이전에 반영한 값과 달라졌을 때만 애니메이션과 음악을 갱신합니다.
    /// </summary>
    public override void Render()
    {
        base.Render();
        ApplyPresentation();
    }

    /// <summary>
    /// [오르골 유인] 손·단축 칸·가방에 이 오르골을 가진 플레이어를 찾습니다.
    /// 바닥에 있거나 바닥에 놓인 가방 안에 있으면 false입니다.
    /// </summary>
    public bool TryGetHolder(out NetworkObject holder)
    {
        holder = null;
        if (Location == ItemLocation.World ||
            !TryGetOwningPlayer(out IPlayerInventoryView owner) ||
            owner.OwnerObject == null)
        {
            return false;
        }

        holder = owner.OwnerObject;
        return true;
    }

    public void ResetItemStateForSceneTransition()
    {
        // 씬을 옮기면 멈춘 상태로 시작합니다. 새 씬에서 플레이어가 손에 들고 있으면 다음 틱에 다시 재생됩니다.
        if (Object == null || Runner == null)
        {
            SetAnimatorPlaying(false);
            StopMusic();
            return;
        }

        StopPlaying();
    }

    // 플레이어가 지금 선택한 손 슬롯에 들고 있거나, 손에서 울리던 채로 내려놓은 뒤 바닥 재생 시간이 남았을 때만 재생합니다.
    private void UpdatePlayback()
    {
        bool shouldPlay = IsInActiveHand() || IsFloorPlaying();
        if (shouldPlay && !IsPlaying)
        {
            StartPlaying();
        }
        else if (!shouldPlay && IsPlaying)
        {
            StopPlaying();
        }
    }

    private bool IsFloorPlaying()
    {
        return Location == ItemLocation.World &&
               FloorPlayTimer.IsRunning &&
               !FloorPlayTimer.Expired(Runner);
    }

    /// <summary>
    /// 플레이어 손에서 울리던 오르골이 바닥에 놓이면 바닥 재생 시간을 켭니다. 같은 재생이 이어지므로 곡이 처음부터 다시 나오지 않습니다.
    /// 그 밖의 이동(누가 집음, 집사가 내려놓음, 울리지 않던 오르골을 버림)에서는 끕니다.
    /// </summary>
    protected override void OnLocationChanged(
        ItemLocation previousLocation,
        ItemLocation nextLocation,
        NetworkObject previousContainer,
        NetworkObject nextContainer,
        Vector3 previousWorldPosition)
    {
        base.OnLocationChanged(
            previousLocation,
            nextLocation,
            previousContainer,
            nextContainer,
            previousWorldPosition);

        if (!HasStateAuthority)
        {
            return;
        }

        bool placedFromPlayingHand =
            nextLocation == ItemLocation.World &&
            IsPlaying &&
            previousContainer != null &&
            previousContainer.TryGetComponent(out IPlayerInventoryView _);
        float duration = MusicBoxDefinition != null ? MusicBoxDefinition.FloorPlayDuration : 0f;
        FloorPlayTimer = placedFromPlayingHand && duration > 0f
            ? TickTimer.CreateFromSeconds(Runner, duration)
            : TickTimer.None;
    }

    /// <summary>
    /// 플레이어가 지금 선택한 손 슬롯에 이 오르골을 들고 있는지 반환합니다.
    /// 선택하지 않은 손 슬롯·가방·바닥에 있거나, 들고 있는 플레이어가 차량에 탔으면 false입니다.
    /// </summary>
    private bool IsInActiveHand()
    {
        return Location == ItemLocation.Carry &&
               TryGetOwningPlayer(out IPlayerInventoryView owner) &&
               owner.IsActiveCarryItem(Object) &&
               !(owner.OwnerObject != null &&
                 owner.OwnerObject.TryGetComponent(out PlayerStatus status) &&
                 status.IsBoarded);
    }

    // State Authority에서 오르골 재생을 시작합니다. 음악은 곡의 처음부터 나옵니다.
    private void StartPlaying()
    {
        if (Object == null || Runner == null || !HasStateAuthority)
        {
            return;
        }

        IsPlaying = true;
        PlayStartTick = Runner.Tick;
        ApplyPresentation();
    }

    // State Authority에서 오르골 재생을 멈춥니다.
    private void StopPlaying()
    {
        if (Object == null || Runner == null || !HasStateAuthority)
        {
            return;
        }

        IsPlaying = false;
        ApplyPresentation();
    }

    protected override void OnValidate()
    {
        base.OnValidate();
        EnsureReferences();
    }

    private void ApplyPresentation()
    {
        if (Object == null || !Object.IsValid)
        {
            return;
        }

        bool playing = IsPlaying;
        int startTick = PlayStartTick;
        if (hasAppliedState &&
            appliedPlaying == playing &&
            (!playing || appliedStartTick == startTick))
        {
            return;
        }

        hasAppliedState = true;
        appliedPlaying = playing;
        appliedStartTick = startTick;

        SetAnimatorPlaying(playing);
        if (playing)
        {
            // 이번 재생이 진행된 시간부터 틀어, 재생 중에 들어온 플레이어도 같은 위치부터 듣게 합니다.
            PlayMusic(GetMusicTime());
        }
        else
        {
            StopMusic();
        }
    }

    // 이번 재생이 시작된 뒤 흐른 음악 위치(초)입니다.
    private float GetMusicTime()
    {
        return Mathf.Max(0f, (Runner.Tick - PlayStartTick) * Runner.DeltaTime);
    }

    private void SetAnimatorPlaying(bool playing)
    {
        if (spinAnimator != null)
        {
            // 속도만 0으로 바꿔 멈춘 자리에서 회전이 이어지게 합니다.
            spinAnimator.speed = playing ? 1f : 0f;
        }
    }

    private void PlayMusic(float musicTime)
    {
        MusicBoxItemDefinition definition = MusicBoxDefinition;
        AudioClip clip = definition != null ? definition.MusicClip : null;
        if (clip == null)
        {
            if (!hasWarnedMissingMusic)
            {
                hasWarnedMissingMusic = true;
                Debug.LogWarning($"[MusicBox] '{name}'의 정의에 오르골 음악이 없어 음악 없이 작동합니다.", this);
            }

            return;
        }

        if (musicSource == null)
        {
            if (!hasWarnedMissingSource)
            {
                hasWarnedMissingSource = true;
                Debug.LogWarning($"[MusicBox] '{name}'에 AudioSource가 없어 음악 없이 작동합니다.", this);
            }

            return;
        }

        // 재생하는 동안은 음악을 계속 반복합니다.
        musicSource.clip = clip;
        musicSource.loop = true;
        musicSource.time = musicTime % clip.length;
        musicSource.Play();
    }

    private void StopMusic()
    {
        if (musicSource != null && musicSource.isPlaying)
        {
            musicSource.Stop();
        }
    }

    private void EnsureReferences()
    {
        if (spinAnimator == null)
        {
            spinAnimator = GetComponentInChildren<Animator>(true);
        }

        if (musicSource == null)
        {
            musicSource = GetComponentInChildren<AudioSource>(true);
        }
    }
}
