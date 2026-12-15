using UnityEngine;

/// <summary>
/// 켜진 손전등의 배터리가 바닥나기 직전에 한 번 깜빡이고, 바닥나면 원래 흐름(호스트의 고갈 소등)대로 꺼집니다.
/// 소등 시점은 바꾸지 않으므로 직접 끄기·핫바 전환·차량 탑승으로 꺼질 때는 깜빡이지 않습니다.
/// Spot Light 세기만 배율로 바꾸면 볼류메트릭 빔은 Light 세기를 따라가고(Track Realtime Changes On Light),
/// 방 먼지는 닿는 빛의 양으로 밝아지므로 함께 깜빡입니다.
/// VLB Effect Flicker는 세기를 더하는 방식(±5)이라 세기 60인 손전등에서는 깜빡임이 보이지 않아 배율로 직접 바꿉니다.
/// 배터리 잔량은 네트워크로 동기화되므로 모든 클라이언트가 같은 구간에서 각자 깜빡입니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Light))]
public sealed class FlashlightLowBatteryFlicker : MonoBehaviour
{
    [Tooltip("배터리가 바닥나기 전 이 시간(초) 동안 깜빡입니다.")]
    [SerializeField, Min(0f)] private float flickerWindowSeconds = 1.5f;

    [Tooltip("깜빡이는 동안 밝기를 새로 고르는 간격(초)입니다.")]
    [SerializeField, Min(0.01f)] private float flickerStepSeconds = 0.05f;

    [Tooltip("깜빡이는 동안 고르는 밝기 배율 범위(x~y)입니다.")]
    [SerializeField] private Vector2 flickerBrightness = new(0f, 0.6f);

    private Light spotLight;
    private ItemDurability durability;
    private float drainPerSecond;
    private float baseIntensity;
    private float appliedBrightness = 1f;
    private float nextStepTime;

    private void Awake()
    {
        spotLight = GetComponent<Light>();
        durability = GetComponentInParent<ItemDurability>();
        FlashlightItem flashlight = GetComponentInParent<FlashlightItem>();
        drainPerSecond = flashlight != null &&
                         flashlight.Definition is FlashlightItemDefinition definition
            ? definition.DurabilityDrainPerSecond
            : 0f;
        baseIntensity = spotLight.intensity;
    }

    private void OnDisable()
    {
        ApplyBrightness(1f);
    }

    private void Update()
    {
        if (!IsAboutToDeplete())
        {
            nextStepTime = 0f;
            ApplyBrightness(1f);
            return;
        }

        float now = Time.time;
        if (now >= nextStepTime)
        {
            nextStepTime = now + flickerStepSeconds;
            ApplyBrightness(Random.Range(flickerBrightness.x, flickerBrightness.y));
        }
    }

    private bool IsAboutToDeplete()
    {
        if (!spotLight.enabled ||
            durability == null ||
            !durability.HasDurability ||
            drainPerSecond <= 0f)
        {
            return false;
        }

        float remainingSeconds = durability.Normalized * durability.Max / drainPerSecond;
        return remainingSeconds <= flickerWindowSeconds;
    }

    private void ApplyBrightness(float brightness)
    {
        if (spotLight == null || Mathf.Approximately(appliedBrightness, brightness))
        {
            return;
        }

        appliedBrightness = brightness;
        spotLight.intensity = baseIntensity * brightness;
    }
}
