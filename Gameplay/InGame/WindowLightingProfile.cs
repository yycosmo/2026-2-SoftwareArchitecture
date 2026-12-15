using UnityEngine;

[CreateAssetMenu(
    fileName = "WindowLightingProfile",
    menuName = "Game/Lighting/Window Lighting Profile")]
public sealed class WindowLightingProfile : ScriptableObject
{
    private const float DefaultNoonProgress = 6f / 14f;

    [Tooltip("낮밤 진행도에 따라 적용할 창문 빛 색상입니다.")]
    [SerializeField] private Gradient lightColorByDayNightProgress =
        CreateDefaultLightColorGradient();

    [Tooltip("낮밤 진행도에 따라 적용할 최대 밝기 배율입니다.")]
    [SerializeField] private AnimationCurve intensityByDayNightProgress =
        CreateDefaultIntensityCurve();

    [Tooltip("낮밤 진행도에 따라 적용할 최대 범위 배율입니다.")]
    [SerializeField] private AnimationCurve rangeByDayNightProgress =
        CreateDefaultRangeCurve();

    [Tooltip("창문 Point Light의 최대 세기입니다.")]
    [Min(0f)]
    [SerializeField] private float maximumLightIntensity = 5f;

    [Tooltip("창문 Point Light의 최대 도달 범위입니다.")]
    [Min(0f)]
    [SerializeField] private float maximumLightRange = 16f;

    public Gradient LightColorByDayNightProgress =>
        lightColorByDayNightProgress;
    public AnimationCurve IntensityByDayNightProgress =>
        intensityByDayNightProgress;
    public AnimationCurve RangeByDayNightProgress =>
        rangeByDayNightProgress;
    public float MaximumLightIntensity => maximumLightIntensity;
    public float MaximumLightRange => maximumLightRange;

    private void OnValidate()
    {
        maximumLightIntensity = Mathf.Max(0f, maximumLightIntensity);
        maximumLightRange = Mathf.Max(0f, maximumLightRange);
        EnsureDefaults();
    }

    private void EnsureDefaults()
    {
        lightColorByDayNightProgress ??=
            CreateDefaultLightColorGradient();

        if (intensityByDayNightProgress == null ||
            intensityByDayNightProgress.length == 0)
        {
            intensityByDayNightProgress = CreateDefaultIntensityCurve();
        }

        if (rangeByDayNightProgress == null ||
            rangeByDayNightProgress.length == 0)
        {
            rangeByDayNightProgress = CreateDefaultRangeCurve();
        }
    }

    private static Gradient CreateDefaultLightColorGradient()
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(1f, 0.75f, 0.45f), 0f),
                new GradientColorKey(
                    new Color(1f, 0.98f, 0.9f),
                    DefaultNoonProgress),
                new GradientColorKey(new Color(1f, 0.4f, 0.12f), 0.8f),
                new GradientColorKey(new Color(0.35f, 0.5f, 0.8f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 1f)
            });
        return gradient;
    }

    private static AnimationCurve CreateDefaultIntensityCurve()
    {
        return new AnimationCurve(
            new Keyframe(0f, 0.6f, 0f, 0f),
            new Keyframe(DefaultNoonProgress, 1f, 0f, 0f),
            new Keyframe(0.8f, 0.65f, 0f, 0f),
            new Keyframe(1f, 0.12f, 0f, 0f));
    }

    private static AnimationCurve CreateDefaultRangeCurve()
    {
        return new AnimationCurve(
            new Keyframe(0f, 0.7f, 0f, 0f),
            new Keyframe(DefaultNoonProgress, 1f, 0f, 0f),
            new Keyframe(0.8f, 0.65f, 0f, 0f),
            new Keyframe(1f, 0.35f, 0f, 0f));
    }
}
