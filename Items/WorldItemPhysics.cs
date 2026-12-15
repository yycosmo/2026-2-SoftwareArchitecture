using System;
using System.Collections.Generic;
using Fusion;
using Fusion.Addons.Physics;
using UnityEngine;

/// <summary>
/// 월드 아이템의 Rigidbody, 충돌체와 네트워크 물리 상태를 관리합니다.
/// 아이템 고유 모델 회전은 자식 VisualRoot에 유지하고 루트 위치와 회전만 변경합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(NetworkRigidbody3D))]
public sealed class WorldItemPhysics : MonoBehaviour
{
    private const float PoseCheckSkin = 0.005f;
    private const float GroundCheckDistance = 0.2f;
    private const float StableLinearSpeed = 0.1f;
    private const float StableAngularSpeed = 0.2f;
    private const float RecoverySurfaceOffset = 0.02f;
    private const float MinimumMass = 0.1f;

    [Header("월드 물리 제한")]
    [Tooltip("월드 아이템에 허용할 최대 이동 속도입니다.")]
    [SerializeField, Min(0.1f)] private float maximumLinearSpeed = 15f;

    [Tooltip("월드 아이템에 허용할 최대 회전 속도입니다.")]
    [SerializeField, Min(0.1f)] private float maximumAngularSpeed = 20f;

    [Tooltip("월드 아이템의 회전 감쇠입니다. 클수록 밀리거나 떨어진 뒤 덜 굴러갑니다.")]
    [SerializeField, Min(0f)] private float angularDamping = 1f;

    [Tooltip("마지막 안전 위치보다 이 거리 이상 아래로 떨어지면 복구합니다.")]
    [SerializeField, Min(0.1f)] private float fallRecoveryDistance = 10f;

    [Header("초기 배치 관통 보정")]
    [Tooltip("초기 배치 아이템의 관통을 해소하기 위해 위로 이동할 최대 거리입니다.")]
    [SerializeField, Min(0f)] private float initialPenetrationLift = 0.5f;

    [Tooltip("초기 배치 아이템의 관통 해소 위치를 검사할 높이 간격입니다.")]
    [SerializeField, Min(0.01f)] private float penetrationLiftStep = 0.05f;

    [Header("낙하 충돌 감지")]
    [Tooltip("내려놓은 아이템이 이 속도 이상으로 부딪혔을 때만 충돌을 알립니다. 단위는 m/s입니다.")]
    [SerializeField, Min(0f)] private float minimumImpactSpeed = 1f;

    [Tooltip("충돌을 한 번 알린 뒤 다음 충돌을 알리기까지의 최소 간격입니다. 단위는 초(s)입니다.")]
    [SerializeField, Min(0f)] private float minimumImpactInterval = 0.2f;

    private InventoryItem owner;
    private Rigidbody itemRigidbody;
    private NetworkRigidbody3D networkRigidbody;
    private Collider[] bodyColliders = Array.Empty<Collider>();
    private bool isInitialized;
    private bool hasSafePose;
    private Vector3 safePosition;
    private Quaternion safeRotation;
    private bool isImpactArmed;
    private float lastImpactTime = float.NegativeInfinity;

    public Vector3 Position =>
        itemRigidbody != null ? itemRigidbody.position : transform.position;

    public Quaternion Rotation =>
        itemRigidbody != null ? itemRigidbody.rotation : transform.rotation;

    /// <summary>
    /// 아이템 무게에 맞춘 질량(kg)입니다.
    /// </summary>
    public float Mass => itemRigidbody != null ? itemRigidbody.mass : 1f;

    /// <summary>
    /// 아이템 몸체를 이루는 충돌체입니다. 상호작용 Collider는 빠지며, 손이나 가방에 든 동안은 꺼져 있습니다.
    /// </summary>
    public IReadOnlyList<Collider> BodyColliders
    {
        get
        {
            EnsureInitialized();
            return bodyColliders;
        }
    }

    /// <summary>
    /// 아이템과 물리 컴포넌트 참조를 준비하고 활성화된 몸체 충돌체를 수집합니다.
    /// </summary>
    public void Initialize(InventoryItem inventoryItem)
    {
        if (isInitialized)
        {
            return;
        }

        owner = inventoryItem;
        itemRigidbody = GetComponent<Rigidbody>();
        networkRigidbody = GetComponent<NetworkRigidbody3D>();

        // 가방처럼 들거나 멘 상태에서도 조준해야 하는 아이템의 상호작용 Collider는 몸체가 아니므로,
        // 보관 중에 끄거나 월드에서 충돌체로 바꾸지 않도록 제외합니다.
        Collider interactionCollider =
            TryGetComponent(out IEnvironmentInteractable interactable)
                ? interactable.InteractionCollider
                : null;
        Collider[] itemColliders = GetComponentsInChildren<Collider>(true);
        bodyColliders = Array.FindAll(
            itemColliders,
            itemCollider =>
                itemCollider != null &&
                itemCollider.enabled &&
                itemCollider != interactionCollider);

        ConfigureRigidbody();
        ConfigureCharacterCollision();
        isInitialized = true;
    }

    /// <summary>
    /// 초기 씬 배치 위치에서 관통하지 않는 월드 물리 상태를 시작합니다.
    /// </summary>
    public bool TryActivateInitialWorld()
    {
        EnsureInitialized();

        Vector3 initialPosition = transform.position;
        Quaternion initialRotation = transform.rotation;
        int liftStepCount = Mathf.CeilToInt(
            initialPenetrationLift / Mathf.Max(penetrationLiftStep, 0.01f));

        for (int stepIndex = 0; stepIndex <= liftStepCount; stepIndex++)
        {
            Vector3 candidatePosition =
                initialPosition +
                Vector3.up * Mathf.Min(
                    stepIndex * penetrationLiftStep,
                    initialPenetrationLift);

            if (!IsPoseClear(candidatePosition, initialRotation, null))
            {
                continue;
            }

            ActivateWorld(candidatePosition, initialRotation, candidatePosition);
            // 초기 배치 아이템이 자리 잡으며 생기는 충돌은 낙하로 보지 않습니다.
            isImpactArmed = false;
            return true;
        }

        SetContainerPhysics();
        SetWorldCollidersEnabled(true);
        Debug.LogWarning(
            $"{name}: 초기 배치 위치의 관통을 해소하지 못해 아이템을 고정 상태로 유지합니다.",
            this);
        return false;
    }

    /// <summary>
    /// 플레이어 전방 위치에서 관통 없이 낙하할 수 있고 아래에 지지면이 있는지 검사합니다.
    /// </summary>
    public bool TryGetDropRecoveryPosition(
        Vector3 dropPosition,
        Quaternion dropRotation,
        NetworkObject ignoredObject,
        float rayStartHeight,
        float rayDistance,
        out Vector3 recoveryPosition)
    {
        EnsureInitialized();
        recoveryPosition = dropPosition;

        if (!IsPoseClear(dropPosition, dropRotation, ignoredObject))
        {
            return false;
        }

        Vector3 previousPosition = transform.position;
        Quaternion previousRotation = transform.rotation;
        bool[] previousColliderStates = CaptureColliderStates();

        SetKinematicPose(dropPosition, dropRotation);
        SetWorldCollidersEnabled(true);
        Physics.SyncTransforms();

        Vector3 rayOrigin =
            dropPosition + Vector3.up * Mathf.Max(0f, rayStartHeight);
        RaycastHit[] hits = Physics.RaycastAll(
            rayOrigin,
            Vector3.down,
            Mathf.Max(0.1f, rayDistance),
            Physics.AllLayers,
            QueryTriggerInteraction.Ignore);

        Array.Sort(hits, (left, right) => left.distance.CompareTo(right.distance));
        bool foundSupport = false;

        foreach (RaycastHit hit in hits)
        {
            if (ShouldIgnoreCollider(hit.collider, ignoredObject))
            {
                continue;
            }

            float pivotToBottomOffset =
                Mathf.Max(0f, dropPosition.y - GetBodyBounds().min.y);
            recoveryPosition =
                hit.point +
                Vector3.up * (pivotToBottomOffset + RecoverySurfaceOffset);
            foundSupport = true;
            break;
        }

        RestorePoseAndColliders(
            previousPosition,
            previousRotation,
            previousColliderStates);
        return foundSupport;
    }

    /// <summary>
    /// 시선 방향으로 처음 맞닿는 지점까지의 거리입니다. 아무것도 없으면 최대 거리를 돌려줍니다.
    /// </summary>
    public float GetLookHitDistance(
        Vector3 origin,
        Vector3 direction,
        float maxDistance,
        NetworkObject ignoredObject)
    {
        EnsureInitialized();

        RaycastHit[] hits = Physics.RaycastAll(
            origin,
            direction,
            maxDistance,
            Physics.AllLayers,
            QueryTriggerInteraction.Ignore);
        Array.Sort(hits, (left, right) => left.distance.CompareTo(right.distance));

        foreach (RaycastHit hit in hits)
        {
            if (!ShouldIgnoreCollider(hit.collider, ignoredObject))
            {
                return hit.distance;
            }
        }

        return maxDistance;
    }

    /// <summary>
    /// 지정한 루트 Pose에서 월드 물리를 시작합니다.
    /// </summary>
    public void ActivateWorld(
        Vector3 worldPosition,
        Quaternion worldRotation,
        Vector3 recoveryPosition)
    {
        EnsureInitialized();

        itemRigidbody.isKinematic = true;
        SetKinematicPose(worldPosition, worldRotation);
        networkRigidbody.Teleport(worldPosition, worldRotation);
        SetWorldCollidersEnabled(true);
        itemRigidbody.useGravity = true;
        itemRigidbody.isKinematic = false;
        ClearVelocity();
        itemRigidbody.WakeUp();

        safePosition = recoveryPosition;
        safeRotation = worldRotation;
        hasSafePose = true;
        isImpactArmed = true;
        lastImpactTime = float.NegativeInfinity;
    }

    /// <summary>
    /// 월드 물리가 시작된 직후 초기 속도를 줍니다. ActivateWorld가 속도를 0으로 만들기 때문에 그 뒤에 호출합니다.
    /// </summary>
    public void Launch(Vector3 velocity, Vector3 angularVelocity = default)
    {
        EnsureInitialized();
        if (itemRigidbody.isKinematic)
        {
            return;
        }

        SetLinearVelocity(Vector3.ClampMagnitude(velocity, maximumLinearSpeed));
        // 던질 때 걸리는 회전입니다. 상한은 매 틱의 회전 속도 제한이 맡습니다.
        if (angularVelocity != Vector3.zero)
        {
            itemRigidbody.angularVelocity = angularVelocity;
        }

        itemRigidbody.WakeUp();
    }

    /// <summary>
    /// 지나가는 캐릭터에 겹친 아이템을 수평 방향으로 비켜 밀어냅니다. 무거울수록 목표 속도가 낮아집니다.
    /// 아이템 물리를 시뮬레이션하는 State Authority에서 호출합니다.
    /// </summary>
    public void PushAway(Vector3 horizontalDirection, float targetSpeed)
    {
        EnsureInitialized();
        if (itemRigidbody.isKinematic)
        {
            return;
        }

        // 밀어내는 쪽보다 빠르게 튀지 않도록 1kg 이하는 같은 속도로, 무거울수록 느리게 밀립니다.
        float weightedTargetSpeed = targetSpeed / Mathf.Max(1f, itemRigidbody.mass);
        float currentSpeed = Vector3.Dot(GetLinearVelocity(), horizontalDirection);
        if (currentSpeed >= weightedTargetSpeed)
        {
            return;
        }

        itemRigidbody.AddForce(
            horizontalDirection * (weightedTargetSpeed - currentSpeed),
            ForceMode.VelocityChange);
        // 처음 배치된 아이템도 밀린 뒤 부딪히면 충돌 연출을 재생합니다.
        isImpactArmed = true;
    }

    /// <summary>
    /// 인벤토리, 손 또는 장착 상태에 맞춰 월드 물리를 중지합니다.
    /// </summary>
    public void SetContainerPhysics()
    {
        EnsureInitialized();

        isImpactArmed = false;
        ClearVelocity();
        itemRigidbody.isKinematic = true;
        itemRigidbody.useGravity = false;
        SetWorldCollidersEnabled(false);
    }

    /// <summary>
    /// 위치 상태에 맞춰 프록시와 로컬 표시용 몸체 충돌체 활성 상태를 반영합니다.
    /// </summary>
    public void SetWorldPresentation(bool isWorld)
    {
        EnsureInitialized();
        SetWorldCollidersEnabled(isWorld);
    }

    /// <summary>
    /// State Authority의 월드 물리 속도와 이탈 복구 상태를 갱신합니다.
    /// </summary>
    public void FixedUpdateNetwork()
    {
        if (!isInitialized ||
            owner == null ||
            !owner.HasStateAuthority ||
            owner.Location != ItemLocation.World ||
            itemRigidbody.isKinematic)
        {
            return;
        }

        Vector3 linearVelocity = GetLinearVelocity();
        if (linearVelocity.sqrMagnitude >
            maximumLinearSpeed * maximumLinearSpeed)
        {
            SetLinearVelocity(
                linearVelocity.normalized * maximumLinearSpeed);
        }

        if (itemRigidbody.angularVelocity.sqrMagnitude >
            maximumAngularSpeed * maximumAngularSpeed)
        {
            itemRigidbody.angularVelocity =
                itemRigidbody.angularVelocity.normalized *
                maximumAngularSpeed;
        }

        if (hasSafePose &&
            itemRigidbody.position.y <
            safePosition.y - fallRecoveryDistance)
        {
            RecoverToSafePose();
            return;
        }

        if (GetLinearVelocity().sqrMagnitude >
                StableLinearSpeed * StableLinearSpeed ||
            itemRigidbody.angularVelocity.sqrMagnitude >
                StableAngularSpeed * StableAngularSpeed ||
            !IsSupported())
        {
            return;
        }

        safePosition = itemRigidbody.position;
        safeRotation = itemRigidbody.rotation;
        hasSafePose = true;
    }

    private void Awake()
    {
        itemRigidbody = GetComponent<Rigidbody>();
        networkRigidbody = GetComponent<NetworkRigidbody3D>();
        ConfigureRigidbody();
    }

    /// <summary>
    /// 내려놓은 아이템이 충분히 세게 부딪힌 순간을 아이템에 알립니다.
    /// Client는 물리를 시뮬레이션하지 않으므로 State Authority에서만 판정합니다.
    /// </summary>
    private void OnCollisionEnter(Collision collision)
    {
        if (!isImpactArmed ||
            owner == null ||
            !owner.IsNetworkReady ||
            !owner.HasStateAuthority ||
            owner.Location != ItemLocation.World ||
            collision.relativeVelocity.sqrMagnitude <
                minimumImpactSpeed * minimumImpactSpeed ||
            Time.time - lastImpactTime < minimumImpactInterval)
        {
            return;
        }

        lastImpactTime = Time.time;
        owner.ReportWorldImpact();
    }

    private void EnsureInitialized()
    {
        if (!isInitialized)
        {
            Initialize(GetComponent<InventoryItem>());
        }
    }

    /// <summary>
    /// 질량(kg)을 아이템 무게에 맞춥니다. 판매 상자처럼 생성 뒤에 무게가 정해지면 다시 호출합니다.
    /// </summary>
    public void RefreshMass()
    {
        if (itemRigidbody == null)
        {
            return;
        }

        InventoryItem item = GetComponent<InventoryItem>();
        itemRigidbody.mass = item != null ? Mathf.Max(MinimumMass, item.Weight) : 1f;
    }

    private void ConfigureRigidbody()
    {
        if (itemRigidbody == null)
        {
            return;
        }

        RefreshMass();
        itemRigidbody.angularDamping = angularDamping;
        itemRigidbody.interpolation = RigidbodyInterpolation.None;
        itemRigidbody.collisionDetectionMode =
            CollisionDetectionMode.ContinuousSpeculative;
        itemRigidbody.maxAngularVelocity =
            Mathf.Max(0.1f, maximumAngularSpeed);
    }

    private void ConfigureCharacterCollision()
    {
        int characterLayer = LayerMask.NameToLayer("Character");
        int worldItemLayer = LayerMask.NameToLayer("WorldItem");
        if (characterLayer >= 0 && worldItemLayer >= 0)
        {
            Physics.IgnoreLayerCollision(
                characterLayer,
                worldItemLayer,
                true);
        }
    }

    private bool IsPoseClear(
        Vector3 candidatePosition,
        Quaternion candidateRotation,
        NetworkObject ignoredObject)
    {
        Vector3 previousPosition = transform.position;
        Quaternion previousRotation = transform.rotation;
        bool[] previousColliderStates = CaptureColliderStates();

        SetKinematicPose(candidatePosition, candidateRotation);
        SetWorldCollidersEnabled(true);
        Physics.SyncTransforms();

        bool isClear = true;
        foreach (Collider bodyCollider in bodyColliders)
        {
            if (bodyCollider == null || !bodyCollider.enabled)
            {
                continue;
            }

            Bounds bounds = bodyCollider.bounds;
            Vector3 halfExtents = new(
                Mathf.Max(PoseCheckSkin, bounds.extents.x - PoseCheckSkin),
                Mathf.Max(PoseCheckSkin, bounds.extents.y - PoseCheckSkin),
                Mathf.Max(PoseCheckSkin, bounds.extents.z - PoseCheckSkin));

            Collider[] overlaps = Physics.OverlapBox(
                bounds.center,
                halfExtents,
                Quaternion.identity,
                Physics.AllLayers,
                QueryTriggerInteraction.Ignore);

            foreach (Collider overlap in overlaps)
            {
                if (ShouldIgnoreCollider(overlap, ignoredObject) ||
                    Physics.GetIgnoreLayerCollision(
                        bodyCollider.gameObject.layer,
                        overlap.gameObject.layer))
                {
                    continue;
                }

                if (Physics.ComputePenetration(
                        bodyCollider,
                        bodyCollider.transform.position,
                        bodyCollider.transform.rotation,
                        overlap,
                        overlap.transform.position,
                        overlap.transform.rotation,
                        out _,
                        out float penetrationDistance) &&
                    penetrationDistance > PoseCheckSkin)
                {
                    isClear = false;
                    break;
                }
            }

            if (!isClear)
            {
                break;
            }
        }

        RestorePoseAndColliders(
            previousPosition,
            previousRotation,
            previousColliderStates);
        return isClear;
    }

    private bool ShouldIgnoreCollider(
        Collider detectedCollider,
        NetworkObject ignoredObject)
    {
        if (detectedCollider == null ||
            detectedCollider.transform.IsChildOf(transform))
        {
            return true;
        }

        if (bodyColliders.Length > 0 &&
            Physics.GetIgnoreLayerCollision(
                bodyColliders[0].gameObject.layer,
                detectedCollider.gameObject.layer))
        {
            return true;
        }

        return ignoredObject != null &&
               detectedCollider.transform.IsChildOf(
                   ignoredObject.transform);
    }

    private bool IsSupported()
    {
        Bounds bounds = GetBodyBounds();
        Vector3 rayOrigin =
            new(bounds.center.x, bounds.min.y + GroundCheckDistance, bounds.center.z);

        RaycastHit[] hits = Physics.RaycastAll(
            rayOrigin,
            Vector3.down,
            GroundCheckDistance * 2f,
            Physics.AllLayers,
            QueryTriggerInteraction.Ignore);

        foreach (RaycastHit hit in hits)
        {
            if (!ShouldIgnoreCollider(hit.collider, null))
            {
                return true;
            }
        }

        return false;
    }

    private Bounds GetBodyBounds()
    {
        bool hasBounds = false;
        Bounds combinedBounds = new(transform.position, Vector3.zero);

        foreach (Collider bodyCollider in bodyColliders)
        {
            if (bodyCollider == null || !bodyCollider.enabled)
            {
                continue;
            }

            if (!hasBounds)
            {
                combinedBounds = bodyCollider.bounds;
                hasBounds = true;
            }
            else
            {
                combinedBounds.Encapsulate(bodyCollider.bounds);
            }
        }

        return combinedBounds;
    }

    private void RecoverToSafePose()
    {
        ClearVelocity();
        itemRigidbody.isKinematic = true;
        SetKinematicPose(safePosition, safeRotation);
        networkRigidbody.Teleport(safePosition, safeRotation);
        itemRigidbody.isKinematic = false;
        itemRigidbody.WakeUp();
    }

    private void SetKinematicPose(
        Vector3 worldPosition,
        Quaternion worldRotation)
    {
        transform.SetPositionAndRotation(worldPosition, worldRotation);
        itemRigidbody.position = worldPosition;
        itemRigidbody.rotation = worldRotation;
    }

    private bool[] CaptureColliderStates()
    {
        bool[] states = new bool[bodyColliders.Length];
        for (int index = 0; index < bodyColliders.Length; index++)
        {
            states[index] =
                bodyColliders[index] != null &&
                bodyColliders[index].enabled;
        }

        return states;
    }

    private void RestorePoseAndColliders(
        Vector3 worldPosition,
        Quaternion worldRotation,
        bool[] colliderStates)
    {
        SetKinematicPose(worldPosition, worldRotation);

        for (int index = 0; index < bodyColliders.Length; index++)
        {
            if (bodyColliders[index] != null)
            {
                bodyColliders[index].enabled =
                    index < colliderStates.Length &&
                    colliderStates[index];
            }
        }

        Physics.SyncTransforms();
    }

    private void SetWorldCollidersEnabled(bool enabled)
    {
        foreach (Collider bodyCollider in bodyColliders)
        {
            if (bodyCollider == null)
            {
                continue;
            }

            bodyCollider.isTrigger = false;
            bodyCollider.enabled = enabled;
        }
    }

    private void ClearVelocity()
    {
        if (itemRigidbody.isKinematic)
        {
            return;
        }

        SetLinearVelocity(Vector3.zero);
        itemRigidbody.angularVelocity = Vector3.zero;
    }

    private Vector3 GetLinearVelocity()
    {
#if UNITY_6000_0_OR_NEWER
        return itemRigidbody.linearVelocity;
#else
        return itemRigidbody.velocity;
#endif
    }

    private void SetLinearVelocity(Vector3 velocity)
    {
#if UNITY_6000_0_OR_NEWER
        itemRigidbody.linearVelocity = velocity;
#else
        itemRigidbody.velocity = velocity;
#endif
    }

    private void OnValidate()
    {
        maximumLinearSpeed = Mathf.Max(0.1f, maximumLinearSpeed);
        maximumAngularSpeed = Mathf.Max(0.1f, maximumAngularSpeed);
        angularDamping = Mathf.Max(0f, angularDamping);
        fallRecoveryDistance = Mathf.Max(0.1f, fallRecoveryDistance);
        initialPenetrationLift = Mathf.Max(0f, initialPenetrationLift);
        penetrationLiftStep = Mathf.Max(0.01f, penetrationLiftStep);
        minimumImpactSpeed = Mathf.Max(0f, minimumImpactSpeed);
        minimumImpactInterval = Mathf.Max(0f, minimumImpactInterval);
        ConfigureRigidbody();
    }
}
