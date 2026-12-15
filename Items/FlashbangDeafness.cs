using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

/// <summary>
/// [섬광탄 청각] 섬광탄이 터지면 로컬 플레이어의 게임 소리를 거리에 맞게 먹먹하게 합니다.
/// 실행 순서: 각 클라이언트의 FlashbangItem.Render가 DetonationPresented 발행 → 1인칭이고 폭발 지점이 flashDistance 안이면
/// 거리 단계 표(EvaluateFlash)의 유지·걷어 내는 시간과 먹먹함 세기(deafenStrength)를 기록
/// → 매 프레임 GameAudioMixer의 Snapshot과 Deafened(World 그룹 Lowpass로 Music·Sfx의 고음을 깎음)를 먹먹함 세기만큼 섞음
/// → 모든 기록이 끝나면 원래 스냅샷으로 돌립니다.
/// 멀수록 짧고 약하게 먹먹합니다. 소리라서 시선 각도와 벽 가림은 보지 않습니다.
/// 폭발음 첫 타격이 먹먹해지지 않도록 세기가 RiseSeconds에 걸쳐 오릅니다.
/// 여러 개가 겹쳐 터지면 지금 가장 센 폭발을 따르므로, 먼 폭발이 가까운 폭발의 효과를 약하게 덮어쓰지 않습니다.
/// AudioListener가 있는 로컬 플레이어 카메라(LocalPlayerManager의 Main Camera)에 붙이며, 당하는 본인에게만 들리므로 네트워크 상태는 쓰지 않습니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class FlashbangDeafness : MonoBehaviour
{
    // 터진 순간부터 먹먹함이 그 거리의 최대 세기가 되기까지의 시간(초)입니다. 그동안 폭발음 첫 타격이 또렷하게 들립니다.
    private const float RiseSeconds = 0.15f;

    // GameAudioMixer World 그룹 Lowpass의 컷오프(Hz)입니다. 각각 Snapshot·Deafened 스냅샷 값과 같아야 하며, 믹서에서 바꾸면 여기도 같이 바꿉니다.
    // 두 스냅샷을 섞는 비율을 귀에 고르게 들리는 컷오프로 맞추는 데만 씁니다.
    private const float NormalCutoffHz = 22000f;
    private const float DeafenedCutoffHz = 500f;

    [Tooltip("[섬광탄 청각] 평소 GameAudioMixer 스냅샷(Snapshot)입니다. 먹먹함 세기가 0이면 이 스냅샷 그대로입니다.")]
    [SerializeField] private AudioMixerSnapshot normalSnapshot;

    [Tooltip("[섬광탄 청각] 가장 먹먹할 때의 GameAudioMixer 스냅샷(Deafened)입니다. World 그룹 Lowpass의 컷오프가 낮아 게임 소리가 저음만 남습니다. 먹먹함 세기 1이면 이 스냅샷 그대로입니다.")]
    [SerializeField] private AudioMixerSnapshot deafenedSnapshot;

    // 폭발 한 번이 주는 효과입니다. 시간표(RiseSeconds 동안 오름 → 유지 → 걷어 내는 시간 동안 선형 감소)에 세기를 곱해 씁니다.
    private struct Hit
    {
        public float StartTime;
        public float HoldEndTime;
        public float FadeSeconds;
        public float Deafen;
    }

    private readonly List<Hit> hits = new();
    private readonly AudioMixerSnapshot[] blendSnapshots = new AudioMixerSnapshot[2];
    private readonly float[] blendWeights = new float[2];
    private PlayerCamera playerCamera;

    private void Awake()
    {
        playerCamera = GetComponentInParent<PlayerCamera>();
        blendSnapshots[0] = normalSnapshot;
        blendSnapshots[1] = deafenedSnapshot;
    }

    private void OnEnable()
    {
        FlashbangItem.DetonationPresented += OnFlashbangDetonated;
    }

    private void OnDisable()
    {
        FlashbangItem.DetonationPresented -= OnFlashbangDetonated;

        // 믹서는 씬을 넘어 남으므로, 먹먹한 도중에 씬이 바뀌거나 꺼져도 바로 원래 소리로 되돌립니다.
        if (hits.Count > 0)
        {
            Stop();
        }
    }

    private void OnFlashbangDetonated(Vector3 source, FlashbangItemDefinition settings)
    {
        // 데스캠·관전처럼 1인칭이 아니면 하얀 화면과 같이 듣지도 않습니다.
        if (settings == null || (playerCamera != null && !playerCamera.IsFirstPersonView))
        {
            return;
        }

        float distance = Vector3.Distance(transform.position, source);
        if (distance > settings.FlashDistance)
        {
            return;
        }

        FlashDistanceStep step = settings.EvaluateFlash(distance);
        Hit hit = new()
        {
            StartTime = Time.time,
            HoldEndTime = Time.time + Mathf.Max(0f, step.HoldSeconds),
            FadeSeconds = Mathf.Max(0.01f, step.FadeSeconds),
            Deafen = Mathf.Clamp01(step.DeafenStrength),
        };
        if (hit.Deafen <= 0f)
        {
            return;
        }

        hits.Add(hit);
    }

    private void Update()
    {
        if (hits.Count == 0)
        {
            return;
        }

        // 지금 가장 센 폭발을 따르고, 다 끝난 폭발은 지웁니다.
        float now = Time.time;
        float deafen = 0f;
        for (int i = hits.Count - 1; i >= 0; i--)
        {
            Hit hit = hits[i];
            float remaining = now <= hit.HoldEndTime ? 1f : 1f - (now - hit.HoldEndTime) / hit.FadeSeconds;
            if (remaining <= 0f)
            {
                hits.RemoveAt(i);
                continue;
            }

            float envelope = Mathf.Min(Mathf.Clamp01((now - hit.StartTime) / RiseSeconds), remaining);
            deafen = Mathf.Max(deafen, hit.Deafen * envelope);
        }

        if (hits.Count == 0)
        {
            Stop();
            return;
        }

        blendWeights[1] = DeafenedWeight(deafen);
        blendWeights[0] = 1f - blendWeights[1];
        normalSnapshot.audioMixer.TransitionToSnapshots(blendSnapshots, blendWeights, 0f);
    }

    /// <summary>
    /// 먹먹함 세기(0~1)를 Deafened 스냅샷을 섞는 비율로 바꿉니다.
    /// Unity는 두 스냅샷의 컷오프를 Hz 그대로 직선으로 섞어 비율 0.5가 약 11kHz(거의 안 먹먹함)가 되므로,
    /// 컷오프가 Normal에서 Deafened까지 로그로(귀에 고르게) 내려가도록 비율을 정합니다: 컷오프 = Normal × (Deafened/Normal)^세기.
    /// </summary>
    private static float DeafenedWeight(float strength)
    {
        float ratio = DeafenedCutoffHz / NormalCutoffHz;
        return (1f - Mathf.Pow(ratio, strength)) / (1f - ratio);
    }

    private void Stop()
    {
        hits.Clear();
        normalSnapshot.TransitionTo(0f);
    }
}
