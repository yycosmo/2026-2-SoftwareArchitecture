using UnityEngine;

[CreateAssetMenu(
    fileName = "WorldLightingProfile",
    menuName = "Game/Lighting/World Lighting Profile")]
public sealed class WorldLightingProfile : ScriptableObject
{
    [Header("Skybox")]
    [Tooltip("정원과 저택 창밖에 쓰는 낮 스카이박스 재질입니다. 비어 있으면 씬의 스카이박스를 그대로 둡니다.")]
    [SerializeField] private Material daySkybox;

    [Tooltip("정원 밤에 낮 스카이박스에 적용할 노출값입니다. 황혼 동안 낮 노출에서 이 값까지 정원 밝기 커브를 따라 내려갑니다.")]
    [Range(0f, 1f)]
    [SerializeField] private float nightSkyExposure = 0.08f;

    [Header("Dark Environment")]
    [Tooltip("정원 밤과 저택 안의 환경광 색(Flat 모드)입니다.")]
    [ColorUsage(false, true)]
    [SerializeField] private Color darkAmbientColor = Color.black;

    [Tooltip("정원 밤과 저택 안의 반사 세기입니다.")]
    [Range(0f, 1f)]
    [SerializeField] private float darkReflectionIntensity;

    [Header("Light Transition")]
    [Tooltip("낮밤 전환 중 유지할 중립 태양광 색상입니다.")]
    [SerializeField] private Color sunColor = Color.white;

    [Tooltip("황혼 진행도에 따라 적용할 정원 밝기 배율입니다.")]
    [SerializeField] private AnimationCurve gardenBrightnessByDuskProgress =
        CreateDefaultGardenBrightnessCurve();

    [Header("Sun Rotation")]
    [Tooltip("아침에 적용할 태양광 회전값입니다.")]
    [SerializeField]
    private Vector3 morningSunEulerAngles = new(20f, -90f, 0f);

    [Tooltip("정오에 적용할 태양광 회전값입니다.")]
    [SerializeField]
    private Vector3 noonSunEulerAngles = new(65f, 0f, 0f);

    [Tooltip("황혼과 밤에 적용할 태양광 회전값입니다.")]
    [SerializeField]
    private Vector3 duskSunEulerAngles = new(15f, 90f, 0f);

    [Tooltip("낮밤 진행도에서 정오에 해당하는 지점입니다.")]
    [Range(0.01f, 0.99f)]
    [SerializeField] private float noonProgress = 6f / 14f;

    [Header("Garden Fog")]
    [Tooltip("정원 낮·황혼의 안개 색입니다. 하늘도 이 색으로 덮입니다. 밤이 시작되면 안개가 꺼지고 하늘이 보이므로, 끝 색은 밤하늘과 비슷하게 둬야 넘어갈 때 튀지 않습니다. 안개 방식과 거리는 씬 Lighting 설정의 Fog 값을 쓰고, 밤과 저택 안에서는 안개를 끕니다.")]
    [SerializeField] private Gradient gardenFogColorByDayNightProgress = new();

    public Material DaySkybox => daySkybox;
    public float NightSkyExposure => nightSkyExposure;
    public Color DarkAmbientColor => darkAmbientColor;
    public float DarkReflectionIntensity => darkReflectionIntensity;
    public Color SunColor => sunColor;
    public AnimationCurve GardenBrightnessByDuskProgress =>
        gardenBrightnessByDuskProgress;
    public Vector3 MorningSunEulerAngles => morningSunEulerAngles;
    public Vector3 NoonSunEulerAngles => noonSunEulerAngles;
    public Vector3 DuskSunEulerAngles => duskSunEulerAngles;
    public float NoonProgress => noonProgress;
    public Gradient GardenFogColorByDayNightProgress =>
        gardenFogColorByDayNightProgress;

    private void OnValidate()
    {
        noonProgress = Mathf.Clamp(noonProgress, 0.01f, 0.99f);

        if (gardenBrightnessByDuskProgress == null ||
            gardenBrightnessByDuskProgress.length == 0)
        {
            gardenBrightnessByDuskProgress =
                CreateDefaultGardenBrightnessCurve();
        }
    }

    private static AnimationCurve CreateDefaultGardenBrightnessCurve()
    {
        return AnimationCurve.EaseInOut(0f, 1f, 1f, 0f);
    }
}
