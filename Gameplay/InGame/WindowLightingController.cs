using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class WindowLightingController : MonoBehaviour
{
    [Header("Window Roots")]
    [Tooltip("시간 연출을 적용할 창문을 수집하는 저택 루트 목록입니다.")]
    [SerializeField] private Transform[] windowRoots;

    [Header("Time Lighting")]
    [Tooltip("시간에 따라 창문에 적용할 조명 연출값입니다.")]
    [SerializeField] private WindowLightingProfile lightingProfile;

    private IInGameClockSource clockSource;
    private WindowLightEmitter[] windowEmitters =
        System.Array.Empty<WindowLightEmitter>();

    public bool HasRequiredReferences
    {
        get
        {
            if (windowRoots == null)
            {
                return false;
            }

            if (lightingProfile == null)
            {
                return false;
            }

            for (int i = 0; i < windowRoots.Length; i++)
            {
                if (windowRoots[i] != null)
                {
                    return true;
                }
            }

            return false;
        }
    }

    private void Awake()
    {
        CacheWindowEmitters();
    }

    private void OnDisable()
    {
        UnbindClock();
    }

    private void OnValidate()
    {
        windowRoots ??= System.Array.Empty<Transform>();
    }

    public void BindClock(IInGameClockSource source)
    {
        UnbindClock();
        clockSource = source;
        if (clockSource == null || lightingProfile == null)
        {
            return;
        }

        CacheWindowEmitters();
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
        SetWindowEmittersUnlit();
    }

    private void HandleClockChanged(ClockSnapshot snapshot)
    {
        ApplyDayNightProgress(snapshot.DayNightProgress);
    }

    private void ApplyDayNightProgress(float dayNightProgress)
    {
        if (lightingProfile == null)
        {
            SetWindowEmittersUnlit();
            return;
        }

        float progress = Mathf.Clamp01(dayNightProgress);
        Color lightColor =
            lightingProfile.LightColorByDayNightProgress.Evaluate(progress);
        float intensityMultiplier = Mathf.Clamp01(
            lightingProfile.IntensityByDayNightProgress.Evaluate(progress));
        float rangeMultiplier = Mathf.Clamp01(
            lightingProfile.RangeByDayNightProgress.Evaluate(progress));
        float lightIntensity =
            lightingProfile.MaximumLightIntensity * intensityMultiplier;
        float lightRange =
            lightingProfile.MaximumLightRange * rangeMultiplier;

        for (int i = 0; i < windowEmitters.Length; i++)
        {
            WindowLightEmitter emitter = windowEmitters[i];
            if (emitter != null)
            {
                emitter.Apply(
                    lightColor,
                    lightIntensity,
                    lightRange);
            }
        }
    }

    private void CacheWindowEmitters()
    {
        windowRoots ??= System.Array.Empty<Transform>();

        List<WindowLightEmitter> collectedEmitters = new();
        for (int i = 0; i < windowRoots.Length; i++)
        {
            Transform windowRoot = windowRoots[i];
            if (windowRoot != null)
            {
                windowRoot.GetComponentsInChildren(true, collectedEmitters);
            }
        }

        HashSet<WindowLightEmitter> uniqueEmitters = new();
        List<WindowLightEmitter> validEmitters = new(collectedEmitters.Count);
        for (int i = 0; i < collectedEmitters.Count; i++)
        {
            WindowLightEmitter emitter = collectedEmitters[i];
            if (emitter != null && uniqueEmitters.Add(emitter))
            {
                validEmitters.Add(emitter);
            }
        }

        windowEmitters = validEmitters.ToArray();
    }

    private void SetWindowEmittersUnlit()
    {
        if (windowEmitters == null)
        {
            return;
        }

        for (int i = 0; i < windowEmitters.Length; i++)
        {
            WindowLightEmitter emitter = windowEmitters[i];
            if (emitter != null)
            {
                emitter.SetUnlit();
            }
        }
    }

}
