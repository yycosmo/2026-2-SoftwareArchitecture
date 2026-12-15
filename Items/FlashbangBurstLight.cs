using UnityEngine;

/// <summary>
/// [섬광탄 섬광] 섬광탄이 터지는 순간 실제 점광원으로 주변을 잠깐 환하게 밝혔다가 빠르게 꺼집니다.
/// 하얀 화면(FlashbangFlashView)은 폭발을 본 플레이어에게만 뜨지만, 이 빛은 근처의 모든 플레이어에게 보입니다.
/// 실행 순서: 각 클라이언트의 FlashbangItem.Render가 폭발 기록을 보고 Play 호출 → 이 컴포넌트가 Light를 켜고
/// 최대 세기를 holdSeconds 동안 유지한 뒤 duration 동안 줄여 끄고 비활성화.
/// 네트워크 상태는 쓰지 않는 로컬 연출이며, 폭발 뒤 들어온 플레이어에게는 재생하지 않습니다(FlashbangItem이 거름).
/// 섬광탄 프리팹의 자식 'Burst Light'에 붙습니다. 평소에는 Light를 꺼 둡니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Light))]
public sealed class FlashbangBurstLight : MonoBehaviour
{
    [Tooltip("[섬광탄 섬광] FlashbangBurstLight가 터지는 순간 Light에 주는 최대 세기입니다.")]
    [SerializeField, Min(0f)] private float peakIntensity = 60f;

    [Tooltip("[섬광탄 섬광] FlashbangBurstLight가 빛을 비추는 반경(m)입니다.")]
    [SerializeField, Min(0.1f)] private float range = 15f;

    [Tooltip("[섬광탄 섬광] FlashbangBurstLight가 터진 직후 최대 세기를 그대로 유지하는 시간(초)입니다. 길수록 섬광이 오래 남습니다. 유지 시간 + 꺼지는 시간은 섬광탄이 사라지기 전(FlashbangItemDefinition.despawnDelay)에 끝나야 합니다.")]
    [SerializeField, Min(0f)] private float holdSeconds = 0.12f;

    [Tooltip("[섬광탄 섬광] FlashbangBurstLight가 유지 시간 뒤 최대 세기에서 꺼질 때까지 걸리는 시간(초)입니다. 짧을수록 '번쩍'에 가깝습니다.")]
    [SerializeField, Min(0.01f)] private float duration = 0.88f;

    private Light burstLight;
    private float elapsed;
    private bool isPlaying;

    // 터진 지점입니다. 터진 뒤 섬광탄 오브젝트가 굴러가도 빛은 터진 자리에 남게 합니다.
    private Vector3 sourcePosition;

    private void Awake()
    {
        burstLight = GetComponent<Light>();
        burstLight.type = LightType.Point;
        burstLight.range = range;
        burstLight.intensity = 0f;
        burstLight.enabled = false;
    }

    /// <summary>
    /// source 위치에서 빛을 한 번 번쩍이게 합니다.
    /// </summary>
    public void Play(Vector3 source)
    {
        sourcePosition = source;
        transform.position = source;
        elapsed = 0f;
        isPlaying = true;
        burstLight.range = range;
        burstLight.intensity = peakIntensity;
        burstLight.enabled = true;
    }

    private void LateUpdate()
    {
        if (!isPlaying)
        {
            return;
        }

        transform.position = sourcePosition;
        elapsed += Time.deltaTime;

        // 터진 직후 holdSeconds 동안은 최대 세기를 유지해 섬광이 눈에 남게 합니다.
        if (elapsed <= holdSeconds)
        {
            burstLight.intensity = peakIntensity;
            return;
        }

        float remaining = 1f - Mathf.Clamp01((elapsed - holdSeconds) / duration);
        // 처음에 확 밝고 빠르게 줄어들도록 남은 비율의 제곱으로 세기를 줄입니다.
        burstLight.intensity = peakIntensity * remaining * remaining;
        if (remaining <= 0f)
        {
            isPlaying = false;
            burstLight.enabled = false;
        }
    }
}
