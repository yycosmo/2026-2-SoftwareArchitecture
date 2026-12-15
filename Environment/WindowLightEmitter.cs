using UnityEngine;
using UnityEngine.Serialization;

[DisallowMultipleComponent]
public sealed class WindowLightEmitter : MonoBehaviour
{
    [Header("References")]
    [Tooltip("창문 가까운 공간을 밝히는 자식 Point Light입니다.")]
    [FormerlySerializedAs("windowLight")]
    [SerializeField] private Light pointLight;

    private void Reset()
    {
        EnsureReferences();
        SetUnlit();
    }

    private void Awake()
    {
        EnsureReferences();
        SetUnlit();
    }

    private void OnDisable()
    {
        SetUnlit();
    }

    private void OnValidate()
    {
        EnsureReferences();
    }

    internal void Apply(
        Color lightColor,
        float lightIntensity,
        float lightRange)
    {
        if (pointLight == null)
        {
            return;
        }

        float intensity = Mathf.Max(0f, lightIntensity);
        float range = Mathf.Max(0f, lightRange);
        pointLight.color = lightColor;
        pointLight.intensity = intensity;
        pointLight.range = Mathf.Max(0.01f, range);
        pointLight.enabled =
            intensity > Mathf.Epsilon &&
            range > Mathf.Epsilon;
    }

    internal void SetUnlit()
    {
        if (pointLight == null)
        {
            return;
        }

        pointLight.enabled = false;
        pointLight.intensity = 0f;
    }

    private void EnsureReferences()
    {
        pointLight ??= GetComponentInChildren<Light>(true);
    }
}
