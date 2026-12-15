using Fusion;
using MoreMountains.Feedbacks;
using MoreMountains.Tools;
using UnityEngine;
using UnityEngine.Audio;

/// <summary>
/// [차량 경적] 운전석 플레이어가 좌클릭을 누르고 있는 동안 경적을 길게 울리고, 손을 떼면 경적 음원의 끝부분(잦아드는 소리)을 이어서 들려줍니다.
/// 탑승 중에는 LocalInputController가 아이템 사용 키(좌클릭)를 PlayerInputButton.VehicleHorn으로 보내고,
/// State Authority가 운전자의 입력만 읽어 누르고 있는지를 IsHonking으로 모든 클라이언트에 맞춥니다. 운전석이 아닌 탑승자의 입력은 무시합니다.
/// 음원은 Awake에서 세 조각으로 나눕니다(BuildHornSegments).
///   시작음: 음원 처음부터 반복음 한 바퀴가 끝나는 지점까지 담은 클립. 누르면 먼저 한 번 재생합니다.
///   반복음: 파형이 가장 굵게 이어지는 구간만 담은 클립. 시작음이 끝나는 순간부터 누르고 있는 동안 반복합니다.
///   끝음: 반복음이 끝나는 지점부터 음원 끝까지 담은 클립. 손을 떼면 시작음이나 반복음이 그 바퀴를 마치는 순간에 이어서 한 번 재생합니다.
/// 조각이 끝나는 시각에 다음 조각을 정확히 붙여야 끊김이 없으므로, 재생은 MMF_Player 대신 이 컴포넌트가 만든 AudioSource 세 개가
/// AudioSource.PlayScheduled로 오디오 시계(AudioSettings.dspTime) 기준 샘플 단위로 맞춰 합니다.
/// 음량·음높이·3D 거리 감쇠·믹서 그룹 같은 소리 설정은 hornPlayer 안의 MMSoundManager Sound 피드백 값을 그대로 읽어 씁니다(ConfigureSource).
/// 음원을 읽지 못해 조각을 만들지 못하면, 예전처럼 hornPlayer를 재생(PlayFeedbacks)·정지(StopFeedbacks)하며 클립 전체를 반복합니다(EnforceHoldToHonk).
/// VehicleRoot 프리팹의 VehicleNetwork 오브젝트에 Tools/Vehicle/Add Horn To VehicleRoot 메뉴로 붙입니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class VehicleHorn : NetworkBehaviour
{
    [Tooltip("[차량 경적] 운전석에 누가 앉았는지 알려 주는 차량 좌석 상태입니다. 비우면 같은 오브젝트나 부모에서 찾습니다.")]
    [SerializeField] private VehicleBoardingState boardingState;

    [Tooltip("[차량 경적] 경적 소리 설정을 담은 MMF_Player입니다. VehicleHorn이 이 MMF_Player의 MMSoundManager Sound 피드백에서 음원(Sfx)·음량·음높이·거리 감쇠·믹서 그룹을 읽어 자기 AudioSource로 재생합니다. 음원을 읽지 못하면 이 MMF_Player를 그대로 재생·정지합니다.")]
    [SerializeField] private MMF_Player hornPlayer;

    [Tooltip("[차량 경적] 반복 구간의 끝과 처음을 겹쳐 섞는 길이(초)입니다. VehicleHorn이 반복 클립을 만들 때 써서, 이음새마다 '틱' 소리나 끊김이 들리지 않게 합니다. 0이면 섞지 않습니다.")]
    [Min(0f)]
    [SerializeField] private float loopCrossfadeSeconds = 0.03f;

    [Tooltip("[차량 경적] VehicleHorn이 반복할 '굵은 구간'을 고르는 기준입니다. 20ms마다 잰 음량이 가장 큰 음량의 이 비율 이상으로 가장 길게 이어지는 구간만 반복합니다. 높이면 더 일정하지만 짧은 구간이, 낮추면 더 길지만 커지고 잦아드는 부분까지 들어간 구간이 골라집니다.")]
    [Range(0.5f, 1f)]
    [SerializeField] private float sustainThreshold = 0.9f;

    // 굵은 구간을 찾을 때 음량을 재는 단위(초)입니다. 경적 음 몇 주기를 담아야 한 주기 안의 파형 모양에 흔들리지 않습니다.
    private const float SustainBlockSeconds = 0.02f;
    // 반복 길이를 맞출 때 줄여 볼 최대 폭의 기준 음높이입니다. 60Hz 한 주기만큼 줄여 보면 어떤 경적 음높이든 위상이 맞는 길이가 한 번은 나옵니다.
    private const float MinPitchHz = 60f;
    // 섞는 길이가 0이어도 반복 길이를 맞출 때 비교할 최소 파형 길이(초)입니다.
    private const float MinMatchSeconds = 0.01f;
    // PlayScheduled로 예약할 때 지금 오디오 시계보다 최소 이만큼(초) 뒤로 잡습니다. 이미 지난 시각을 예약하면 바로 재생되어 이음새 시각이 어긋납니다.
    private const double MinScheduleLeadSeconds = 0.02;
    // 다시 눌러 예약해 둔 반복 종료를 취소할 때, 종료 시각을 이만큼(초) 뒤로 미룹니다. 사실상 "끝나지 않음"입니다.
    private const double CancelEndDelaySeconds = 86400.0;

    // 운전자가 지금 경적을 누르고 있는지입니다. State Authority만 바꾸고, 모든 클라이언트가 이 값으로 소리를 켜고 끕니다.
    [Networked] private NetworkBool IsHonking { get; set; }

    // 이 클라이언트에서 마지막으로 소리에 반영한 IsHonking입니다.
    private bool presentedHonking;
    private bool hasWarnedMissingPlayer;
    // 시작음: 음원 처음부터 반복음 한 바퀴 끝까지(섞지 않은 원래 소리) 담은 클립입니다. 반복음을 만들면 함께 만듭니다.
    private AudioClip introClip;
    // 반복음: 굵은 구간만 담아 메모리에 만든 클립입니다. 만들지 않았으면 null이고, 그때는 hornPlayer로 재생합니다.
    private AudioClip loopRangeClip;
    // 끝음: 반복음이 끝나는 지점부터 음원 끝까지 담은 클립입니다. 남은 소리가 없으면 null입니다.
    private AudioClip tailClip;
    // 경적 피드백 설정을 읽어 둔 것입니다. 누를 때마다 음량·음높이·믹서 그룹을 여기서 다시 읽습니다.
    private MMF_MMSoundManagerSound hornSound;
    // 시작음·반복음·끝음을 재생하는 AudioSource입니다. 조각끼리 겹치지 않게 정확한 시각에 이어 붙이려고 따로 둡니다.
    private AudioSource introSource;
    private AudioSource loopSource;
    private AudioSource tailSource;
    // 예약 재생에 둘 여유 시간(초)입니다. 오디오 버퍼 길이에 맞춰 Awake에서 정합니다.
    private double scheduleLeadSeconds = MinScheduleLeadSeconds;
    // 이번에 누른 반복음이 처음 시작하는(시작하도록 예약한) 오디오 시계 시각, 곧 시작음이 끝나는 시각입니다. 반복이 한 바퀴 끝나는 시각을 여기서 셉니다.
    private double loopStartDspTime;
    // 이번에 누른 반복음 한 바퀴의 길이(초)입니다. 음높이(pitch)가 바뀌면 길이도 바뀌므로 누를 때 계산합니다.
    private double loopPeriodSeconds;
    // 이번에 누른 시작음의 길이(초)입니다. 반복음 길이와 같은 이유로 누를 때 계산합니다.
    private double introSeconds;
    // 시작음 도중에 손을 떼어, 예약해 둔 반복음을 취소했는지입니다. 그 뒤 시작음이 끝나기 전에 다시 누르면 반복음을 다시 예약합니다.
    private bool isLoopCanceledInIntro;
    // 손을 떼어 반복음을 끝내고 끝음을 시작하도록 예약한 시각입니다. 누르고 있는 동안은 PositiveInfinity입니다.
    private double releaseDspTime = double.PositiveInfinity;
    // 이번에 누른 반복음을 재생(또는 재생 예약)했는지입니다. 손을 뗀 뒤에도 releaseDspTime이 지나기 전까지는 반복음이 돌고 있습니다.
    // PlayScheduled 직후에는 isPlaying이 믿을 만하지 않아 따로 기록합니다.
    private bool isLoopActive;

    private bool UsesHornSources => loopRangeClip != null && loopSource != null;

    private void Awake()
    {
        if (boardingState == null)
        {
            boardingState = GetComponentInParent<VehicleBoardingState>();
        }

        // 조각을 만들지 못했을 때 쓰는 hornPlayer 재생 방식도 길게 울리도록 반복 설정을 먼저 맞춥니다.
        EnforceHoldToHonk();
        BuildHornSegments();
        CreateHornSources();

        // 오디오는 버퍼 단위로 섞이므로, 버퍼 두 개 길이보다 짧게 예약하면 이미 지난 시각이 되어 이음새가 어긋날 수 있습니다.
        AudioSettings.GetDSPBufferSize(out int bufferLength, out int _);
        int outputRate = AudioSettings.outputSampleRate;
        if (outputRate > 0)
        {
            scheduleLeadSeconds = System.Math.Max(MinScheduleLeadSeconds, 2.0 * bufferLength / outputRate);
        }
    }

    /// <summary>
    /// [차량 경적] 음원을 조각내지 못해 hornPlayer로 재생할 때를 위해, 경적 피드백의 반복 방식을 실행 시 고정합니다.
    /// Loop를 끄고 Timing.RepeatForever를 켜 두면 짧은 소리가 DelayBetweenRepeats 간격으로 "빵. 빵." 끊겨 울리기 때문에,
    /// 프리팹 Inspector 값과 상관없이 Loop·StopSoundOnFeedbackStop은 켜고 Timing 반복은 끕니다. 프리팹 파일은 바꾸지 않습니다.
    /// 또 길게 울리는 소리가 시점 회전에 따라 음높이가 흔들리지 않도록 DopplerLevel을 0으로 둡니다(다른 차량 사운드와 같은 설정).
    /// 이 DopplerLevel 값은 VehicleHorn이 직접 재생하는 AudioSource에도 그대로 옮겨집니다(ConfigureSource).
    /// </summary>
    private void EnforceHoldToHonk()
    {
        if (hornPlayer == null)
        {
            return;
        }

        MMF_MMSoundManagerSound sound = hornPlayer.GetFeedbackOfType<MMF_MMSoundManagerSound>();
        if (sound == null)
        {
            return;
        }

        // 클립 자체를 끊김 없이 반복합니다.
        sound.Loop = true;
        // 손을 떼어 StopFeedbacks가 불리면 반복 중인 소리도 멈춥니다.
        sound.StopSoundOnFeedbackStop = true;
        // 피드백을 일정 간격으로 다시 재생하는 Timing 반복은 끊긴 소리를 만들므로 끕니다.
        sound.Timing.RepeatForever = false;
        sound.Timing.NumberOfRepeats = 0;
        // 길게 울리는 동안 화면을 빨리 돌리면 카메라(AudioListener)가 순간적으로 움직여 도플러 효과로 음높이가 흔들리므로 끕니다.
        // 거리에 따른 음량 감쇠(Spatial Blend·Rolloff·Min/Max Distance)는 그대로 유지됩니다.
        sound.DopplerLevel = 0f;
    }

    private void OnDestroy()
    {
        // 직접 만든 클립은 에셋이 아니라서 직접 지워야 메모리에 남지 않습니다. AudioSource는 차량 오브젝트와 함께 사라집니다.
        if (introClip != null)
        {
            Destroy(introClip);
            introClip = null;
        }

        if (loopRangeClip != null)
        {
            Destroy(loopRangeClip);
            loopRangeClip = null;
        }

        if (tailClip != null)
        {
            Destroy(tailClip);
            tailClip = null;
        }
    }

    /// <summary>
    /// [차량 경적] 경적 피드백의 음원(Sfx)을 시작음·반복음·끝음 세 조각으로 나눠 메모리에 클립을 만듭니다. 음원 파일과 프리팹은 바꾸지 않습니다.
    /// 시작음: 음원 처음부터 반복음의 마지막 샘플 위치까지 섞지 않은 원래 소리를 담습니다. 굵은 구간 한 바퀴를 원래 소리로 포함하므로,
    /// 반복음의 첫 샘플(이음새를 섞을 때 구간 끝 바로 뒤의 원래 소리로 시작함)이 시작음 끝에 그대로 이어지고, 끝음도 시작음 끝에 그대로 이어집니다.
    /// 반복음:음원에서 파형이 가장 굵게(음량이 크고 일정하게) 이어지는 구간을 자동으로 찾아(FindSustainRange) 그 구간만 담습니다.
    /// 반복 길이는 굵은 구간 안에서 끝과 처음의 파형 위상이 가장 잘 맞는 길이로 맞추고(FindBestLoopLength),
    /// 이음새는 loopCrossfadeSeconds만큼 구간 끝 뒤의 소리와 앞부분을 섞어 끊김 없이 잇습니다.
    /// 이음새 비교·섞기에 쓰는 소리도 굵은 구간 안에서만 가져오므로, 잦아드는 꼬리는 반복에 섞이지 않습니다.
    /// 끝음: 반복음의 마지막 샘플 바로 다음 샘플부터 음원 끝까지를 담습니다. 반복음 끝(섞지 않은 원래 소리)에 그대로 이어지는 소리라,
    /// 반복이 한 바퀴 끝나는 순간에 이어 재생하면 원래 음원을 그 지점부터 계속 듣는 것과 같습니다.
    /// 피드백의 PlaybackTime·PlaybackDuration은 쓰지 않습니다. 음원은 Decompress On Load로 불러와야 읽을 수 있습니다.
    /// </summary>
    private void BuildHornSegments()
    {
        if (hornPlayer == null)
        {
            return;
        }

        MMF_MMSoundManagerSound sound = hornPlayer.GetFeedbackOfType<MMF_MMSoundManagerSound>();
        if (sound == null || sound.Sfx == null)
        {
            return;
        }

        hornSound = sound;
        AudioClip source = sound.Sfx;
        int channels = source.channels;
        float[] clipData = new float[source.samples * channels];
        if (!source.GetData(clipData, 0))
        {
            Debug.LogWarning($"[VehicleHorn] '{source.name}'의 소리 데이터를 읽지 못해 클립 전체를 반복합니다. 음원 Import 설정의 Load Type을 Decompress On Load로 두세요.", this);
            return;
        }

        FindSustainRange(clipData, channels, source.frequency, out int sustainStart, out int sustainFrames);
        // 이음새를 섞는 길이와, 반복 길이를 맞출 때 파형을 비교할 길이(섞는 길이가 0이어도 최소 10ms)입니다.
        // 둘 다 굵은 구간 끝부분에서 가져오므로, 반복 길이가 너무 짧아지지 않도록 굵은 구간의 1/3을 넘지 않게 합니다.
        int fadeFrames = Mathf.Min(Mathf.RoundToInt(loopCrossfadeSeconds * source.frequency), sustainFrames / 3);
        int extraFrames = Mathf.Min(
            Mathf.Max(fadeFrames, Mathf.RoundToInt(MinMatchSeconds * source.frequency)),
            sustainFrames / 3);
        int frameCount = sustainFrames - extraFrames;
        if (frameCount <= 0)
        {
            Debug.LogWarning($"[VehicleHorn] '{source.name}'에서 반복할 만큼 굵게 이어지는 구간을 찾지 못해 클립 전체를 반복합니다. sustainThreshold를 낮춰 보세요.", this);
            return;
        }

        // 굵은 구간만 떼어 냅니다. data[0]이 굵은 구간의 시작이고, frameCount 뒤의 extraFrames는 이음새 비교·섞기용입니다.
        float[] data = new float[sustainFrames * channels];
        System.Array.Copy(clipData, sustainStart * channels, data, 0, data.Length);

        // 경적은 일정한 높이의 음이라, 아무 길이로 자르면 끝과 처음의 파형 위상이 어긋나 반복할 때마다 음이 떨려 "빵빵빵"처럼 들립니다.
        // 굵은 구간을 넘지 않는 범위에서 파형이 가장 잘 이어지는 길이로 줄여, 이음새에서 같은 위상끼리 섞이게 합니다.
        frameCount = FindBestLoopLength(data, channels, frameCount, extraFrames, source.frequency);
        fadeFrames = Mathf.Min(fadeFrames, frameCount / 2);

        // 구간 끝 바로 뒤의 소리를 구간 앞부분에 겹쳐 섞습니다.
        // 반복이 끝→처음으로 넘어갈 때 앞부분이 끝 뒤의 소리로 시작하므로 파형이 이어지고, fadeFrames에 걸쳐 원래 앞부분으로 서서히 넘어갑니다.
        // 위에서 위상을 맞춰 두 파형이 거의 같으므로, 섞는 구간 가운데서 음량이 솟지 않도록 직선(1차) 비율로 섞습니다.
        float[] loopData = new float[frameCount * channels];
        System.Array.Copy(data, loopData, loopData.Length);
        for (int frame = 0; frame < fadeFrames; frame++)
        {
            float headWeight = (float)frame / fadeFrames;
            float tailWeight = 1f - headWeight;
            for (int c = 0; c < channels; c++)
            {
                int head = frame * channels + c;
                int tail = (frameCount + frame) * channels + c;
                loopData[head] = data[head] * headWeight + data[tail] * tailWeight;
            }
        }

        loopRangeClip = AudioClip.Create($"{source.name}_LoopRange", frameCount, channels, source.frequency, false);
        loopRangeClip.SetData(loopData, 0);

        // 음원 처음부터 반복음의 마지막 샘플(원래 음원의 sustainStart + frameCount - 1)까지가 시작음이고,
        // 그 바로 다음부터 음원 끝까지가 끝음입니다. 두 클립은 같은 지점에서 나뉘어 시작음 → 끝음으로 바로 이어도 원래 음원과 같습니다.
        int tailStart = sustainStart + frameCount;
        float[] introData = new float[tailStart * channels];
        System.Array.Copy(clipData, introData, introData.Length);
        introClip = AudioClip.Create($"{source.name}_Intro", tailStart, channels, source.frequency, false);
        introClip.SetData(introData, 0);

        int tailFrames = source.samples - tailStart;
        if (tailFrames > 0)
        {
            float[] tailData = new float[tailFrames * channels];
            System.Array.Copy(clipData, tailStart * channels, tailData, 0, tailData.Length);
            tailClip = AudioClip.Create($"{source.name}_Tail", tailFrames, channels, source.frequency, false);
            tailClip.SetData(tailData, 0);
        }
    }

    /// <summary>
    /// [차량 경적] 시작음·반복음·끝음을 재생할 AudioSource 세 개를 만듭니다. 조각(반복음)을 만들지 못했으면 만들지 않고 hornPlayer로 재생합니다.
    /// 피드백의 AttachToTransform이 있으면 그 아래에, 없으면 hornPlayer 아래에 두어 차량이 움직여도 소리가 따라갑니다.
    /// 세 AudioSource를 같은 위치에 두어야 조각이 넘어갈 때 소리 나는 자리가 바뀌지 않습니다.
    /// </summary>
    private void CreateHornSources()
    {
        if (introClip == null || loopRangeClip == null || hornSound == null)
        {
            return;
        }

        Transform parent = hornSound.AttachToTransform != null ? hornSound.AttachToTransform : hornPlayer.transform;
        GameObject host = new GameObject("HornAudio");
        host.transform.SetParent(parent, false);
        introSource = host.AddComponent<AudioSource>();
        loopSource = host.AddComponent<AudioSource>();
        tailSource = host.AddComponent<AudioSource>();
        ConfigureSource(introSource);
        ConfigureSource(loopSource);
        ConfigureSource(tailSource);
        introSource.clip = introClip;
        introSource.loop = false;
        loopSource.clip = loopRangeClip;
        loopSource.loop = true;
        tailSource.clip = tailClip;
        tailSource.loop = false;
    }

    /// <summary>
    /// [차량 경적] 경적 피드백(hornSound)의 3D·효과 설정을 AudioSource에 옮깁니다. MMSoundManager.PlaySound가 하는 설정과 같은 값을 씁니다.
    /// 음량·음높이·믹서 그룹은 누를 때마다 다시 정합니다(ApplyPressSettings).
    /// </summary>
    private void ConfigureSource(AudioSource audioSource)
    {
        audioSource.playOnAwake = false;
        audioSource.spatialBlend = hornSound.SpatialBlend;
        audioSource.panStereo = hornSound.PanStereo;
        audioSource.bypassEffects = hornSound.BypassEffects;
        audioSource.bypassListenerEffects = hornSound.BypassListenerEffects;
        audioSource.bypassReverbZones = hornSound.BypassReverbZones;
        audioSource.priority = hornSound.Priority;
        audioSource.reverbZoneMix = hornSound.ReverbZoneMix;
        audioSource.dopplerLevel = hornSound.DopplerLevel;
        audioSource.spread = hornSound.Spread;
        audioSource.rolloffMode = hornSound.RolloffMode;
        audioSource.minDistance = hornSound.MinDistance;
        audioSource.maxDistance = hornSound.MaxDistance;
        if (hornSound.UseSpreadCurve) { audioSource.SetCustomCurve(AudioSourceCurveType.Spread, hornSound.SpreadCurve); }
        if (hornSound.UseCustomRolloffCurve) { audioSource.SetCustomCurve(AudioSourceCurveType.CustomRolloff, hornSound.CustomRolloffCurve); }
        if (hornSound.UseSpatialBlendCurve) { audioSource.SetCustomCurve(AudioSourceCurveType.SpatialBlend, hornSound.SpatialBlendCurve); }
        if (hornSound.UseReverbZoneMixCurve) { audioSource.SetCustomCurve(AudioSourceCurveType.ReverbZoneMix, hornSound.ReverbZoneMixCurve); }
    }

    /// <summary>
    /// [차량 경적] 누를 때마다 피드백의 음량·음높이 범위에서 값을 하나 골라 세 AudioSource에 똑같이 넣고, 믹서 그룹을 정합니다.
    /// 조각끼리 음높이가 같아야 이어질 때 음이 튀지 않습니다.
    /// 믹서 그룹은 피드백의 AudioGroup이 있으면 그것을, 없으면 MMSoundManager가 그 트랙(Sfx 등)에 쓰는 그룹을 써서 설정의 음량 조절을 따릅니다.
    /// MMSoundManager는 다른 씬에서 늦게 생길 수 있어 Awake가 아니라 누를 때 찾습니다.
    /// </summary>
    private void ApplyPressSettings()
    {
        float volume = Random.Range(hornSound.MinVolume, hornSound.MaxVolume);
        float pitch = Random.Range(hornSound.MinPitch, hornSound.MaxPitch);
        AudioMixerGroup group = hornSound.AudioGroup != null ? hornSound.AudioGroup : FindTrackMixerGroup(hornSound.MmSoundManagerTrack);
        foreach (AudioSource audioSource in new[] { introSource, loopSource, tailSource })
        {
            audioSource.volume = volume;
            audioSource.pitch = pitch;
            audioSource.outputAudioMixerGroup = group;
        }

        // 음높이가 1이 아니면 클립이 그만큼 빠르거나 느리게 재생되어 시작음·반복 한 바퀴의 실제 길이도 바뀝니다.
        float safePitch = Mathf.Max(0.01f, pitch);
        introSeconds = (double)introClip.samples / introClip.frequency / safePitch;
        loopPeriodSeconds = (double)loopRangeClip.samples / loopRangeClip.frequency / safePitch;
    }

    /// <summary>
    /// [차량 경적] MMSoundManager가 트랙별로 쓰는 믹서 그룹을 돌려줍니다. MMSoundManager나 설정이 없으면 null(믹서를 거치지 않음)입니다.
    /// </summary>
    private static AudioMixerGroup FindTrackMixerGroup(MMSoundManager.MMSoundManagerTracks track)
    {
        if (!MMSoundManager.HasInstance || MMSoundManager.Current.settingsSo == null)
        {
            return null;
        }

        MMSoundManagerSettingsSO settings = MMSoundManager.Current.settingsSo;
        return track switch
        {
            MMSoundManager.MMSoundManagerTracks.Music => settings.MusicAudioMixerGroup,
            MMSoundManager.MMSoundManagerTracks.Sfx => settings.SfxAudioMixerGroup,
            MMSoundManager.MMSoundManagerTracks.UI => settings.UIAudioMixerGroup,
            _ => settings.MasterAudioMixerGroup,
        };
    }

    /// <summary>
    /// [차량 경적] 누르기 시작했을 때 시작음을 재생하고, 시작음이 끝나는 순간에 반복음이 이어지도록 예약합니다.
    /// 손을 떼어 끝음을 예약했지만 아직 그 시각 전이면(시작음이나 반복음이 도는 중), 예약만 취소해 반복을 그대로 이어 갑니다(소리가 끊기지 않음).
    /// 그렇지 않으면 남은 소리를 멈추고 시작음부터 다시 예약 재생합니다. 시작 시각을 알아야 조각이 끝나는 시각을 셀 수 있어 Play 대신 PlayScheduled를 씁니다.
    /// </summary>
    private void StartHornSources()
    {
        double now = AudioSettings.dspTime;
        if (isLoopActive && releaseDspTime > now + scheduleLeadSeconds)
        {
            tailSource.Stop();
            if (isLoopCanceledInIntro)
            {
                // 시작음 도중에 떼며 취소했던 반복음을, 아직 끝나지 않은 시작음 끝에 다시 예약합니다.
                loopSource.PlayScheduled(loopStartDspTime);
                isLoopCanceledInIntro = false;
            }
            else
            {
                loopSource.SetScheduledEndTime(now + CancelEndDelaySeconds);
            }

            releaseDspTime = double.PositiveInfinity;
            return;
        }

        introSource.Stop();
        loopSource.Stop();
        tailSource.Stop();
        ApplyPressSettings();
        double introStartDspTime = now + scheduleLeadSeconds;
        loopStartDspTime = introStartDspTime + introSeconds;
        introSource.PlayScheduled(introStartDspTime);
        loopSource.PlayScheduled(loopStartDspTime);
        releaseDspTime = double.PositiveInfinity;
        isLoopActive = true;
        isLoopCanceledInIntro = false;
    }

    /// <summary>
    /// [차량 경적] 손을 떼었을 때, 지금 재생 중인 시작음이나 반복음 한 바퀴를 끝까지 재생한 뒤 그 순간에 끝음을 이어서 재생하도록 예약합니다.
    /// 시작음은 loopStartDspTime에 끝나고, 반복음은 그때부터 loopPeriodSeconds마다 한 바퀴가 끝나므로, 예약 여유 시간 뒤의 첫 끝 시각을 고릅니다.
    /// 시작음이 끝나기 전에 떼면 반복음 예약을 취소하고 시작음 끝에 바로 끝음을 붙입니다. 이때는 원래 음원을 처음부터 끝까지 한 번 재생한 것과 같습니다.
    /// </summary>
    private void ReleaseHornSources()
    {
        // 반복음을 튼 적이 없거나 이미 끝을 예약했으면 다시 예약하지 않습니다.
        if (!isLoopActive || !double.IsPositiveInfinity(releaseDspTime))
        {
            return;
        }

        double earliest = AudioSettings.dspTime + scheduleLeadSeconds;
        // 0이면 시작음 끝, 1 이상이면 반복음 n바퀴째 끝입니다.
        double loops = System.Math.Max(0.0, System.Math.Ceiling((earliest - loopStartDspTime) / loopPeriodSeconds));
        releaseDspTime = loopStartDspTime + loops * loopPeriodSeconds;
        if (loops == 0.0)
        {
            // 반복음은 아직 시작 전이라 Stop으로 예약을 취소합니다.
            loopSource.Stop();
            isLoopCanceledInIntro = true;
        }
        else
        {
            loopSource.SetScheduledEndTime(releaseDspTime);
        }

        if (tailClip != null)
        {
            tailSource.PlayScheduled(releaseDspTime);
        }

        // isLoopActive는 켜 둡니다. 끝 예약 시각 전에 다시 누르면 StartHornSources가 예약을 취소해 반복을 이어 가야 하기 때문입니다.
    }

    /// <summary>
    /// [차량 경적] 차량이 사라질 때처럼 남은 소리 없이 바로 멈춰야 할 때 세 AudioSource를 모두 멈춥니다.
    /// </summary>
    private void StopHornSourcesImmediately()
    {
        introSource.Stop();
        loopSource.Stop();
        tailSource.Stop();
        releaseDspTime = double.PositiveInfinity;
        isLoopActive = false;
        isLoopCanceledInIntro = false;
    }

    /// <summary>
    /// [차량 경적] 음원을 SustainBlockSeconds(20ms) 단위로 나눠 음량(RMS)을 재고,
    /// 가장 큰 음량의 sustainThreshold 비율 이상이 가장 길게 이어지는 구간에서 양 끝 블록을 뺀 부분을 "굵은 구간"으로 돌려줍니다.
    /// 20ms는 경적 음 몇 주기를 담는 길이라, 더 짧게 재면 한 주기 안의 파형 모양 때문에 음량이 들쭉날쭉해 구간이 끊깁니다.
    /// 진폭 최고점 대신 RMS를 쓰는 이유는, 최고점은 소리가 이미 잦아들기 시작한 뒤에도 한동안 높게 남기 때문입니다.
    /// </summary>
    private void FindSustainRange(float[] clipData, int channels, int frequency, out int startFrame, out int frameCount)
    {
        int totalFrames = clipData.Length / channels;
        int blockFrames = Mathf.Max(1, Mathf.RoundToInt(SustainBlockSeconds * frequency));
        int blockCount = (totalFrames + blockFrames - 1) / blockFrames;
        float[] blockRms = new float[blockCount];
        float maxRms = 0f;
        for (int block = 0; block < blockCount; block++)
        {
            int from = block * blockFrames;
            int to = Mathf.Min(totalFrames, from + blockFrames);
            float sum = 0f;
            for (int frame = from; frame < to; frame++)
            {
                // 채널을 평균 낸 값(실제로 3D 재생 때 섞여 들리는 소리)으로 음량을 잽니다.
                float mono = 0f;
                for (int c = 0; c < channels; c++)
                {
                    mono += clipData[frame * channels + c];
                }

                mono /= channels;
                sum += mono * mono;
            }

            blockRms[block] = Mathf.Sqrt(sum / Mathf.Max(1, to - from));
            maxRms = Mathf.Max(maxRms, blockRms[block]);
        }

        // 기준 이상인 블록이 가장 길게 이어지는 구간을 찾습니다.
        float threshold = maxRms * sustainThreshold;
        int bestStart = 0;
        int bestLength = 0;
        int runStart = -1;
        for (int block = 0; block <= blockCount; block++)
        {
            bool isLoud = block < blockCount && blockRms[block] >= threshold;
            if (isLoud && runStart < 0)
            {
                runStart = block;
            }
            else if (!isLoud && runStart >= 0)
            {
                if (block - runStart > bestLength)
                {
                    bestStart = runStart;
                    bestLength = block - runStart;
                }

                runStart = -1;
            }
        }

        // 양 끝 블록은 기준을 넘더라도 아직 커지는 중이거나 잦아들기 시작한 소리가 섞여 있어, 구간이 충분히 길면 한 블록씩 덜어 냅니다.
        if (bestLength >= 3)
        {
            bestStart++;
            bestLength -= 2;
        }

        startFrame = bestStart * blockFrames;
        frameCount = Mathf.Min(totalFrames, (bestStart + bestLength) * blockFrames) - startFrame;
    }

    /// <summary>
    /// [차량 경적] 반복 구간의 처음(data 앞부분)과 길이 L 지점부터의 파형이 가장 비슷한 L을 찾습니다.
    /// maxFrames에서 최대 한 음 주기(60Hz 기준)까지만 줄여 보며, 정규화 상관도가 가장 높은 길이를 돌려줍니다.
    /// 길이를 늘리지 않으므로 굵은 구간 밖(소리가 잦아드는 꼬리)을 쓰지 않습니다.
    /// </summary>
    private static int FindBestLoopLength(float[] data, int channels, int maxFrames, int matchFrames, int frequency)
    {
        if (matchFrames <= 0)
        {
            return maxFrames;
        }

        int searchFrames = Mathf.RoundToInt(frequency / MinPitchHz);
        int minFrames = Mathf.Max(1, maxFrames - searchFrames);
        int matchSamples = matchFrames * channels;
        int bestFrames = maxFrames;
        float bestScore = float.MinValue;
        for (int length = maxFrames; length >= minFrames; length--)
        {
            int offset = length * channels;
            float dot = 0f;
            float headEnergy = 0f;
            float tailEnergy = 0f;
            for (int i = 0; i < matchSamples; i++)
            {
                float head = data[i];
                float tail = data[offset + i];
                dot += head * tail;
                headEnergy += head * head;
                tailEnergy += tail * tail;
            }

            float denominator = Mathf.Sqrt(headEnergy * tailEnergy);
            float score = denominator > 0f ? dot / denominator : float.MinValue;
            if (score > bestScore)
            {
                bestScore = score;
                bestFrames = length;
            }
        }

        return bestFrames;
    }

    public override void Spawned()
    {
        // 이미 울리는 중에 들어온 클라이언트도 첫 Render에서 소리를 켭니다.
        presentedHonking = false;
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        // 차량이 사라지면 끝음까지 기다리지 않고 바로 멈춥니다.
        if (UsesHornSources)
        {
            StopHornSourcesImmediately();
        }
        else if (presentedHonking && hornPlayer != null)
        {
            hornPlayer.StopFeedbacks();
        }

        presentedHonking = false;
    }

    public override void FixedUpdateNetwork()
    {
        // 운전자 입력은 호스트만 모든 플레이어 것을 받으므로, 경적 판정은 State Authority에서만 합니다.
        if (!HasStateAuthority)
        {
            return;
        }

        NetworkObject driver = boardingState != null ? boardingState.DriverObject : null;
        if (driver == null)
        {
            // 운전자가 내리거나 죽어 운전석이 비면 누르던 경적도 멈춥니다.
            IsHonking = false;
            return;
        }

        // 이번 틱 입력이 없으면 직전 상태를 유지해, 입력이 한 틱 빠져도 경적이 끊겼다 다시 울리지 않습니다.
        if (Runner.TryGetInputForPlayer(driver.InputAuthority, out NetworkInputData input))
        {
            IsHonking = input.buttons.IsSet(PlayerInputButton.VehicleHorn);
        }
    }

    public override void Render()
    {
        bool honking = IsHonking;
        if (honking == presentedHonking)
        {
            return;
        }

        presentedHonking = honking;
        if (hornPlayer == null)
        {
            if (!hasWarnedMissingPlayer)
            {
                hasWarnedMissingPlayer = true;
                Debug.LogWarning($"[VehicleHorn] '{name}'에 경적 MMF_Player가 연결되지 않아 소리 없이 작동합니다. Tools/Vehicle/Add Horn To VehicleRoot를 실행하세요.", this);
            }

            return;
        }

        if (UsesHornSources)
        {
            // 누르면 시작음 → 반복음, 떼면 지금 재생 중인 조각을 마친 뒤 끝음으로 넘어갑니다.
            if (honking)
            {
                StartHornSources();
            }
            else
            {
                ReleaseHornSources();
            }

            return;
        }

        // 음원을 조각내지 못했으면 hornPlayer로 클립 전체를 반복하고, 떼면 바로 멈춥니다.
        if (honking)
        {
            hornPlayer.PlayFeedbacks();
        }
        else
        {
            hornPlayer.StopFeedbacks();
        }
    }
}
