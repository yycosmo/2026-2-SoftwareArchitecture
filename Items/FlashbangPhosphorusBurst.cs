using UnityEngine;

/// <summary>
/// [섬광탄 백린 파티클] 섬광탄이 터지는 순간 밝은 하얀 불똥이 위·바깥으로 튀어 빛 꼬리를 남기며 천천히 떨어지고,
/// 바닥·벽에 닿은 자리에 잔불이 잠깐 남았다가 꺼지는 보이기만 하는 연출입니다. 근처의 모든 플레이어에게 보입니다.
/// 실행 순서: 각 클라이언트의 FlashbangItem.Render가 폭발 기록을 보고 Play 호출
/// → 이 오브젝트를 섬광탄에서 떼어 내 터진 자리에 두고 파티클(자식 포함)을 재생
/// → 가장 오래 남는 파티클이 끝날 시간이 지나면 스스로 사라짐.
/// 파티클 구성(불똥·잔불)은 Tools/Items/Build Flashbang Phosphorus(FlashbangPhosphorusBuilder)가 만들고,
/// 개수·속도·지속 시간은 각 ParticleSystem Inspector에서 조절합니다.
/// 섬광탄은 터진 뒤 곧 디스폰되므로 재생할 때 떼어 내, 섬광탄이 먼저 사라져도 파티클이 끊기지 않게 합니다.
/// 네트워크 상태는 쓰지 않는 로컬 연출이며, 폭발 뒤 들어온 플레이어에게는 재생하지 않습니다(FlashbangItem이 거름).
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(ParticleSystem))]
public sealed class FlashbangPhosphorusBurst : MonoBehaviour
{
    [Tooltip("[섬광탄 백린 파티클] FlashbangPhosphorusBurst가 재생 뒤 스스로 사라지기까지 자동 계산한 시간(가장 오래 남는 파티클 기준)에 더하는 여유 시간(초)입니다. 잔불이 끝나기 전에 잘리면 늘립니다.")]
    [SerializeField, Min(0f)] private float cleanupPaddingSeconds = 0.5f;

    private ParticleSystem rootSystem;
    private bool hasPlayed;

    private void Awake()
    {
        rootSystem = GetComponent<ParticleSystem>();
    }

    /// <summary>
    /// source 위치에서 백린 파티클을 한 번 터뜨립니다. 한 오브젝트는 한 번만 재생하고 끝나면 스스로 사라집니다.
    /// </summary>
    public void Play(Vector3 source)
    {
        if (hasPlayed || rootSystem == null)
        {
            return;
        }

        hasPlayed = true;

        // 섬광탄이 디스폰돼도 파티클이 끝까지 남도록 루트로 떼어 내고, 섬광탄이 굴러간 방향과 관계없이 위를 향하게 둡니다.
        transform.SetParent(null, true);
        transform.SetPositionAndRotation(source, Quaternion.identity);

        // 자식(잔불 서브 이미터)까지 함께 재생합니다.
        rootSystem.Play(true);
        Destroy(gameObject, CalculateLifetimeSeconds() + cleanupPaddingSeconds);
    }

    // 모든 ParticleSystem의 '방출 시간 + 최대 수명'을 이어 붙여, 가장 늦게 끝나는 파티클 시간을 어림합니다.
    // 서브 이미터는 부모 파티클이 살아 있는 동안 생기므로, 부모 수명에 자기 수명을 더해 계산합니다.
    private float CalculateLifetimeSeconds()
    {
        ParticleSystem.MainModule rootMain = rootSystem.main;
        float rootEnd = rootMain.duration + rootMain.startLifetime.constantMax;
        float longest = rootEnd;

        foreach (ParticleSystem system in GetComponentsInChildren<ParticleSystem>(true))
        {
            if (system == rootSystem)
            {
                continue;
            }

            ParticleSystem.MainModule main = system.main;
            float childEnd = rootEnd + main.duration + main.startLifetime.constantMax;
            longest = Mathf.Max(longest, childEnd);
        }

        return longest;
    }
}
