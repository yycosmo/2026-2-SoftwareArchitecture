using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 손전등 같은 Spot Light 빛이 로컬 카메라(눈)를 가까운 거리에서 원뿔 안에 두면 렌즈 플레어를 켜고,
/// 벗어나면 끕니다. 판정은 켜짐/꺼짐뿐이고 세기는 시간으로만 오르내립니다.
/// 플레어의 모양·크기는 LensFlareComponentSRP와 데이터 에셋이 정합니다.
/// 당하는 본인 화면에만 보이는 연출이므로 네트워크 상태는 쓰지 않습니다.
/// 데스캠·관전·차량 탑승처럼 카메라가 3인칭일 때는 카메라가 플레이어의 눈이 아니므로 켜지 않습니다.
/// 포스트프로세싱이 뷰모델 오버레이 카메라에서만 돌므로, 플레어는 그 카메라가 컬링하는 Viewmodel 레이어의
/// 자식 오브젝트에 붙습니다.
/// 눈이 빔 원뿔 안에 있어도 광원을 시야 가장자리 밖으로 두면 눈부심이 아니므로, 시선 각도도 판정 조건입니다.
/// 빛이 눈까지 막힘없이 닿는지는 부모 Spot Light의 LightExposureSource(장애물 레이캐스트)로
/// 판정합니다. 가림을 판정이 맡으므로 플레어 오클루전은 쓰지 않고,
/// 전환 중 광원이 화면 가장자리를 넘어도 끊기지 않도록 화면 밖 그리기를 켭니다.
/// 손전등처럼 아이템에 달린 광원은 누군가 손에 들고(Carry) 비출 때만 판정하며, 켜진 채 바닥에 놓인 손전등은 눈부심을 만들지 않습니다.
/// 아이템이 아닌 광원은 Light가 켜져 있는 동안 판정합니다.
/// 같은 판정(IsDazzling)을 PlayerEyelids가 각 플레이어의 렌더 시선에 적용해, 빛을 받은 캐릭터가 찡그리게 합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(LensFlareComponentSRP))]
public sealed class LightDazzleFlare : MonoBehaviour
{
    [Tooltip("광원 정면에서 이 각도(도, 전체 원뿔각) 안에 눈이 있어야 눈부심이 켜집니다.")]
    [SerializeField, Range(1f, 90f)] float dazzleAngle = 12f;

    [Tooltip("눈이 광원에서 이 거리(m) 안에 있어야 눈부심이 켜집니다.")]
    [SerializeField, Min(0.1f)] float dazzleDistance = 3f;

    [Tooltip("눈이 광원을 시야 중심에서 이 각도(도, 전체 각) 안으로 보고 있어야 눈부심이 켜집니다.")]
    [SerializeField, Range(1f, 180f)] float lookAngle = 60f;

    [Tooltip("광원과 눈 사이를 막는 것으로 보는 레이어입니다.")]
    [SerializeField] LayerMask obstacleMask;

    [Tooltip("켜진 뒤 플레어가 최대 세기에 이르는 시간(초)입니다.")]
    [SerializeField, Min(0.01f)] float riseSeconds = 0.5f;

    [Tooltip("꺼진 뒤 플레어가 사라지는 시간(초)입니다.")]
    [SerializeField, Min(0.01f)] float fadeSeconds = 1f;

    static readonly List<LightDazzleFlare> active = new();

    /// <summary>켜져 있는 눈부심 광원 목록입니다. PlayerEyelids가 캐릭터 찡그림을 판정할 때 훑습니다.</summary>
    public static IReadOnlyList<LightDazzleFlare> Active => active;

    InventoryItem item;
    LightExposureSource exposureSource;
    LensFlareComponentSRP flare;
    // 화면 카메라가 바뀔 때만 PlayerCamera를 다시 찾도록 마지막으로 확인한 카메라를 기억합니다.
    Camera cachedEye;
    PlayerCamera cachedPlayerCamera;

    void Awake()
    {
        item = GetComponentInParent<InventoryItem>();
        exposureSource = GetComponentInParent<LightExposureSource>();
        flare = GetComponent<LensFlareComponentSRP>();
        flare.intensity = 0f;
    }

    void OnEnable() => active.Add(this);

    void OnDisable() => active.Remove(this);

    // 카메라가 이번 프레임 위치로 옮겨진 뒤에 판정합니다.
    void LateUpdate()
    {
        bool isDazzling = IsDazzlingEye();
        float target = isDazzling ? 1f : 0f;
        float seconds = isDazzling ? riseSeconds : fadeSeconds;
        flare.intensity = Mathf.MoveTowards(flare.intensity, target, Time.deltaTime / seconds);
    }

    bool IsDazzlingEye()
    {
        Camera eye = Camera.main;
        return eye != null &&
               IsFirstPersonEye(eye) &&
               IsDazzling(eye.transform.position, eye.transform.forward);
    }

    /// <summary>
    /// 켜진 광원(아이템이면 손에 든 것)이 눈(eyePosition)을 빔 원뿔 안 가까운 거리에 두고,
    /// 눈이 시선(eyeForward)으로 광원을 시야 안에 두고 있고, 사이가 막히지 않았을 때만 눈부심입니다.
    /// 꺼진 Light는 IsPointLit이 걸러냅니다.
    /// </summary>
    public bool IsDazzling(Vector3 eyePosition, Vector3 eyeForward)
    {
        if (item != null && (!item.IsNetworkReady || item.Location != ItemLocation.Carry))
        {
            return false;
        }

        Vector3 toEye = eyePosition - transform.position;
        return toEye.magnitude <= dazzleDistance &&
               Vector3.Angle(transform.forward, toEye) <= dazzleAngle * 0.5f &&
               Vector3.Angle(eyeForward, -toEye) <= lookAngle * 0.5f &&
               exposureSource.IsPointLit(eyePosition, obstacleMask);
    }

    // 화면 카메라가 플레이어의 1인칭 시점일 때만 눈으로 봅니다.
    // PlayerCamera가 없는 카메라는 시점을 알 수 없으므로 기존처럼 판정합니다.
    bool IsFirstPersonEye(Camera eye)
    {
        if (eye != cachedEye)
        {
            cachedEye = eye;
            cachedPlayerCamera = eye.GetComponentInParent<PlayerCamera>();
        }

        return cachedPlayerCamera == null || cachedPlayerCamera.IsFirstPersonView;
    }
}
