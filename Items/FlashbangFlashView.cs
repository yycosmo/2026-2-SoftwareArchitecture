using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// [섬광탄 눈부심] 섬광탄이 터지는 순간 그 지점을 보고 있던 로컬 플레이어 화면을 한 번에 하얗게 덮고,
/// 정해진 시간 동안 유지한 뒤 걷어 냅니다.
/// 손전등 눈부심(LightDazzleFlare)과 같은 렌즈 플레어 데이터(FlashlightLensFlare)의 커다란 흰 원으로 화면을 덮습니다.
/// 실행 순서: 호스트의 FlashbangItem이 폭발을 기록 → 각 클라이언트의 FlashbangItem.Render가 Play 호출
/// → 폭발 순간 한 번만 판정(1인칭·거리·시선 각도·벽 가림) → 통과하면 거리에 맞는 최대 진하기로 즉시 올림
/// → 유지하는 동안 플레어를 카메라 정면에 붙여 고개를 돌려도 화면 전체를 덮음 → 유지 시간 뒤 걷어 내고 스스로 사라짐.
/// 멀리서 본 플레이어일수록 덜 하얗고 유지·걷어 내는 시간이 짧아지며, 화면 주변의 하얀 번짐도 옅어집니다.
/// 아주 가까이에서 본 플레이어는 FlashbangScreenWhiteout이 화면 가장자리까지 하얗게 덮어 주변도 보이지 않습니다.
/// 거리별 수치는 FlashbangItemDefinition의 거리 단계 표(flashDistanceSteps)가 정합니다.
/// 재생을 시작하면 섬광탄 오브젝트에서 떼어 내므로, 섬광탄이 먼저 디스폰돼도 하얀 화면이 끊기지 않습니다.
/// 하얀 화면이 떠 있는 동안은 LocalSprintBlock으로 로컬 플레이어의 달리기도 막습니다.
/// 당하는 본인 화면에만 보이는 연출이므로 네트워크 상태는 쓰지 않습니다.
/// 포스트프로세싱이 뷰모델 오버레이 카메라에서만 돌므로 이 오브젝트는 Viewmodel 레이어에 둡니다(손전등과 같은 이유).
/// 가림은 판정(Linecast)이 맡으므로 플레어 오클루전은 끄고, 화면 밖 그리기를 켭니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(LensFlareComponentSRP))]
public sealed class FlashbangFlashView : MonoBehaviour
{
    // 하얀 화면을 유지하는 동안 플레어를 둘 카메라 정면 거리(m)입니다. 플레어가 화면 가운데에 오도록 카메라 근평면보다 충분히 앞에 둡니다.
    private const float ScreenAnchorDistance = 1f;

    [Tooltip("[섬광탄 눈부심] 아주 가까이에서 맞았을 때 FlashbangScreenWhiteout이 화면 전체를 덮는 Canvas의 정렬 순서입니다. HUD보다 크고 ESC 패널(PauseMenuUI, 100)보다 작게 두어 HUD까지 덮되 ESC 메뉴는 가리지 않습니다.")]
    [SerializeField] private int whiteoutSortingOrder = 50;

    private LensFlareComponentSRP flare;

    // 손전등과 함께 쓰는 플레어 데이터(FlashlightLensFlare)를 건드리지 않도록, 재생할 때 만들어 이 플레어에만 끼우는 복사본입니다.
    // 이 복사본의 주변 번짐 원 세기만 거리에 맞게 바꾸고, 이 오브젝트가 사라질 때 함께 없앱니다.
    private LensFlareDataSRP runtimeFlareData;

    // 이번 눈부심의 최대 진하기입니다. 거리 단계 표(FlashDistanceStep.PeakIntensity)에서 거리에 맞게 구합니다.
    private float peakIntensity = 1f;

    // 이번 눈부심에서 화면 전체 하얀 덮개의 최대 불투명도입니다. 거리 단계 표(FlashDistanceStep.WhiteoutAlpha)에서 구하며, 0이면 덮개를 만들지 않습니다.
    private float peakWhiteoutAlpha;
    private FlashbangScreenWhiteout whiteout;
    private float holdSeconds;
    private float fadeSeconds;
    private float elapsed;
    private bool isPlaying;

    // 화면 카메라가 바뀔 때만 PlayerCamera를 다시 찾도록 마지막으로 확인한 카메라를 기억합니다.
    private Camera cachedEye;
    private PlayerCamera cachedPlayerCamera;

    private void Awake()
    {
        flare = GetComponent<LensFlareComponentSRP>();
        flare.intensity = 0f;
    }

    /// <summary>
    /// 폭발 순간 로컬 플레이어가 폭발 지점(source)을 보고 있었는지 한 번 판정하고, 보고 있었으면 하얀 화면을 재생합니다.
    /// 1인칭 시점이어야 하고, 거리·시선 각도·벽 가림 판정은 FlashbangItemDefinition.TryGetGlare가 합니다.
    /// 유지·걷어 내는 시간과 진하기는 그 판정이 돌려준 거리 단계(EvaluateFlash)를 쓰며,
    /// 멀리서 볼수록 덜 하얗고 빨리 풀립니다. 재생했으면 true를 돌려줍니다.
    /// </summary>
    public bool Play(Vector3 source, FlashbangItemDefinition settings)
    {
        Camera eye = Camera.main;
        if (isPlaying ||
            settings == null ||
            eye == null ||
            !IsFirstPersonEye(eye) ||
            !settings.TryGetGlare(eye.transform.position, eye.transform.forward, source, out FlashDistanceStep step))
        {
            return false;
        }

        // 가까울수록 진하고 오래, 멀수록 옅고 짧게 덮입니다.
        peakIntensity = Mathf.Clamp01(step.PeakIntensity);
        peakWhiteoutAlpha = Mathf.Clamp01(step.WhiteoutAlpha);
        holdSeconds = Mathf.Max(0f, step.HoldSeconds);
        fadeSeconds = Mathf.Max(0.01f, step.FadeSeconds);
        elapsed = 0f;
        isPlaying = true;

        // 가까울수록 화면 주변의 하얀 번짐을 진하게, 멀수록 옅게 합니다.
        ApplyHaloIntensity(step.HaloIntensity);

        // [달리기 제한] 눈이 부신 동안(유지 + 걷어 내는 시간)은 달리지 못합니다.
        LocalSprintBlock.BlockFor(holdSeconds + fadeSeconds);

        // 섬광탄은 터진 뒤 곧 디스폰되므로, 하얀 화면이 끝날 때까지 남도록 루트 오브젝트로 떼어 냅니다.
        transform.SetParent(null, true);
        AnchorToScreen();
        // 아주 가까이에서 맞았으면 플레어 원이 못 덮는 화면 가장자리까지 하얗게 덮도록 전체 화면 덮개를 만듭니다.
        // 이 오브젝트의 자식으로 만들어, 눈부심이 끝나 이 오브젝트가 사라질 때 함께 사라지게 합니다.
        if (peakWhiteoutAlpha > 0f && whiteout == null)
        {
            whiteout = FlashbangScreenWhiteout.Create(transform, whiteoutSortingOrder);
        }

        // "팡" 하고 터지는 순간 바로 최대 세기로 덮습니다.
        ApplyStrength(1f);
        return true;
    }

    // 카메라가 이번 프레임 위치로 옮겨진 뒤 플레어 위치와 세기를 정합니다.
    private void LateUpdate()
    {
        if (!isPlaying)
        {
            return;
        }

        AnchorToScreen();
        elapsed += Time.deltaTime;
        if (elapsed <= holdSeconds)
        {
            ApplyStrength(1f);
            return;
        }

        float fadeProgress = (elapsed - holdSeconds) / fadeSeconds;
        ApplyStrength(Mathf.Clamp01(1f - fadeProgress));
        if (fadeProgress >= 1f)
        {
            isPlaying = false;
            // 떼어 낸 뒤라 섬광탄과 함께 정리되지 않으므로 스스로 없앱니다.
            Destroy(gameObject);
        }
    }

    private void OnDestroy()
    {
        // 재생할 때 만든 플레어 데이터 복사본은 에셋이 아니라서 직접 없애야 메모리에 남지 않습니다.
        if (runtimeFlareData != null)
        {
            Destroy(runtimeFlareData);
        }
    }

    /// <summary>
    /// 플레어 데이터를 이 플레어 전용 복사본으로 바꾼 뒤, 주변 번짐 원(요소 중 가장 큰 원)의 세기를 원래 값의 haloIntensity배로 정합니다.
    /// 가운데 작은 원은 그대로 두므로, 플레어 전체 진하기(PeakIntensity)와 따로 주변 번짐만 거리별로 진하기를 바꿀 수 있습니다.
    /// </summary>
    private void ApplyHaloIntensity(float haloIntensity)
    {
        LensFlareDataSRP sourceData = flare.lensFlareData;
        if (sourceData == null || sourceData.elements == null || sourceData.elements.Length == 0)
        {
            return;
        }

        if (runtimeFlareData == null)
        {
            runtimeFlareData = Instantiate(sourceData);
            flare.lensFlareData = runtimeFlareData;
        }

        // 화면을 넓게 덮어 번져 보이는 원은 크기(uniformScale)가 가장 큰 요소입니다.
        LensFlareDataElementSRP halo = null;
        foreach (LensFlareDataElementSRP element in runtimeFlareData.elements)
        {
            if (element != null && (halo == null || element.uniformScale > halo.uniformScale))
            {
                halo = element;
            }
        }

        if (halo != null)
        {
            // 복사 직후 값이 원래 데이터의 세기이므로, 재생마다 한 번만 배율을 곱합니다(이 오브젝트는 한 번 재생하고 사라집니다).
            halo.localIntensity *= Mathf.Max(0f, haloIntensity);
        }
    }

    // 유지 중이면 1, 걷어 내는 동안 1 → 0으로 줄어드는 비율(strength)을 플레어와 전체 화면 덮개에 같이 적용합니다.
    private void ApplyStrength(float strength)
    {
        flare.intensity = peakIntensity * strength;
        if (whiteout != null)
        {
            whiteout.SetAlpha(peakWhiteoutAlpha * strength);
        }
    }

    // 플레어를 카메라 정면에 두어, 고개를 돌려도 흰 원이 화면 가운데에서 화면 전체를 덮게 합니다.
    private void AnchorToScreen()
    {
        Camera eye = Camera.main;
        if (eye == null)
        {
            return;
        }

        Transform eyeTransform = eye.transform;
        transform.position = eyeTransform.position + eyeTransform.forward * ScreenAnchorDistance;
    }

    // 화면 카메라가 플레이어의 1인칭 시점일 때만 눈으로 봅니다(LightDazzleFlare와 같은 규칙).
    // 데스캠·관전·차량 탑승처럼 3인칭이면 눈부시지 않습니다. PlayerCamera가 없는 카메라는 시점을 알 수 없으므로 판정합니다.
    private bool IsFirstPersonEye(Camera eye)
    {
        if (eye != cachedEye)
        {
            cachedEye = eye;
            cachedPlayerCamera = eye.GetComponentInParent<PlayerCamera>();
        }

        return cachedPlayerCamera == null || cachedPlayerCamera.IsFirstPersonView;
    }
}
