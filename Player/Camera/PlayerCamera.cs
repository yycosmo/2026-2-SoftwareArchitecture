using System;
using UnityEngine;

// 1인칭 팔이 카메라 자식이므로, 손에 든 아이템이 LateUpdate에서 손 위치를 읽기 전에 이번 프레임 카메라 포즈를 잡아야 합니다.
[DefaultExecutionOrder(-50)]
[DisallowMultipleComponent]
public sealed class PlayerCamera : MonoBehaviour, ILocalCameraPort
{
    const float SpectatorCollisionRadius = 0.2f;
    // 데스캠 벽 판정에서 내 래그돌 콜라이더를 걸러내야 하므로 부딪힌 충돌체를 여러 개 받습니다.
    const int MaxObstructionHits = 16;

    enum ViewMode
    {
        FirstPerson,
        Orbit,
        DeathOrbit
    }

    [Header("궤도 시점")]
    [Tooltip("관전·데스캠 중 시점을 돌릴 입력을 읽을 시선 컨트롤러입니다.")]
    [SerializeField] LocalLookController lookInput;

    [Tooltip("관전·차량 탑승·데스캠 궤도의 거리, 각도, 벽 판정 레이어와 데스캠 시간을 정한 설정입니다. 비워 두면 기본값으로 동작합니다.")]
    [SerializeField] OrbitCameraSettings orbitSettings;

    // orbitSettings를 연결하지 않았을 때 대신 쓰는 기본값 인스턴스입니다. 처음 필요할 때 한 번만 만듭니다.
    OrbitCameraSettings fallbackOrbitSettings;
    Camera cam;
    Transform targetPos;
    PlayerLook targetLook;
    PlayerGrabView targetGrabView;
    PlayerFirstPersonPresentation targetPresentation;
    Transform deathCameraFocus;
    // 차량 탑승 궤도에서 차체로 보는 오브젝트와 그 아래 콜라이더입니다. 차량 탑승 궤도가 아니면 null입니다.
    Transform orbitVehicle;
    Collider[] orbitVehicleColliders = Array.Empty<Collider>();
    ViewMode viewMode;
    float orbitYaw;
    float orbitPitch;
    readonly RaycastHit[] obstructionHits = new RaycastHit[MaxObstructionHits];

    // [로비 컴퓨터] 1인칭 시점 대신 옮겨 갈 시점(모니터 앞)입니다. null이면 포커스를 쓰지 않습니다.
    Transform focusViewPoint;
    // 0이면 1인칭 시점, 1이면 포커스 시점입니다. 줌인·줌아웃 중에는 그 사이 값이며 SmoothStep으로 섞습니다.
    float focusWeight;
    // 줌인 중이면 1, 줌아웃 중이면 0입니다. 줌아웃이 끝나면 포커스를 해제합니다.
    float focusTargetWeight;
    float focusBlendSeconds;

    /// <summary>
    /// 현재 카메라가 비추는 플레이어 또는 관전 대상입니다.
    /// </summary>
    public Transform ViewTarget => targetPos;
    public Camera RenderCamera => cam;

    // 뷰모델 오버레이는 베이스 카메라의 자식이므로 계층으로 같은 화면인지 판단합니다.
    public bool IsViewCamera(Camera camera) =>
        cam != null &&
        camera != null &&
        camera.transform.IsChildOf(cam.transform);

    /// <summary>
    /// 대상의 눈 위치에서 1인칭으로 보는 중인지 여부입니다. 관전 궤도 시점이면 false입니다.
    /// 컴퓨터 포커스 중에도 false라서 1인칭 팔(FirstPersonArms)과 머리 흔들림(PlayerCameraMotion)이 꺼집니다.
    /// </summary>
    public bool IsFirstPersonView =>
        targetPos != null && viewMode == ViewMode.FirstPerson && !IsFocused;

    /// <summary>
    /// [로비 컴퓨터] 모니터 앞 시점으로 줌인해 있거나 줌인·줌아웃 중인지 여부입니다.
    /// </summary>
    public bool IsFocused => focusViewPoint != null;

    /// <summary>
    /// 사망 후 데스캠으로 내 래그돌을 비추는 시간(초)입니다. 관전 전환 시점은 SpectatorController가 이 값으로 정합니다.
    /// </summary>
    public float DeathCameraDuration => OrbitSettings.DeathCameraDuration;

    public event Action<Transform> ViewTargetChanged;

    OrbitCameraSettings OrbitSettings
    {
        get
        {
            if (orbitSettings != null)
            {
                return orbitSettings;
            }

            if (fallbackOrbitSettings == null)
            {
                // 설정을 연결하지 않은 씬에서도 궤도 시점이 멈추지 않도록 기본값으로 동작합니다.
                fallbackOrbitSettings =
                    ScriptableObject.CreateInstance<OrbitCameraSettings>();
                Debug.LogWarning(
                    $"{nameof(PlayerCamera)}: 궤도 카메라 설정이 연결되지 않아 기본값을 사용합니다.",
                    this);
            }

            return fallbackOrbitSettings;
        }
    }

    void Awake()
    {
        // 셰이크·머리 흔들림 오프셋이 자식 Transform에 쌓이므로 실제 Camera는 자식에서 찾습니다.
        cam = GetComponentInChildren<Camera>(true);
    }

    private void OnDisable()
    {
        ClearTarget();
    }

    private void OnDestroy()
    {
        // 런타임에 만든 기본값 인스턴스는 에셋이 아니므로 직접 해제합니다.
        if (fallbackOrbitSettings != null)
        {
            Destroy(fallbackOrbitSettings);
        }
    }

    /// <summary>
    /// 카메라가 대상의 눈 위치와 시선을 그대로 따라가게 합니다.
    /// </summary>
    /// <param name="target">시점을 빌릴 플레이어 루트 Transform입니다.</param>
    public void SetTarget(Transform target) => SetTarget(target, ViewMode.FirstPerson, null);

    /// <summary>
    /// 카메라가 대상의 등 뒤에서 시작해 머리를 중심으로 돌며 따라가게 합니다.
    /// </summary>
    /// <param name="target">관전할 플레이어 루트 Transform입니다.</param>
    public void SetSpectatorTarget(Transform target) => SetTarget(target, ViewMode.Orbit, null);

    /// <summary>
    /// 차량에 탄 대상의 머리를 중심으로 돌며 따라가되, 카메라가 차체 안으로 들어가지 않게 합니다.
    /// </summary>
    /// <param name="target">차량에 탄 플레이어 루트 Transform입니다.</param>
    /// <param name="vehicle">아래 콜라이더를 차체로 볼 차량 Transform입니다. null이면 SetSpectatorTarget과 같습니다.</param>
    public void SetVehicleTarget(Transform target, Transform vehicle) =>
        SetTarget(target, ViewMode.Orbit, vehicle);

    /// <summary>
    /// 카메라가 대상의 등 뒤 위쪽에서 시작해 쓰러진 래그돌 몸통을 중심으로 돌며 따라가게 합니다.
    /// </summary>
    /// <param name="target">사망한 플레이어 루트 Transform입니다.</param>
    public void SetDeathCameraTarget(Transform target) => SetTarget(target, ViewMode.DeathOrbit, null);

    /// <summary>
    /// [로비 컴퓨터] 로컬 플레이어를 1인칭으로 비추는 중일 때 카메라를 viewPoint 위치·방향으로 blendSeconds 동안 옮깁니다.
    /// 관전·차량·데스캠 시점이거나 다른 플레이어를 비추는 중이면 옮기지 않고 false를 반환합니다.
    /// </summary>
    public bool BeginFocus(Transform viewPoint, float blendSeconds)
    {
        if (viewPoint == null ||
            targetPos == null ||
            targetLook == null ||
            viewMode != ViewMode.FirstPerson ||
            !targetLook.IsLocallyControlled)
        {
            return false;
        }

        focusViewPoint = viewPoint;
        focusTargetWeight = 1f;
        focusBlendSeconds = Mathf.Max(0f, blendSeconds);
        if (focusBlendSeconds <= 0f)
        {
            focusWeight = 1f;
        }

        return true;
    }

    /// <summary>
    /// [로비 컴퓨터] BeginFocus로 옮긴 카메라를 blendSeconds 동안 1인칭 시점으로 되돌리고, 다 돌아오면 포커스를 해제합니다.
    /// </summary>
    public void EndFocus(float blendSeconds)
    {
        if (focusViewPoint == null)
        {
            return;
        }

        focusTargetWeight = 0f;
        focusBlendSeconds = Mathf.Max(0f, blendSeconds);
        if (focusBlendSeconds <= 0f)
        {
            ResetFocus();
        }
    }

    public void ClearTarget()
    {
        bool hadTarget = targetPos != null;
        // 비출 대상이 사라지면 컴퓨터 포커스도 의미가 없으므로 즉시 해제합니다.
        ResetFocus();
        ReleaseTargetPresentation();
        targetPos = null;
        targetLook = null;
        targetGrabView = null;
        deathCameraFocus = null;
        SetOrbitVehicle(null);
        viewMode = ViewMode.FirstPerson;

        if (hadTarget)
        {
            ViewTargetChanged?.Invoke(null);
        }
    }

    private void LateUpdate()
    {
        if (cam == null ||
            targetPos == null ||
            !cam.isActiveAndEnabled)
        {
            return;
        }

        UpdateFocusWeight(Time.deltaTime);

        if (viewMode != ViewMode.FirstPerson &&
            !TrySyncOrbitToLocalLook() &&
            lookInput != null)
        {
            Vector2 lookDelta = lookInput.ReadSpectatorLookDelta();
            orbitYaw = Mathf.Repeat(orbitYaw + lookDelta.x, 360f);
            orbitPitch = Mathf.Clamp(
                orbitPitch + lookDelta.y,
                -PlayerLook.MaximumPitch,
                PlayerLook.MaximumPitch);
        }

        ApplyViewPose();
    }

    void SetTarget(Transform target, ViewMode mode, Transform vehicle)
    {
        if (target == null)
        {
            ClearTarget();
            return;
        }

        if (!target.TryGetComponent(out PlayerLook look))
        {
            Debug.LogWarning(
                $"{nameof(PlayerCamera)}: '{target.name}'에 {nameof(PlayerLook)}이 없어 비출 수 없습니다.",
                target);
            ClearTarget();
            return;
        }

        bool targetChanged = targetPos != target;
        if (targetChanged || viewMode != mode)
        {
            bool wasOrbiting = viewMode != ViewMode.FirstPerson;
            // 사망 데스캠·관전·차량 탑승으로 시점이 바뀌면 컴퓨터 포커스를 즉시 해제합니다.
            ResetFocus();
            ReleaseTargetPresentation();
            targetPos = target;
            targetLook = look;
            targetGrabView = target.GetComponent<PlayerGrabView>();
            deathCameraFocus = null;
            viewMode = mode;
            switch (mode)
            {
                case ViewMode.Orbit:
                    orbitYaw = targetLook.RenderYaw;
                    orbitPitch = Mathf.Clamp(
                        OrbitSettings.SpectatorStartPitch,
                        -PlayerLook.MaximumPitch,
                        PlayerLook.MaximumPitch);
                    // 수평은 탑승 시 서버가 좌석(차량 앞) 방향으로 맞추므로 상하만 내려다보게 바꿉니다.
                    ResetLocalLookPitch(OrbitSettings.LocalOrbitStartPitch);
                    TrySyncOrbitToLocalLook();
                    break;
                case ViewMode.DeathOrbit:
                    // 쓰러지기 직전에 바라보던 방향의 등 뒤에서 내려다보며 시작합니다.
                    orbitYaw = targetLook.RenderYaw;
                    orbitPitch = Mathf.Clamp(
                        OrbitSettings.DeathCameraStartPitch,
                        -PlayerLook.MaximumPitch,
                        PlayerLook.MaximumPitch);
                    deathCameraFocus = target.TryGetComponent(out RagdollController ragdoll)
                        ? ragdoll.DeathCameraFocus
                        : null;
                    break;
                default:
                    // 내려다보던 각도는 궤도 연출값이라 1인칭으로 돌아올 때 수평으로 되돌립니다.
                    if (wasOrbiting)
                    {
                        ResetLocalLookPitch(0f);
                    }

                    targetPresentation =
                        target.GetComponent<PlayerFirstPersonPresentation>();
                    if (targetPresentation != null)
                    {
                        targetPresentation.SetFirstPersonActive(true);
                    }

                    break;
            }
        }

        // 같은 대상과 시점이어도 차량을 늦게 찾아 다시 부를 수 있으므로 차체는 매번 맞춥니다.
        SetOrbitVehicle(mode == ViewMode.Orbit ? vehicle : null);
        ApplyViewPose();

        if (targetChanged)
        {
            ViewTargetChanged?.Invoke(targetPos);
        }
    }

    // 로컬 플레이어의 궤도는 시선 각도를 그대로 따르므로 시작·복귀 상하 각도를 시선에 직접 씁니다.
    void ResetLocalLookPitch(float pitch)
    {
        if (lookInput != null &&
            targetLook != null &&
            targetLook.IsLocallyControlled)
        {
            lookInput.ResetLook(lookInput.RawYaw, pitch);
        }
    }

    // 로컬 플레이어를 궤도로 볼 때(차량 탑승 중)는 Gameplay 모드의 시선 입력이
    // PlayerLook에 쌓이므로 관전용 델타 대신 그 각도를 그대로 따릅니다.
    // 데스캠은 죽은 뒤라 시선 입력이 쌓이지 않으므로 관전용 델타로 돌립니다.
    bool TrySyncOrbitToLocalLook()
    {
        if (viewMode != ViewMode.Orbit ||
            targetLook == null ||
            !targetLook.IsLocallyControlled)
        {
            return false;
        }

        orbitYaw = targetLook.RenderYaw;
        orbitPitch = targetLook.RenderPitch;
        // 올려다보면 카메라가 눈높이 아래로 내려가 차체 아래나 땅속으로 들어가므로,
        // 시선 자체를 최소 각도에 붙잡아 마우스를 더 올려도 각도가 쌓이지 않게 합니다.
        float minPitch = OrbitSettings.LocalOrbitMinPitch;
        if (orbitPitch < minPitch)
        {
            orbitPitch = minPitch;
            ResetLocalLookPitch(minPitch);
        }

        return true;
    }

    void ApplyViewPose()
    {
        Vector3 eyePosition = targetLook.RenderViewOrigin;
        if (viewMode == ViewMode.FirstPerson)
        {
            Quaternion viewRotation = targetLook.RenderViewRotation;
            // 던져져 누운 동안은 몸 애니메이션의 머리 시점으로 섞습니다.
            targetGrabView?.Apply(ref eyePosition, ref viewRotation);
            ApplyFocusBlend(ref eyePosition, ref viewRotation);
            transform.SetPositionAndRotation(eyePosition, viewRotation);
            return;
        }

        OrbitCameraSettings settings = OrbitSettings;
        Quaternion rotation = Quaternion.Euler(orbitPitch, orbitYaw, 0f);
        Vector3 backward = rotation * Vector3.back;
        Vector3 pivot;
        float maxDistance;
        if (viewMode == ViewMode.DeathOrbit)
        {
            pivot = deathCameraFocus != null
                ? deathCameraFocus.position + Vector3.up * settings.DeathCameraFocusHeight
                : eyePosition;
            maxDistance = settings.DeathCameraDistance;
        }
        else
        {
            pivot = eyePosition;
            maxDistance = targetLook.IsLocallyControlled
                ? settings.LocalOrbitDistance
                : settings.SpectatorDistance;
        }

        float distance = ResolveOrbitDistance(
            pivot,
            backward,
            maxDistance,
            settings.ObstructionMask);
        if (orbitVehicle != null)
        {
            // 궤도 중심(눈)이 차 안에 있으므로, 차 밖의 무언가에 막혀도 차체 밖까지는 물러나 차 내부가 보이지 않게 합니다.
            distance = Mathf.Max(
                distance,
                ResolveVehicleExitDistance(pivot, backward, settings.ObstructionMask));
        }

        transform.SetPositionAndRotation(
            pivot + backward * distance,
            rotation);
    }

    // 궤도 중심과 카메라 사이에 벽이 있으면 벽 앞까지 당겨 벽 너머가 보이지 않게 합니다.
    float ResolveOrbitDistance(
        Vector3 pivot,
        Vector3 backward,
        float maxDistance,
        LayerMask obstructionMask)
    {
        // 데스캠은 쓰러진 내 몸을, 차량 탑승 궤도는 타고 있는 차체를 중심으로 돌므로 그 콜라이더는 벽으로 보지 않습니다.
        Transform ignoredRoot = viewMode == ViewMode.DeathOrbit ? targetPos : orbitVehicle;
        if (ignoredRoot == null)
        {
            return Physics.SphereCast(
                pivot,
                SpectatorCollisionRadius,
                backward,
                out RaycastHit hit,
                maxDistance,
                obstructionMask,
                QueryTriggerInteraction.Ignore)
                ? hit.distance
                : maxDistance;
        }

        int hitCount = Physics.SphereCastNonAlloc(
            pivot,
            SpectatorCollisionRadius,
            backward,
            obstructionHits,
            maxDistance,
            obstructionMask,
            QueryTriggerInteraction.Ignore);
        float distance = maxDistance;
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit obstruction = obstructionHits[i];
            // 시작 지점에서 이미 겹친 충돌체는 거리가 0으로 들어오므로 SphereCast처럼 무시합니다.
            if (obstruction.distance <= 0f ||
                obstruction.collider.transform.IsChildOf(ignoredRoot))
            {
                continue;
            }

            distance = Mathf.Min(distance, obstruction.distance);
        }

        return distance;
    }

    // 궤도 중심(차 안)에서 카메라 쪽으로 차체 콜라이더를 모두 빠져나가는 거리입니다. 차체에 닿지 않으면 0입니다.
    // 콜라이더 밖에서 궤도 중심 쪽으로 쏜 광선이 처음 닿는 면이 그 콜라이더에서 궤도 중심으로부터 가장 먼 면입니다.
    float ResolveVehicleExitDistance(
        Vector3 pivot,
        Vector3 backward,
        LayerMask obstructionMask)
    {
        float exitDistance = 0f;
        foreach (Collider body in orbitVehicleColliders)
        {
            if (body == null ||
                !body.enabled ||
                body.isTrigger ||
                (obstructionMask.value & (1 << body.gameObject.layer)) == 0)
            {
                continue;
            }

            // 광선의 시작점이 콜라이더 밖에 있도록 궤도 중심에서 콜라이더 끝보다 멀리 떨어뜨립니다.
            Bounds bounds = body.bounds;
            float probeLength = Vector3.Distance(pivot, bounds.center) + bounds.extents.magnitude + 1f;
            Ray inward = new(pivot + backward * probeLength, -backward);
            if (body.Raycast(inward, out RaycastHit hit, probeLength))
            {
                exitDistance = Mathf.Max(exitDistance, probeLength - hit.distance);
            }
        }

        // 카메라 구가 차체 면에 걸쳐 근평면이 차체를 자르지 않도록 판정 반경만큼 더 물러납니다.
        return exitDistance > 0f ? exitDistance + SpectatorCollisionRadius : 0f;
    }

    void SetOrbitVehicle(Transform vehicle)
    {
        if (orbitVehicle == vehicle)
        {
            return;
        }

        orbitVehicle = vehicle;
        orbitVehicleColliders = vehicle != null
            ? vehicle.GetComponentsInChildren<Collider>()
            : Array.Empty<Collider>();
    }

    // [로비 컴퓨터] 줌인·줌아웃 진행도를 갱신하고, 줌아웃이 끝나면 포커스를 해제해 1인칭 연출을 되돌립니다.
    void UpdateFocusWeight(float deltaTime)
    {
        if (focusViewPoint == null)
        {
            return;
        }

        focusWeight = focusBlendSeconds > 0f
            ? Mathf.MoveTowards(focusWeight, focusTargetWeight, deltaTime / focusBlendSeconds)
            : focusTargetWeight;
        if (focusTargetWeight <= 0f && focusWeight <= 0f)
        {
            ResetFocus();
        }
    }

    // [로비 컴퓨터] 1인칭 눈 위치·시선과 포커스 시점을 진행도만큼 섞습니다. 시점 오브젝트가 사라졌으면 1인칭으로 둡니다.
    void ApplyFocusBlend(ref Vector3 position, ref Quaternion rotation)
    {
        if (focusViewPoint == null || focusWeight <= 0f)
        {
            return;
        }

        float blend = Mathf.SmoothStep(0f, 1f, focusWeight);
        position = Vector3.Lerp(position, focusViewPoint.position, blend);
        rotation = Quaternion.Slerp(rotation, focusViewPoint.rotation, blend);
    }

    void ResetFocus()
    {
        focusViewPoint = null;
        focusWeight = 0f;
        focusTargetWeight = 0f;
        focusBlendSeconds = 0f;
    }

    void ReleaseTargetPresentation()
    {
        if (targetPresentation != null)
        {
            targetPresentation.SetFirstPersonActive(false);
        }

        targetPresentation = null;
    }
}
