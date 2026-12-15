using UnityEngine;

/// <summary>
/// PlayerCamera의 3인칭 궤도 시점(관전, 차량 탑승, 데스캠)에서 조정하는 값을 모은 설정입니다.
/// 1인칭 연출, 시선 감도, 최대 상하 각도는 그 값을 쓰는 각 컴포넌트가 소유하므로 여기에 두지 않습니다.
/// </summary>
[CreateAssetMenu(
    fileName = "OrbitCameraSettings",
    menuName = "Game/Camera/Orbit Camera Settings")]
public sealed class OrbitCameraSettings : ScriptableObject
{
    private const float MaximumStartPitch = 89f;

    [Header("관전 시점")]
    [Tooltip("관전 대상의 머리에서 카메라까지의 거리(m)입니다.")]
    [Min(0f)]
    [SerializeField] private float spectatorDistance = 3f;

    [Tooltip("관전 대상으로 전환했을 때 등 뒤에서 내려다보며 시작하는 각도(도)입니다.")]
    [Range(0f, MaximumStartPitch)]
    [SerializeField] private float spectatorStartPitch = 15f;

    [Header("차량 탑승")]
    [Tooltip("차량 탑승처럼 로컬 플레이어 자신을 궤도로 볼 때 머리에서 카메라까지의 거리(m)입니다.")]
    [Min(0f)]
    [SerializeField] private float localOrbitDistance = 6f;

    [Tooltip("차량 탑승처럼 로컬 플레이어 자신을 궤도로 볼 때 시작 상하 시선 각도(도)입니다. 클수록 위에서 내려다봅니다.")]
    [Range(0f, PlayerLook.MaximumPitch)]
    [SerializeField] private float localOrbitStartPitch = PlayerLook.MaximumPitch;

    [Tooltip("차량 탑승처럼 로컬 플레이어 자신을 궤도로 볼 때 내릴 수 있는 최소 상하 시선 각도(도)입니다. " +
             "이보다 올려다보면 카메라가 눈높이 아래로 내려가 차체 아래나 땅속으로 들어가므로 막습니다.")]
    [Range(-PlayerLook.MaximumPitch, PlayerLook.MaximumPitch)]
    [SerializeField] private float localOrbitMinPitch = 5f;

    [Header("공통")]
    [Tooltip("궤도 카메라가 뚫고 지나가지 못하는 레이어입니다. 관전, 차량 탑승, 데스캠이 함께 사용합니다.")]
    [SerializeField] private LayerMask obstructionMask = 1;

    [Header("데스캠")]
    [Tooltip("사망 후 내 래그돌을 3인칭으로 비추다가 아군 관전으로 넘어가기까지의 시간(초)입니다. 0이면 바로 관전합니다.")]
    [Min(0f)]
    [SerializeField] private float deathCameraDuration = 3f;

    [Tooltip("사망한 내 래그돌 몸통에서 카메라까지의 거리(m)입니다.")]
    [Min(0f)]
    [SerializeField] private float deathCameraDistance = 4f;

    [Tooltip("데스캠이 시작할 때 내려다보는 각도(도)입니다.")]
    [Range(0f, MaximumStartPitch)]
    [SerializeField] private float deathCameraStartPitch = 35f;

    [Tooltip("래그돌 몸통보다 얼마나 위를 궤도의 중심으로 삼을지 정하는 높이(m)입니다.")]
    [Min(0f)]
    [SerializeField] private float deathCameraFocusHeight = 0.3f;

    public float SpectatorDistance => spectatorDistance;
    public float SpectatorStartPitch => spectatorStartPitch;
    public float LocalOrbitDistance => localOrbitDistance;
    public float LocalOrbitStartPitch => localOrbitStartPitch;
    public float LocalOrbitMinPitch => localOrbitMinPitch;
    public LayerMask ObstructionMask => obstructionMask;
    public float DeathCameraDuration => deathCameraDuration;
    public float DeathCameraDistance => deathCameraDistance;
    public float DeathCameraStartPitch => deathCameraStartPitch;
    public float DeathCameraFocusHeight => deathCameraFocusHeight;

    private void OnValidate()
    {
        spectatorDistance = Mathf.Max(0f, spectatorDistance);
        spectatorStartPitch = Mathf.Clamp(spectatorStartPitch, 0f, MaximumStartPitch);
        localOrbitDistance = Mathf.Max(0f, localOrbitDistance);
        localOrbitStartPitch = Mathf.Clamp(localOrbitStartPitch, 0f, PlayerLook.MaximumPitch);
        localOrbitMinPitch = Mathf.Clamp(
            localOrbitMinPitch,
            -PlayerLook.MaximumPitch,
            PlayerLook.MaximumPitch);
        deathCameraDuration = Mathf.Max(0f, deathCameraDuration);
        deathCameraDistance = Mathf.Max(0f, deathCameraDistance);
        deathCameraStartPitch = Mathf.Clamp(deathCameraStartPitch, 0f, MaximumStartPitch);
        deathCameraFocusHeight = Mathf.Max(0f, deathCameraFocusHeight);
    }
}
