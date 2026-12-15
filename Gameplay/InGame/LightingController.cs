using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Scripting.APIUpdating;

public readonly struct GardenLightingSnapshot
{
    public GardenLightingSnapshot(
        bool isGarden,
        bool isNight,
        float duskProgress,
        float gardenBrightness)
    {
        IsGarden = isGarden;
        IsNight = isNight;
        DuskProgress = duskProgress;
        GardenBrightness = gardenBrightness;
    }

    public bool IsGarden { get; }
    public bool IsNight { get; }
    public float DuskProgress { get; }
    // 정원 낮(1)부터 밤(0)까지의 밝기입니다.
    public float GardenBrightness { get; }
}

[MovedFrom(true, sourceClassName: "LightingPresenter")]
public sealed class LightingController : MonoBehaviour
{
    [Header("References")]
    [Tooltip("낮밤 밝기와 회전을 적용할 태양광입니다. 비어 있으면 이 오브젝트의 Light를 우선 사용합니다.")]
    [SerializeField] private Light sunLight;
    [Tooltip("월드 태양광 연출값입니다.")]
    [SerializeField] private WorldLightingProfile lightingProfile;
    [Tooltip("정원 밤하늘 별입니다. 하늘이 어두워지는 만큼 나타납니다.")]
    [SerializeField] private ParticleSystemRenderer gardenStars;

    private ILocalCameraPort localPlayerCamera;
    private IPlayerAreaReadModel playerAreaReadModel;
    private IInGameClockSource clockSource;
    private ClockSnapshot clockSnapshot;
    private PlayerArea currentArea = PlayerArea.Garden;
    private float currentDayNightProgress;
    private AmbientMode initialAmbientMode;
    private Color initialAmbientLight;
    private Color initialAmbientSkyColor;
    private Color initialAmbientEquatorColor;
    private Color initialAmbientGroundColor;
    private float initialAmbientIntensity;
    private float initialReflectionIntensity;
    private bool initialSunEnabled;
    private Color initialSunColor;
    private float initialSunIntensity;
    private Quaternion initialSunRotation;
    private Material initialSkybox;
    private bool initialFog;
    private Color initialFogColor;
    private Material gardenSkybox;
    private float daySkyExposure;
    private MaterialPropertyBlock starsPropertyBlock;

    // 환경광을 마지막으로 정원 하늘에서 계산했을 때의 하늘 상태입니다. 실내·밤으로 바뀌면 false가 됩니다.
    private bool isEnvironmentFromGardenSky;
    private float environmentSkyExposure;
    private Quaternion environmentSunRotation;

    // 정원 하늘이 이만큼 바뀌어야 환경광과 기본 반사를 하늘에서 다시 계산합니다.
    private const float EnvironmentRefreshExposureStep = 0.02f;
    private const float EnvironmentRefreshSunAngle = 2f;

    private static readonly int SkyboxExposureId = Shader.PropertyToID("_Exposure");
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    public bool HasRequiredReferences => lightingProfile != null;

    public GardenLightingSnapshot CurrentGardenLighting { get; private set; }

    public event Action<GardenLightingSnapshot> GardenLightingChanged;

    private void Awake()
    {
        EnsureReferences();
        CaptureInitialLightingState();

        // 노출을 런타임에 바꾸므로 에셋 원본 대신 복사본에 적용합니다.
        if (lightingProfile != null && lightingProfile.DaySkybox != null)
        {
            gardenSkybox = new Material(lightingProfile.DaySkybox);
            daySkyExposure = gardenSkybox.GetFloat(SkyboxExposureId);
        }
    }

    private void OnDestroy()
    {
        Destroy(gardenSkybox);
    }

    private void OnEnable()
    {
        EnsureReferences();

        if (localPlayerCamera != null)
        {
            localPlayerCamera.ViewTargetChanged -= HandleViewTargetChanged;
            localPlayerCamera.ViewTargetChanged += HandleViewTargetChanged;
            HandleViewTargetChanged(localPlayerCamera.ViewTarget);
        }
    }

    private void OnDisable()
    {
        if (localPlayerCamera != null)
        {
            localPlayerCamera.ViewTargetChanged -= HandleViewTargetChanged;
        }

        UnbindPlayerAreaReadModel();

        UnbindClock();

        RestoreInitialLightingState();
    }

    public void BindLocalCamera(ILocalCameraPort playerCamera)
    {
        if (localPlayerCamera != null)
        {
            localPlayerCamera.ViewTargetChanged -= HandleViewTargetChanged;
        }

        UnbindPlayerAreaReadModel();
        localPlayerCamera = playerCamera;

        if (localPlayerCamera == null)
        {
            return;
        }

        localPlayerCamera.ViewTargetChanged -= HandleViewTargetChanged;
        localPlayerCamera.ViewTargetChanged += HandleViewTargetChanged;
        HandleViewTargetChanged(localPlayerCamera.ViewTarget);
        ApplyFogToSky(localPlayerCamera.RenderCamera);
    }

    public void BindClock(IInGameClockSource source)
    {
        UnbindClock();
        clockSource = source;
        if (clockSource == null)
        {
            return;
        }

        clockSource.SnapshotChanged += HandleClockChanged;
        HandleClockChanged(clockSource.Snapshot);
    }

    public void UnbindClock()
    {
        if (clockSource != null)
        {
            clockSource.SnapshotChanged -= HandleClockChanged;
        }

        clockSource = null;
        clockSnapshot = default;
    }

    private void HandleClockChanged(ClockSnapshot snapshot)
    {
        clockSnapshot = snapshot;
        ApplyLighting(snapshot.DayNightProgress);
    }

    public void UnbindLocalCamera(ILocalCameraPort playerCamera)
    {
        if (localPlayerCamera != playerCamera)
        {
            return;
        }

        localPlayerCamera.ViewTargetChanged -= HandleViewTargetChanged;
        UnbindPlayerAreaReadModel();
        Camera renderCamera = localPlayerCamera.RenderCamera;
        if (renderCamera != null)
        {
            renderCamera.clearFlags = CameraClearFlags.Skybox;
        }

        localPlayerCamera = null;
    }

    private void HandleViewTargetChanged(Transform viewTarget)
    {
        UnbindPlayerAreaReadModel();
        if (viewTarget == null)
        {
            return;
        }

        playerAreaReadModel =
            viewTarget.GetComponentInParent<IPlayerAreaReadModel>();
        if (playerAreaReadModel == null)
        {
            Debug.LogWarning(
                $"{nameof(LightingController)}: 카메라 대상에 플레이어 구역 상태가 없습니다.",
                viewTarget);
            return;
        }

        playerAreaReadModel.AreaChanged += HandlePlayerAreaChanged;
        HandlePlayerAreaChanged(playerAreaReadModel.CurrentArea);
    }

    private void HandlePlayerAreaChanged(PlayerArea area)
    {
        if (currentArea == area)
        {
            return;
        }

        currentArea = area;
        ApplyLighting(currentDayNightProgress);
    }

    private void UnbindPlayerAreaReadModel()
    {
        if (playerAreaReadModel != null)
        {
            playerAreaReadModel.AreaChanged -= HandlePlayerAreaChanged;
        }

        playerAreaReadModel = null;
    }

    private void ApplyLighting(float dayNightProgress)
    {
        if (lightingProfile == null)
        {
            return;
        }

        float progress = Mathf.Clamp01(dayNightProgress);
        float duskProgress = Mathf.Clamp01(clockSnapshot.DuskProgress);
        bool isNight = clockSnapshot.Phase == InGameTimePhase.Night;
        float gardenBrightness = isNight
            ? 0f
            : EvaluateGardenBrightness(duskProgress);

        currentDayNightProgress = progress;
        bool isGarden = currentArea.IsGarden();

        if (sunLight != null)
        {
            sunLight.enabled = isGarden && !isNight;
            // 꺼진 태양도 하늘 색조의 기준 방향이므로 회전은 항상 시간을 따릅니다.
            sunLight.transform.rotation = EvaluateSunRotation(progress);
            if (sunLight.enabled)
            {
                sunLight.color = lightingProfile.SunColor;
                sunLight.intensity = Mathf.Max(0f, initialSunIntensity * gardenBrightness);
            }
            else
            {
                // 꺼진 태양에 세기가 남아 있으면 하늘에 태양 원반이 계속 그려집니다.
                sunLight.intensity = 0f;
            }
        }

        if (isGarden && !isNight)
        {
            ApplyGardenEnvironment();
        }
        else
        {
            ApplyDarkEnvironment();
        }

        // 저택 창밖도 정원과 같은 하늘을 봅니다.
        ApplyGardenSky(gardenBrightness);
        ApplyGardenFog(isGarden && !isNight, progress);

        if (isGarden && !isNight)
        {
            RefreshEnvironmentFromGardenSky();
        }

        ApplyGardenStars(isGarden, gardenBrightness);

        CurrentGardenLighting =
            new GardenLightingSnapshot(isGarden, isNight, duskProgress, gardenBrightness);
        GardenLightingChanged?.Invoke(CurrentGardenLighting);
    }

    private void EnsureReferences()
    {
        if (sunLight == null)
        {
            sunLight = GetComponent<Light>();
        }

        if (sunLight == null && RenderSettings.sun != null)
        {
            sunLight = RenderSettings.sun;
        }

    }

    private void CaptureInitialLightingState()
    {
        initialAmbientMode = RenderSettings.ambientMode;
        initialAmbientLight = RenderSettings.ambientLight;
        initialAmbientSkyColor = RenderSettings.ambientSkyColor;
        initialAmbientEquatorColor = RenderSettings.ambientEquatorColor;
        initialAmbientGroundColor = RenderSettings.ambientGroundColor;
        initialAmbientIntensity = RenderSettings.ambientIntensity;
        initialReflectionIntensity = RenderSettings.reflectionIntensity;
        initialSkybox = RenderSettings.skybox;
        initialFog = RenderSettings.fog;
        initialFogColor = RenderSettings.fogColor;

        if (sunLight == null)
        {
            return;
        }

        initialSunEnabled = sunLight.enabled;
        initialSunColor = sunLight.color;
        initialSunIntensity = sunLight.intensity;
        initialSunRotation = sunLight.transform.rotation;
    }

    private void RestoreInitialLightingState()
    {
        RestoreGardenEnvironment();
        RenderSettings.ambientIntensity = initialAmbientIntensity;
        RenderSettings.skybox = initialSkybox;
        RenderSettings.fog = initialFog;
        RenderSettings.fogColor = initialFogColor;

        if (sunLight == null)
        {
            return;
        }

        sunLight.enabled = initialSunEnabled;
        sunLight.color = initialSunColor;
        sunLight.intensity = initialSunIntensity;
        sunLight.transform.rotation = initialSunRotation;
    }

    private void RestoreGardenEnvironment()
    {
        RenderSettings.ambientMode = initialAmbientMode;
        RenderSettings.ambientLight = initialAmbientLight;
        RenderSettings.ambientSkyColor = initialAmbientSkyColor;
        RenderSettings.ambientEquatorColor = initialAmbientEquatorColor;
        RenderSettings.ambientGroundColor = initialAmbientGroundColor;
        RenderSettings.reflectionIntensity = initialReflectionIntensity;
    }

    // 정원 낮·황혼의 환경광은 하늘에서 계산하므로, 하늘 노출이 낮아지는 만큼 함께 어두워집니다.
    private void ApplyGardenEnvironment()
    {
        RestoreGardenEnvironment();
        RenderSettings.ambientIntensity = initialAmbientIntensity;
    }

    // 하늘 노출이나 태양 방향이 바뀌었거나 실내·밤에서 막 돌아왔으면 환경광과 기본 반사를 현재 하늘에서 다시 계산합니다.
    private void RefreshEnvironmentFromGardenSky()
    {
        float exposure = gardenSkybox != null ? gardenSkybox.GetFloat(SkyboxExposureId) : 0f;
        Quaternion sunRotation = sunLight != null ? sunLight.transform.rotation : Quaternion.identity;
        if (isEnvironmentFromGardenSky &&
            Mathf.Abs(exposure - environmentSkyExposure) < EnvironmentRefreshExposureStep &&
            Quaternion.Angle(sunRotation, environmentSunRotation) < EnvironmentRefreshSunAngle)
        {
            return;
        }

        DynamicGI.UpdateEnvironment();
        isEnvironmentFromGardenSky = true;
        environmentSkyExposure = exposure;
        environmentSunRotation = sunRotation;
    }

    // 정원 하늘은 재질을 바꾸지 않고 노출만 밤 하한값까지 내려 황혼과 밤을 끊김 없이 잇습니다.
    private void ApplyGardenSky(float brightness)
    {
        if (gardenSkybox == null)
        {
            RenderSettings.skybox = initialSkybox;
            return;
        }

        gardenSkybox.SetFloat(
            SkyboxExposureId,
            Mathf.Lerp(lightingProfile.NightSkyExposure, daySkyExposure, brightness));
        RenderSettings.skybox = gardenSkybox;
    }

    // 정원 낮·황혼에는 씬의 안개를 켜고 하늘까지 그때의 안개색으로 덮습니다.
    // 밤과 저택 안은 어둠이 시야를 가리므로 안개를 끕니다.
    private void ApplyGardenFog(bool isGardenDaylight, float progress)
    {
        RenderSettings.fog = initialFog && isGardenDaylight;
        if (RenderSettings.fog)
        {
            RenderSettings.fogColor =
                lightingProfile.GardenFogColorByDayNightProgress.Evaluate(progress);
        }

        if (localPlayerCamera != null)
        {
            ApplyFogToSky(localPlayerCamera.RenderCamera);
        }
    }

    // 하늘은 무한히 멀어서 거리 안개를 적용하면 완전히 안개색이 됩니다.
    // URP 거리 안개는 스카이박스에 칠해지지 않으므로, 안개가 켜진 동안 카메라 배경을 안개색으로 그립니다.
    private static void ApplyFogToSky(Camera renderCamera)
    {
        if (renderCamera == null)
        {
            return;
        }

        renderCamera.clearFlags = RenderSettings.fog
            ? CameraClearFlags.SolidColor
            : CameraClearFlags.Skybox;
        renderCamera.backgroundColor = RenderSettings.fogColor;
    }

    // 별은 하늘 노출과 같은 밝기 커브의 반대로 나타납니다.
    private void ApplyGardenStars(bool isGarden, float brightness)
    {
        if (gardenStars == null)
        {
            return;
        }

        gardenStars.enabled = isGarden;
        if (!isGarden)
        {
            return;
        }

        starsPropertyBlock ??= new MaterialPropertyBlock();
        starsPropertyBlock.SetColor(BaseColorId, new Color(1f, 1f, 1f, 1f - brightness));
        gardenStars.SetPropertyBlock(starsPropertyBlock);
    }

    // 밤과 실내의 환경광은 프로필에 저작한 값을 그대로 씁니다.
    private void ApplyDarkEnvironment()
    {
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = lightingProfile.DarkAmbientColor;
        RenderSettings.reflectionIntensity = lightingProfile.DarkReflectionIntensity;
        isEnvironmentFromGardenSky = false;
    }

    private Quaternion EvaluateSunRotation(float progress)
    {
        Quaternion morningRotation = Quaternion.Euler(
            lightingProfile.MorningSunEulerAngles);
        Quaternion noonRotation = Quaternion.Euler(
            lightingProfile.NoonSunEulerAngles);
        Quaternion duskRotation = Quaternion.Euler(
            lightingProfile.DuskSunEulerAngles);
        float noonProgress = lightingProfile.NoonProgress;

        if (progress <= noonProgress)
        {
            float morningToNoon = Mathf.InverseLerp(0f, noonProgress, progress);
            return Quaternion.Slerp(morningRotation, noonRotation, morningToNoon);
        }

        float noonToDusk = Mathf.InverseLerp(noonProgress, 1f, progress);
        return Quaternion.Slerp(noonRotation, duskRotation, noonToDusk);
    }

    private float EvaluateGardenBrightness(float duskProgress)
    {
        AnimationCurve brightnessCurve =
            lightingProfile.GardenBrightnessByDuskProgress;
        if (brightnessCurve == null || brightnessCurve.length == 0)
        {
            return 1f - Mathf.Clamp01(duskProgress);
        }

        return Mathf.Clamp01(brightnessCurve.Evaluate(duskProgress));
    }
}
