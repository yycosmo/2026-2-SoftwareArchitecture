using Fusion;
using UnityEngine;

/// <summary>
/// 로컬 플레이어의 이동 상태를 1인칭 카메라의 움직임으로 옮깁니다.
/// 걸음에 맞춘 머리 흔들림, 착지 시 내려앉음, 옆걸음 기울기, 달리기 시야각 확장을 담당하며
/// 이 오브젝트의 로컬 위치·회전과 Camera의 시야각, 양손으로 들 때의 1인칭 팔 높이만 바꿉니다.
/// 상호작용·조준 판정은 PlayerLook을 읽으므로 여기서 더한 오프셋은 판정에 영향을 주지 않습니다.
/// </summary>
// PlayerCamera와 같은 이유로 손에 든 아이템이 손 위치를 읽기 전에 흔들림 오프셋을 적용합니다.
[DefaultExecutionOrder(-50)]
[DisallowMultipleComponent]
[RequireComponent(typeof(Camera))]
public sealed class PlayerCameraMotion : MonoBehaviour
{
    [Header("머리 흔들림")]
    [Tooltip("걷기 속도로 걸을 때 머리가 위아래로 흔들리는 진폭(m)입니다. 속도에 비례해 커집니다.")]
    [SerializeField, Min(0f)] float bobAmplitude = 0.04f;

    [Tooltip("걷기 속도로 걸을 때 초당 걸음 수입니다. 발소리 간격에 맞춥니다.")]
    [SerializeField, Min(0.1f)] float walkStepsPerSecond = 2f;

    [Tooltip("좌우 흔들림 진폭을 상하 진폭에 대한 비율로 정합니다.")]
    [SerializeField, Min(0f)] float lateralBobRatio = 0.5f;

    [Tooltip("걷기 시작·정지 시 흔들림이 서서히 생기고 사라지는 시간(초)입니다.")]
    [SerializeField, Min(0f)] float bobFadeTime = 0.15f;

    [Tooltip("양손으로 들고 걸을 때 1인칭 팔이 머리보다 더 내려앉는 정도를 머리 흔들림 높이에 대한 비율로 정합니다.")]
    [SerializeField, Min(0f)] float twoHandArmsBobRatio = 0.5f;

    [Tooltip("리심·순간이동으로 튀는 속도를 걷기 속도의 배수로 제한합니다.")]
    [SerializeField, Min(1f)] float maxSpeedFactor = 2f;

    [Header("착지")]
    [Tooltip("세게 착지했을 때 카메라가 내려앉는 깊이(m)입니다.")]
    [SerializeField, Min(0f)] float landingDipDepth = 0.12f;

    [Tooltip("착지 후 원래 높이로 돌아오는 시간(초)입니다.")]
    [SerializeField, Min(0.01f)] float landingRecoverTime = 0.35f;

    [Tooltip("계단·경사에서 접지가 잠깐 끊기는 것을 착지로 치지 않기 위한 최소 체공 시간(초)입니다.")]
    [SerializeField, Min(0f)] float minAirTime = 0.2f;

    [Tooltip("이 낙하 속도(m/s) 이상일 때만 착지 연출을 재생합니다. 중력 -9.81 기준 3이면 약 0.45m 낙하입니다.")]
    [SerializeField, Min(0f)] float minFallSpeed = 3f;

    [Tooltip("이 낙하 속도(m/s)에서 착지 연출이 최대 깊이가 됩니다.")]
    [SerializeField, Min(0f)] float hardFallSpeed = 8f;

    [Tooltip("착지로 내려앉은 깊이 1m당 고개를 숙이는 각도(도)입니다.")]
    [SerializeField, Min(0f)] float landingPitchPerMeter = 25f;

    [Header("옆걸음 기울기")]
    [Tooltip("걷기 속도로 옆걸음할 때 화면을 기울이는 각도(도)입니다.")]
    [SerializeField, Min(0f)] float strafeTiltAngle = 0.5f;

    [Tooltip("기울기가 목표 각도를 따라가는 시간(초)입니다.")]
    [SerializeField, Min(0f)] float tiltSmoothTime = 0.12f;

    [Header("달리기 시야각")]
    [Tooltip("달릴 때 기본 시야각에 더하는 각도(도)입니다.")]
    [SerializeField, Min(0f)] float sprintFovIncrease = 8f;

    [Tooltip("시야각이 목표값을 따라가는 시간(초)입니다.")]
    [SerializeField, Min(0f)] float fovTransitionTime = 0.25f;

    [Tooltip("1인칭 팔과 손에 든 아이템을 그리는 오버레이 카메라입니다. 시야각을 이 카메라와 같게 맞춥니다.")]
    [SerializeField] Camera viewmodelCamera;

    PlayerCamera playerCamera;
    Camera cam;
    float baseFov;
    Transform viewmodelArms;
    Vector3 viewmodelArmsBasePosition;

    PlayerLook look;
    PlayerMovement movement;
    NetworkCharacterController characterController;
    PlayerStatus status;
    PlayerInventory inventory;

    float bobPhase;
    float bobCurrentAmplitude;
    float bobAmplitudeVelocity;
    float airTime;
    float maxFallSpeed;
    bool wasAirborne;
    float landingStrength;
    float landingTime;
    float tilt;
    float tiltVelocity;
    float fovVelocity;

    void Awake()
    {
        playerCamera = GetComponentInParent<PlayerCamera>();
        cam = GetComponent<Camera>();
        baseFov = cam.fieldOfView;
        FirstPersonArms arms = GetComponentInChildren<FirstPersonArms>(true);
        if (arms != null)
        {
            viewmodelArms = arms.transform;
            viewmodelArmsBasePosition = viewmodelArms.localPosition;
        }
    }

    void OnEnable()
    {
        if (playerCamera == null)
        {
            return;
        }

        playerCamera.ViewTargetChanged += HandleViewTargetChanged;
        HandleViewTargetChanged(playerCamera.ViewTarget);
    }

    void OnDisable()
    {
        if (playerCamera != null)
        {
            playerCamera.ViewTargetChanged -= HandleViewTargetChanged;
        }

        HandleViewTargetChanged(null);
        transform.localPosition = Vector3.zero;
        transform.localRotation = Quaternion.identity;
        SetFieldOfView(baseFov);
        if (viewmodelArms != null)
        {
            viewmodelArms.localPosition = viewmodelArmsBasePosition;
        }
    }

    void HandleViewTargetChanged(Transform target)
    {
        look = target != null ? target.GetComponent<PlayerLook>() : null;
        movement = target != null ? target.GetComponent<PlayerMovement>() : null;
        characterController = target != null
            ? target.GetComponent<NetworkCharacterController>()
            : null;
        status = target != null ? target.GetComponent<PlayerStatus>() : null;
        inventory = target != null ? target.GetComponent<PlayerInventory>() : null;

        bobPhase = 0f;
        bobCurrentAmplitude = 0f;
        bobAmplitudeVelocity = 0f;
        airTime = 0f;
        maxFallSpeed = 0f;
        wasAirborne = false;
        landingTime = landingRecoverTime;
        tilt = 0f;
        tiltVelocity = 0f;
    }

    void LateUpdate()
    {
        // 카메라 대상 지정 직후에는 로컬 시선이 아직 연결되지 않았을 수 있어 매 프레임 다시 판단합니다.
        bool active = look != null &&
                      movement != null &&
                      characterController != null &&
                      status != null &&
                      look.IsLocallyControlled &&
                      playerCamera.IsFirstPersonView &&
                      !status.IsDead &&
                      !status.IsBoarded;

        float deltaTime = Time.deltaTime;
        Vector3 velocity = active ? characterController.Velocity : Vector3.zero;
        Vector3 horizontalVelocity = new(velocity.x, 0f, velocity.z);
        float walkSpeed = Mathf.Max(status != null ? status.WalkSpeed : 0f, 0.01f);
        float speed = Mathf.Min(
            horizontalVelocity.magnitude,
            walkSpeed * maxSpeedFactor);
        bool grounded = active && characterController.Grounded;

        Vector3 bob = UpdateBob(
            grounded && movement.IsWalking,
            speed / walkSpeed,
            deltaTime);
        float dip = UpdateLanding(active, grounded, velocity.y, deltaTime);
        float roll = UpdateTilt(active, horizontalVelocity, walkSpeed);
        UpdateFieldOfView(active && movement.IsSprinting);

        transform.localPosition = new Vector3(bob.x, bob.y + dip, 0f);
        transform.localRotation = Quaternion.Euler(
            -dip * landingPitchPerMeter,
            0f,
            roll);

        if (viewmodelArms != null)
        {
            // 양손으로 든 물건은 팔이 머리보다 더 내려앉아 걸음마다 화면 안에서 위아래로 들썩입니다.
            float armsDip = inventory != null && inventory.IsUsingTwoHand
                ? bob.y * twoHandArmsBobRatio
                : 0f;
            viewmodelArms.localPosition = viewmodelArmsBasePosition + new Vector3(0f, armsDip, 0f);
        }
    }

    Vector3 UpdateBob(bool isBobbing, float speedRatio, float deltaTime)
    {
        if (isBobbing)
        {
            // 한 걸음이 반주기(π)가 되도록 걸음 수에 맞춰 위상을 누적합니다.
            bobPhase = Mathf.Repeat(
                bobPhase + walkStepsPerSecond * speedRatio * Mathf.PI * deltaTime,
                Mathf.PI * 2f);
        }

        // 진폭을 부드럽게 바꿔 걷기 시작·정지와 탑승·사망 전환에서 화면이 튀지 않게 합니다.
        bobCurrentAmplitude = Mathf.SmoothDamp(
            bobCurrentAmplitude,
            isBobbing ? bobAmplitude * speedRatio : 0f,
            ref bobAmplitudeVelocity,
            bobFadeTime);

        // 걸음마다 한 번씩 내려앉고(범위 -진폭~0), 좌우로는 두 걸음에 한 번 오갑니다.
        float y = bobCurrentAmplitude * 0.5f * (Mathf.Cos(2f * bobPhase) - 1f);
        float x = bobCurrentAmplitude * lateralBobRatio * Mathf.Sin(bobPhase);
        return new Vector3(x, y, 0f);
    }

    float UpdateLanding(
        bool active,
        bool grounded,
        float verticalVelocity,
        float deltaTime)
    {
        bool airborne = active && !grounded;
        if (airborne)
        {
            // 착지 틱에는 수직 속도가 이미 0이므로 공중에 있는 동안의 최대 낙하 속도를 기억합니다.
            airTime += deltaTime;
            maxFallSpeed = Mathf.Max(maxFallSpeed, -verticalVelocity);
        }
        else if (wasAirborne)
        {
            if (active && airTime >= minAirTime && maxFallSpeed >= minFallSpeed)
            {
                landingStrength = Mathf.Lerp(
                    0.4f,
                    1f,
                    Mathf.InverseLerp(minFallSpeed, hardFallSpeed, maxFallSpeed));
                landingTime = 0f;
            }

            airTime = 0f;
            maxFallSpeed = 0f;
        }

        wasAirborne = airborne;

        if (landingTime >= landingRecoverTime)
        {
            return 0f;
        }

        landingTime += deltaTime;
        float progress = Mathf.Clamp01(landingTime / landingRecoverTime);
        // 빨리 내려앉았다가 천천히 올라오도록 진행도를 앞쪽으로 당깁니다.
        float eased = 1f - (1f - progress) * (1f - progress);
        return -landingDipDepth * landingStrength * Mathf.Sin(Mathf.PI * eased);
    }

    float UpdateTilt(bool active, Vector3 horizontalVelocity, float walkSpeed)
    {
        float target = 0f;
        if (active)
        {
            // 시선 기준 오른쪽 속도만큼 그 방향으로 기울입니다.
            Vector3 viewRight =
                Quaternion.Euler(0f, look.RenderYaw, 0f) * Vector3.right;
            float lateralRatio =
                Vector3.Dot(horizontalVelocity, viewRight) / walkSpeed;
            target = -strafeTiltAngle * Mathf.Clamp(lateralRatio, -1f, 1f);
        }

        tilt = Mathf.SmoothDamp(tilt, target, ref tiltVelocity, tiltSmoothTime);
        return tilt;
    }

    void UpdateFieldOfView(bool isSprinting)
    {
        float target = baseFov + (isSprinting ? sprintFovIncrease : 0f);
        SetFieldOfView(Mathf.SmoothDamp(
            cam.fieldOfView,
            target,
            ref fovVelocity,
            fovTransitionTime));
    }

    void SetFieldOfView(float fieldOfView)
    {
        cam.fieldOfView = fieldOfView;
        if (viewmodelCamera != null)
        {
            viewmodelCamera.fieldOfView = fieldOfView;
        }
    }
}
