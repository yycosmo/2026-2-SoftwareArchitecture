using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// [섬광탄] 준비·던지기 시간과 속도, 퓨즈 시간, 몬스터 기절 범위·시간, 플레이어 눈부심 판정과 연출 시간을 정의합니다.
/// FlashbangItem이 준비자세·던지기·폭발·기절에, FlashbangFlashView가 하얀 화면 판정과 거리별 유지 시간·진하기(flashDistanceSteps)에 이 값을 씁니다.
/// 눈부심 판정(TryGetGlare)은 하얀 화면(FlashbangFlashView)과 캐릭터 눈 감기(PlayerEyelids)가 함께 씁니다.
/// FlashbangDeafness는 같은 거리 단계 표의 유지·걷어 내는 시간 동안 게임 소리를 먹먹하게 합니다.
/// </summary>
[CreateAssetMenu(
    fileName = "FlashbangItemDefinition",
    menuName = "Game/Items/Flashbang Item Definition")]
public sealed class FlashbangItemDefinition : ItemDefinition
{
    [Header("던지기·폭발")]
    [Tooltip("[섬광탄] FlashbangItem이 좌클릭을 뗄 때 InventoryItemDropper에 넘기는 투척 속력(m/s)입니다. 프리팹 InventoryItemDropper의 최대 투척 속력보다 크면 그 값으로 잘립니다.")]
    [SerializeField, Min(0.1f)] private float throwSpeed = 10f;

    [Tooltip("[섬광탄 준비자세] 좌클릭을 누른 뒤 FlashbangItem이 던질 수 있게 되기까지의 최소 시간(초)입니다. 일찍 떼도 이 시간이 지난 뒤 던집니다. Throw.fbx의 ThrowWindup 클립 길이와 맞춥니다.")]
    [SerializeField, Min(0f)] private float readySeconds = 0.42f;

    [Tooltip("[섬광탄 준비자세] 던지는 동작(ThrowRelease)이 시작된 뒤 FlashbangItem이 실제로 섬광탄을 날려 보내기까지의 시간(초)입니다. 클립에서 손이 앞으로 뻗는 시점(시작 후 5프레임)에 맞춥니다.")]
    [SerializeField, Min(0f)] private float releaseDelay = 0.08f;

    [Tooltip("[섬광탄] FlashbangItem이 던진 순간부터 터질 때까지 기다리는 시간(초)입니다.")]
    [SerializeField, Min(0f)] private float fuseSeconds = 2f;

    [Tooltip("[섬광탄] 터진 뒤 FlashbangItem이 (보이지 않게 된) 오브젝트를 없애기까지 기다리는 시간(초)입니다. 하얀 화면은 FlashbangFlashView가 섬광탄에서 떼어 내 따로 재생하므로 이 값과 관계없이 끝까지 유지됩니다.")]
    [SerializeField, Min(0f)] private float despawnDelay = 3.5f;

    [Header("몬스터 기절")]
    [Tooltip("[섬광탄] FlashbangItem이 터질 때 이 반경(m) 안의 몬스터를 기절시킵니다.")]
    [SerializeField, Min(0f)] private float stunRadius = 8f;

    [Tooltip("[섬광탄] FlashbangItem이 몬스터(MonsterAIBase.TryApplyStun)를 멈춰 두는 시간(초)입니다.")]
    [SerializeField, Min(0f)] private float stunSeconds = 5f;

    [Tooltip("[섬광탄] 켜면 FlashbangItem이 폭발 지점과 몬스터 사이가 벽(occluderMask)에 막힌 몬스터는 기절시키지 않습니다.")]
    [SerializeField] private bool requireLineOfSight = true;

    [Tooltip("[섬광탄] FlashbangItem의 몬스터 기절과 FlashbangFlashView의 플레이어 눈부심이 빛을 막는 것으로 보는 레이어입니다. 몬스터 시야·손전등 눈부심과 같이 Default를 씁니다.")]
    [SerializeField] private LayerMask occluderMask = 1;

    [Header("플레이어 눈부심")]
    [Tooltip("[섬광탄] FlashbangFlashView가 폭발 지점에서 이 거리(m) 안에 있는 플레이어 눈만 하얀 화면으로 덮습니다. FlashbangDeafness도 이 거리 안의 플레이어에게만 먹먹함을 줍니다.")]
    [SerializeField, Min(0f)] private float flashDistance = 15f;

    [Tooltip("[섬광탄] FlashbangFlashView가 폭발 지점을 시야 중심에서 이 각도(도, 전체 각) 안으로 보고 있던 플레이어만 하얀 화면으로 덮습니다.")]
    [SerializeField, Range(1f, 180f)] private float flashLookAngle = 90f;

    [Tooltip("[섬광탄] FlashbangFlashView가 폭발까지의 거리로 눈부심 유지 시간·걷어 내는 시간·진하기를 정하는 거리 단계 표입니다. FlashbangDeafness도 같은 유지·걷어 내는 시간과 먹먹함 세기(deafenStrength)를 이 표에서 씁니다. 거리 오름차순으로 적습니다. 두 단계 사이 거리는 앞뒤 단계 값을 거리 비율로 섞고, 첫 단계보다 가까우면 첫 단계, 마지막 단계보다 멀면 마지막 단계 값을 씁니다. 눈부심·청각 판정 자체는 flashDistance까지만 합니다.")]
    [SerializeField] private FlashDistanceStep[] flashDistanceSteps =
    {
        new FlashDistanceStep(0f, 2.8f, 0.8f, 0.75f, 1f, 1f, 1f),
        new FlashDistanceStep(1.5f, 2.7f, 0.75f, 0.75f, 1f, 1f, 1f),
        new FlashDistanceStep(3f, 2.5f, 0.6f, 0.7f, 0f, 0.9f, 1f),
        new FlashDistanceStep(6f, 1.8f, 0.5f, 0.55f, 0f, 0.7f, 0.6f),
        new FlashDistanceStep(9f, 1.1f, 0.45f, 0.42f, 0f, 0.5f, 0.35f),
        new FlashDistanceStep(12f, 0.6f, 0.4f, 0.3f, 0f, 0.35f, 0.15f),
        new FlashDistanceStep(15f, 0.25f, 0.35f, 0.2f, 0f, 0.25f, 0.05f),
    };

    public float ThrowSpeed => throwSpeed;
    public float ReadySeconds => readySeconds;
    public float ReleaseDelay => releaseDelay;
    public float FuseSeconds => fuseSeconds;
    public float DespawnDelay => despawnDelay;
    public float StunRadius => stunRadius;
    public float StunSeconds => stunSeconds;
    public bool RequireLineOfSight => requireLineOfSight;
    public LayerMask OccluderMask => occluderMask;
    public float FlashDistance => flashDistance;
    public float FlashLookAngle => flashLookAngle;
    /// <summary>
    /// 폭발까지의 거리(m)에 맞는 눈부심 유지 시간·걷어 내는 시간·진하기를 거리 단계 표(flashDistanceSteps)에서 구합니다.
    /// TryGetGlare가 눈부심 판정을 통과한 뒤 부릅니다.
    /// 두 단계 사이는 거리 비율로 섞고, 표 범위 밖은 가장 가까운 끝 단계 값을 씁니다. 표가 비어 있으면 눈부심이 없는 값을 돌려줍니다.
    /// </summary>
    public FlashDistanceStep EvaluateFlash(float distance)
    {
        if (flashDistanceSteps == null || flashDistanceSteps.Length == 0)
        {
            return new FlashDistanceStep(distance, 0f, 0.01f, 0f, 0f, 0f, 0f);
        }

        FlashDistanceStep first = flashDistanceSteps[0];
        if (distance <= first.Distance)
        {
            return first;
        }

        // 거리 오름차순 표에서 distance를 사이에 둔 두 단계를 찾아 섞습니다.
        for (int i = 1; i < flashDistanceSteps.Length; i++)
        {
            FlashDistanceStep near = flashDistanceSteps[i - 1];
            FlashDistanceStep far = flashDistanceSteps[i];
            if (distance <= far.Distance)
            {
                float t = Mathf.InverseLerp(near.Distance, far.Distance, distance);
                return FlashDistanceStep.Lerp(near, far, t);
            }
        }

        return flashDistanceSteps[flashDistanceSteps.Length - 1];
    }

    /// <summary>
    /// 폭발 순간 눈(eyePosition)이 시선(eyeForward)으로 폭발 지점(source)을 보고 있었는지 판정합니다.
    /// 거리가 flashDistance 이하이고, 시선과 폭발 방향의 각도가 flashLookAngle/2 이하이고,
    /// 눈과 폭발 지점 사이가 occluderMask에 막히지 않아야 합니다.
    /// 보고 있었으면 그 거리의 눈부심 단계(EvaluateFlash)를 돌려줍니다. 멀리서 볼수록 덜 하얗고 빨리 풀립니다.
    /// </summary>
    public bool TryGetGlare(
        Vector3 eyePosition,
        Vector3 eyeForward,
        Vector3 source,
        out FlashDistanceStep step)
    {
        step = default;
        Vector3 toSource = source - eyePosition;
        float distance = toSource.magnitude;
        if (distance > flashDistance ||
            Vector3.Angle(eyeForward, toSource) > flashLookAngle * 0.5f ||
            Physics.Linecast(eyePosition, source, occluderMask, QueryTriggerInteraction.Ignore))
        {
            return false;
        }

        step = EvaluateFlash(distance);
        return true;
    }

    protected override void ValidateSpecific(
        InventoryItem item,
        List<string> errors)
    {
        if (item != null && !(item is FlashbangItem))
        {
            errors.Add("프리팹의 아이템 타입이 FlashbangItem이 아닙니다.");
        }

        if (flashDistanceSteps == null || flashDistanceSteps.Length == 0)
        {
            errors.Add("섬광탄 거리 단계 표(flashDistanceSteps)가 비어 있어 플레이어 눈부심이 재생되지 않습니다.");
            return;
        }

        // 표를 앞에서부터 훑어 구간을 찾으므로, 거리가 오름차순이 아니면 일부 거리에서 엉뚱한 단계를 씁니다.
        for (int i = 1; i < flashDistanceSteps.Length; i++)
        {
            if (flashDistanceSteps[i].Distance < flashDistanceSteps[i - 1].Distance)
            {
                errors.Add("섬광탄 거리 단계 표(flashDistanceSteps)의 거리가 오름차순이 아닙니다.");
                break;
            }
        }
    }
}

/// <summary>
/// [섬광탄 눈부심] 거리 단계 표(FlashbangItemDefinition.flashDistanceSteps)의 한 줄입니다.
/// 폭발에서 distance(m) 떨어진 플레이어가 받는 눈부심 유지 시간·걷어 내는 시간·진하기·전체 화면 덮개 불투명도·주변 번짐 세기와
/// 먹먹함 세기를 적습니다.
/// FlashbangFlashView가 FlashbangItemDefinition.EvaluateFlash로 섞은 값을 받아 하얀 화면에, FlashbangDeafness가 같은 값을 청각 효과에 씁니다.
/// </summary>
[System.Serializable]
public struct FlashDistanceStep
{
    [Tooltip("[섬광탄 눈부심] 이 단계가 적용되는 폭발까지의 거리(m)입니다. FlashbangItemDefinition.EvaluateFlash가 앞뒤 단계와 이 거리 비율로 값을 섞습니다.")]
    [SerializeField, Min(0f)] private float distance;

    [Tooltip("[섬광탄 눈부심] 이 거리에서 FlashbangFlashView가 하얀 화면을 최대 진하기로 유지하는 시간(초)입니다. 고개를 돌려도 화면 전체를 덮습니다. 이 시간과 걷어 내는 시간 동안 LocalSprintBlock이 달리기를 막습니다.")]
    [SerializeField, Min(0f)] private float holdSeconds;

    [Tooltip("[섬광탄 눈부심] 이 거리에서 FlashbangFlashView가 유지 시간 뒤 하얀 화면을 걷어 내는 시간(초)입니다. 유지 시간 + 이 시간이 눈부심 전체 길이입니다.")]
    [SerializeField, Min(0.01f)] private float fadeSeconds;

    [Tooltip("[섬광탄 눈부심] 이 거리에서 FlashbangFlashView가 하얀 화면을 덮는 최대 진하기(렌즈 플레어 세기, 0~1)입니다. 낮출수록 화면이 덜 하얗고 뒤가 비쳐 보입니다.")]
    [SerializeField, Range(0f, 1f)] private float peakIntensity;

    [Tooltip("[섬광탄 눈부심] 이 거리에서 FlashbangScreenWhiteout이 화면 가장자리까지 덮는 단색 하얀 화면의 최대 불투명도(0~1)입니다. 1이면 주변이 전혀 보이지 않고, 0이면 덮개 없이 렌즈 플레어만 보입니다. 아주 가까운 단계에만 씁니다. 유지·걷어 내는 시간은 플레어와 같습니다.")]
    [SerializeField, Range(0f, 1f)] private float whiteoutAlpha;

    [Tooltip("[섬광탄 눈부심] 이 거리에서 FlashbangFlashView가 렌즈 플레어의 주변 하얀 번짐(가장 큰 원)에 곱하는 세기 배율(0~1)입니다. 1이면 원래 플레어 데이터 그대로, 낮출수록 화면 주변 번짐이 옅어집니다. 가운데 작은 원은 바꾸지 않으며, 최종 진하기는 peakIntensity와 함께 곱해집니다.")]
    [SerializeField, Range(0f, 1f)] private float haloIntensity;

    [Tooltip("[섬광탄 청각] 이 거리에서 FlashbangDeafness가 게임 소리를 먹먹하게 하는 세기(0~1)입니다. 1이면 Deafened 스냅샷(저음만 남음) 그대로, 0이면 먹먹하지 않습니다. 사이 값은 귀에 고르게 들리도록 컷오프를 로그로 섞습니다(0.6 ≈ 2.3kHz, 0.35 ≈ 5.9kHz). 유지·걷어 내는 시간은 눈부심과 같습니다.")]
    [SerializeField, Range(0f, 1f)] private float deafenStrength;

    public FlashDistanceStep(float distance, float holdSeconds, float fadeSeconds, float peakIntensity, float whiteoutAlpha, float haloIntensity, float deafenStrength)
    {
        this.distance = distance;
        this.holdSeconds = holdSeconds;
        this.fadeSeconds = fadeSeconds;
        this.peakIntensity = peakIntensity;
        this.whiteoutAlpha = whiteoutAlpha;
        this.haloIntensity = haloIntensity;
        this.deafenStrength = deafenStrength;
    }

    public float Distance => distance;
    public float HoldSeconds => holdSeconds;
    public float FadeSeconds => fadeSeconds;
    public float PeakIntensity => peakIntensity;
    public float WhiteoutAlpha => whiteoutAlpha;
    public float HaloIntensity => haloIntensity;
    public float DeafenStrength => deafenStrength;

    /// <summary>
    /// 두 단계의 값을 t(0이면 a, 1이면 b) 비율로 섞은 단계를 만듭니다.
    /// </summary>
    public static FlashDistanceStep Lerp(FlashDistanceStep a, FlashDistanceStep b, float t)
    {
        return new FlashDistanceStep(
            Mathf.Lerp(a.distance, b.distance, t),
            Mathf.Lerp(a.holdSeconds, b.holdSeconds, t),
            Mathf.Lerp(a.fadeSeconds, b.fadeSeconds, t),
            Mathf.Lerp(a.peakIntensity, b.peakIntensity, t),
            Mathf.Lerp(a.whiteoutAlpha, b.whiteoutAlpha, t),
            Mathf.Lerp(a.haloIntensity, b.haloIntensity, t),
            Mathf.Lerp(a.deafenStrength, b.deafenStrength, t));
    }
}
