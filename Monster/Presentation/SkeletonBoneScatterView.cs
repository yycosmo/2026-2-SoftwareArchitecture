using UnityEngine;

/// <summary>
/// 복제된 사망 상태를 읽어 스켈레톤의 뼈를 부위별로 바닥에 떨어뜨리고, 부활하면 원래
/// 자리로 모읍니다. 네트워크로는 사망 여부만 사용하며 낙하 과정은 각 클라이언트가 따로
/// 계산하므로, 떨어진 모양은 클라이언트마다 다를 수 있습니다.
/// 이 프로젝트의 클라이언트는 Unity 물리 시뮬레이션을 돌리지 않으므로 Rigidbody 대신
/// 속도, 중력, 튕김을 직접 계산하고 지형은 Raycast로 읽습니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SkeletonMonsterAI), typeof(NetworkLifeState), typeof(NetworkHealth))]
public sealed class SkeletonBoneScatterView : MonoBehaviour
{
    // 프레임이 끊겼을 때 조각이 한 번에 너무 멀리 이동해 바닥이나 벽을 지나치지 않게 합니다.
    private const float MaxSimulationDeltaTime = 0.05f;
    // 바닥에 닿은 뒤 튀어오를 속도가 이 값보다 작으면 더 튀지 않고 멈춥니다.
    private const float MinBounceSpeed = 0.6f;
    // 멈춘 조각이 바닥에 눕는 회전이 빨라지는 정도(도/초²)입니다. 쓰러지는 물체처럼 점점 빨라집니다.
    private const float SettleAngularAcceleration = 1440f;
    private const float SettleAngleTolerance = 0.5f;
    // 넘어지는 회전축을 조각마다 조금씩 흩는 정도입니다.
    private const float SpinAxisWobble = 0.3f;
    // 벽에 부딪혔을 때 남는 수평 속도 비율입니다.
    private const float WallBounce = 0.3f;
    private const float WallProbeMargin = 0.1f;
    private const float WallNormalMaxY = 0.7f;
    private const float OutwardSpreadAngle = 60f;
    private const int GizmoSegmentCount = 32;

    private enum ScatterPhase
    {
        Alive,
        Falling,
        Resting,
        Reassembling
    }

    private enum PieceState
    {
        Waiting,
        Falling,
        Settling,
        Resting
    }

    private struct PieceMotion
    {
        public PieceState State;
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 Velocity;
        public Vector3 SpinAxis;
        public float SpinSpeed;
        public float StartDelay;
        public Vector3 Extents;
        public Vector3 ThinAxis;
        public Quaternion RestRotation;
        public float GroundHeight;
        public float ReturnDelay;
    }

    [Header("연결")]
    [Tooltip("[연결] 낙하와 재조립 전환의 기준이 되는 복제 사망 상태를 제공하는 컴포넌트입니다.")]
    [SerializeField] private NetworkLifeState lifeState;
    [Tooltip("[연결] 처치한 공격의 방향(FatalHitDirection)을 제공하는 컴포넌트입니다. 뼈가 그 방향으로 무너집니다.")]
    [SerializeField] private NetworkHealth health;
    [Tooltip("[연결] 정의 에셋의 BoneScatterRadius와 BoneReassembleSeconds를 읽어오기 위한 스켈레톤 AI입니다.")]
    [SerializeField] private SkeletonMonsterAI skeletonAI;

    [Header("지형 판정")]
    [Tooltip("[지형 판정] 낙하 중 바닥·벽 Raycast가 충돌로 인정할 레이어입니다. Character, WorldItem, CharacterDead, Ignore Raycast는 자동으로 제외됩니다.")]
    [SerializeField] private LayerMask environmentLayers = ~0;
    [Tooltip("[지형 판정] 바닥 높이를 찾는 Raycast를 조각 중심보다 얼마나 위에서 시작할지 정합니다. 단위는 미터(m)입니다.")]
    [SerializeField, Min(0.05f)] private float groundProbeHeight = 0.5f;
    [Tooltip("[지형 판정] 바닥 높이를 찾는 Raycast가 조각 중심 아래로 탐색할 거리입니다. 못 찾으면 스켈레톤 발밑 높이를 바닥으로 씁니다. 단위는 미터(m)입니다.")]
    [SerializeField, Min(0.1f)] private float groundProbeDistance = 4f;

    [Header("낙하 연출")]
    [Tooltip("[낙하 - 초기 속도] 조각이 바깥쪽으로 밀려나는 수평 속도의 최소(X), 최대(Y)값입니다. 조각마다 이 범위에서 무작위로 뽑습니다. 단위는 m/s입니다.")]
    [SerializeField] private Vector2 horizontalSpeedRange = new(0.2f, 0.7f);
    [Tooltip("[낙하 - 초기 속도] 조각이 위로 솟는 속도의 최소(X), 최대(Y)값입니다. 조각마다 이 범위에서 무작위로 뽑습니다. 단위는 m/s입니다.")]
    [SerializeField] private Vector2 upwardSpeedRange = new(0f, 0.3f);
    [Tooltip("[낙하 - 처치 방향] 처치한 공격의 방향으로 모든 조각에 더하는 수평 속도입니다. 공격 없이 죽으면(즉시 사망 테스트 등) 더하지 않습니다. 단위는 m/s입니다.")]
    [SerializeField, Min(0f)] private float hitPushSpeed = 1f;
    [Tooltip("[낙하 - 회전] 조각이 움직이는 방향으로 넘어지며 도는 회전 속도의 최대값입니다. 조각마다 이 값의 30~100%를 무작위로 씁니다. 단위는 도/초입니다.")]
    [SerializeField, Min(0f)] private float maxSpinSpeed = 180f;
    [Tooltip("[낙하 - 시작 지연] 조각마다 낙하를 시작하기까지 기다리는 시간의 최대값입니다. 0이면 모든 조각이 동시에 떨어집니다.")]
    [SerializeField, Min(0f)] private float maxStartDelay = 0.15f;
    [Tooltip("[낙하 - 바닥 충돌] 바닥에 닿았을 때 수직 속도를 얼마나 남겨 튀어오를지 정합니다. 0이면 튀지 않고 바로 눕기 시작합니다.")]
    [SerializeField, Range(0f, 0.9f)] private float bounciness = 0.3f;
    [Tooltip("[낙하 - 바닥 충돌] 바닥에 닿을 때마다 남길 수평 속도와 회전 속도의 비율입니다. 낮을수록 빨리 멈춥니다.")]
    [SerializeField, Range(0f, 1f)] private float groundFriction = 0.5f;
    [Tooltip("[낙하 - 강제 정지] 낙하 시작 후 이 시간이 지나면 아직 움직이는 조각도 그 자리 바닥에 눕혀 강제로 멈춥니다. 단위는 초입니다.")]
    [SerializeField, Min(0.5f)] private float maxFallSeconds = 3f;

    [Header("조립 연출")]
    [Tooltip("[재조립] 뼈가 원래 자리로 모일 때 바닥을 끌지 않도록 떠올랐다 내려앉는 호의 높이입니다. 단위는 미터(m)입니다.")]
    [SerializeField, Min(0f)] private float reassembleArcHeight = 0.3f;
    [Tooltip("[재조립] 조각마다 출발 시점을 어긋나게 하는 최대 정도입니다. 정의 에셋의 BoneReassembleSeconds에서 차지하는 비율입니다. 늦게 출발한 조각일수록 빨리 날아와 모든 조각이 동시에 완성되며, 0이면 모두 함께 출발합니다.")]
    [SerializeField, Range(0f, 0.8f)] private float reassembleStagger = 0.4f;

    private float scatterRadius = 1.2f;
    private float reassembleSeconds = 1.5f;

    private SkeletonBonePieceRig pieceRig;
    private PieceMotion[] motions = System.Array.Empty<PieceMotion>();
    private ScatterPhase phase = ScatterPhase.Alive;
    private int environmentMask;
    private float fallElapsed;
    private float reassembleElapsed;
    private bool wasNetworkReady;

    /// <summary>
    /// 뼈가 바닥에 흩어져 있거나 아직 모이는 중이면 true입니다. 이 동안에는 몸통 충돌체를 켜지 않습니다.
    /// </summary>
    public bool IsBoneScattered => phase != ScatterPhase.Alive;

    private void Awake()
    {
        EnsureReferences();
        ApplyDefinition();
        environmentMask = BuildEnvironmentMask();
        pieceRig = new SkeletonBonePieceRig(transform);
    }

    private void OnValidate()
    {
        EnsureReferences();
        ApplyDefinition();
    }

    private void OnDisable()
    {
        // 비활성화된 동안에는 LateUpdate가 돌지 않으므로, 조각이 흩어진 채 남지 않게 되돌립니다.
        RestoreAlive();
        wasNetworkReady = false;
    }

    private void OnDestroy()
    {
        pieceRig?.Dispose();
    }

    // Animator가 원본 본을 갱신한 뒤의 포즈를 읽어야 하므로 LateUpdate에서 처리합니다.
    private void LateUpdate()
    {
        if (!IsNetworkReady())
        {
            RestoreAlive();
            wasNetworkReady = false;
            return;
        }

        bool isDead = lifeState.IsDead;
        if (!wasNetworkReady)
        {
            wasNetworkReady = true;
            if (isDead)
            {
                // 이미 죽어 있는 스켈레톤을 처음 보게 된 경우(사망 중 접속)에는
                // 낙하 과정을 건너뛰고 바닥에 놓인 상태로 표시합니다.
                BeginFall(true);
                return;
            }
        }

        switch (phase)
        {
            case ScatterPhase.Alive:
                if (isDead)
                {
                    // 밤이 아닐 때 생성되어 처음부터 사망 상태로 시작한 경우에는 판 시작 직후
                    // 뼈가 무너지는 모습이 보이지 않도록 바닥에 놓인 상태로 바로 표시합니다.
                    BeginFall(skeletonAI != null && skeletonAI.StartedAsCorpse);
                }

                break;
            case ScatterPhase.Falling:
            case ScatterPhase.Resting:
                if (!isDead)
                {
                    BeginReassemble();
                }
                else
                {
                    TickFall();
                }

                break;
            case ScatterPhase.Reassembling:
                if (isDead)
                {
                    // 조립 도중 다시 죽으면 현재 위치에서 다시 떨어뜨립니다.
                    BeginFall(false);
                }
                else
                {
                    TickReassemble();
                }

                break;
        }
    }

    private void BeginFall(bool snapToRest)
    {
        if (pieceRig == null)
        {
            return;
        }

        phase = ScatterPhase.Falling;
        fallElapsed = 0f;

        if (pieceRig.IsDetached)
        {
            // 조립 도중 다시 죽으면 지금 보이는 자세에서 조각 상자를 다시 구합니다.
            pieceRig.ResolvePieceBounds();
        }
        else
        {
            pieceRig.Detach();
        }

        InitializeMotions(snapToRest);
    }

    private void TickFall()
    {
        if (phase == ScatterPhase.Resting)
        {
            return;
        }

        float deltaTime = Mathf.Min(Time.deltaTime, MaxSimulationDeltaTime);
        fallElapsed += deltaTime;
        bool forceRest = fallElapsed >= maxFallSeconds;
        Vector3 scatterCenter = transform.position;
        bool hasMovingPiece = false;

        for (int i = 0; i < motions.Length; i++)
        {
            ref PieceMotion motion = ref motions[i];
            if (motion.State == PieceState.Resting)
            {
                continue;
            }

            if (forceRest)
            {
                PlaceAtRest(ref motion);
            }
            else
            {
                SimulatePiece(ref motion, scatterCenter, deltaTime);
            }

            if (motion.State != PieceState.Waiting)
            {
                pieceRig.SetPiecePose(i, motion.Position, motion.Rotation);
            }

            if (motion.State != PieceState.Resting)
            {
                hasMovingPiece = true;
            }
        }

        if (!hasMovingPiece)
        {
            phase = ScatterPhase.Resting;
        }
    }

    private void InitializeMotions(bool snapToRest)
    {
        int pieceCount = pieceRig.PieceCount;
        if (motions.Length != pieceCount)
        {
            motions = new PieceMotion[pieceCount];
        }

        Vector3 scatterCenter = transform.position;
        // 처치한 공격 방향으로 무너지도록 모든 조각에 같은 수평 속도를 더합니다.
        Vector3 hitPush = health.FatalHitDirection * hitPushSpeed;
        for (int i = 0; i < pieceCount; i++)
        {
            Vector3 pieceCenter = pieceRig.GetPieceCenter(i);
            Vector3 extents = pieceRig.GetPieceExtents(i);

            PieceMotion motion = default;
            motion.Position = pieceCenter;
            motion.Rotation = pieceRig.GetPieceRotation(i);
            motion.Extents = extents;
            motion.ThinAxis = ResolveThinAxis(extents);
            motion.GroundHeight = scatterCenter.y;
            motion.ReturnDelay = Random.value * reassembleStagger;

            if (snapToRest)
            {
                SnapToRandomRest(ref motion, scatterCenter);
            }
            else
            {
                Vector3 outward = pieceCenter - scatterCenter;
                outward.y = 0f;
                if (outward.sqrMagnitude < 0.0001f)
                {
                    outward = RandomHorizontalDirection();
                }

                // 조각이 원래 있던 방향을 기준으로 퍼지되, 한 줄로 늘어서지 않게 방향을 흩습니다.
                outward = Quaternion.AngleAxis(
                    Random.Range(-OutwardSpreadAngle, OutwardSpreadAngle),
                    Vector3.up) * outward.normalized;

                Vector3 horizontalVelocity =
                    outward * Random.Range(horizontalSpeedRange.x, horizontalSpeedRange.y) + hitPush;
                motion.Velocity =
                    horizontalVelocity + Vector3.up * Random.Range(upwardSpeedRange.x, upwardSpeedRange.y);
                // 위쪽이 움직이는 방향으로 넘어가도록 회전축을 수평으로 두고 조각마다 조금씩 흩습니다.
                motion.SpinAxis = (Vector3.Cross(Vector3.up, horizontalVelocity.normalized) +
                                   Random.insideUnitSphere * SpinAxisWobble).normalized;
                motion.SpinSpeed = Random.Range(0.3f, 1f) * maxSpinSpeed;
                motion.StartDelay = Random.Range(0f, maxStartDelay);
                motion.State = PieceState.Waiting;
            }

            motions[i] = motion;
            if (motion.State != PieceState.Waiting)
            {
                pieceRig.SetPiecePose(i, motion.Position, motion.Rotation);
            }
        }

        if (snapToRest)
        {
            phase = ScatterPhase.Resting;
        }
    }

    private void SimulatePiece(ref PieceMotion motion, Vector3 scatterCenter, float deltaTime)
    {
        if (motion.State == PieceState.Waiting)
        {
            if (fallElapsed < motion.StartDelay)
            {
                return;
            }

            motion.State = PieceState.Falling;
        }

        if (motion.State == PieceState.Settling)
        {
            // 멈춘 조각을 가장 넓은 면이 바닥에 닿는 자세로 눕힙니다. 쓰러지듯 점점 빨리 돕니다.
            motion.SpinSpeed += SettleAngularAcceleration * deltaTime;
            motion.Rotation = Quaternion.RotateTowards(
                motion.Rotation,
                motion.RestRotation,
                motion.SpinSpeed * deltaTime);
            motion.Position.y =
                motion.GroundHeight + VerticalHalfExtent(motion.Rotation, motion.Extents);
            if (Quaternion.Angle(motion.Rotation, motion.RestRotation) <= SettleAngleTolerance)
            {
                motion.Rotation = motion.RestRotation;
                motion.Position.y =
                    motion.GroundHeight + VerticalHalfExtent(motion.Rotation, motion.Extents);
                motion.State = PieceState.Resting;
            }

            return;
        }

        motion.Velocity += Physics.gravity * deltaTime;

        // 벽: 이동 방향으로 막혀 있으면 수평 속도를 반사시켜 벽을 넘지 않게 합니다.
        Vector3 horizontalVelocity = new(motion.Velocity.x, 0f, motion.Velocity.z);
        float horizontalSpeed = horizontalVelocity.magnitude;
        if (horizontalSpeed > 0.001f &&
            Physics.Raycast(
                motion.Position,
                horizontalVelocity / horizontalSpeed,
                out RaycastHit wallHit,
                horizontalSpeed * deltaTime + WallProbeMargin,
                environmentMask,
                QueryTriggerInteraction.Ignore) &&
            Mathf.Abs(wallHit.normal.y) < WallNormalMaxY)
        {
            Vector3 wallNormal = wallHit.normal;
            wallNormal.y = 0f;
            horizontalVelocity =
                Vector3.Reflect(horizontalVelocity, wallNormal.normalized) * WallBounce;
            motion.Velocity.x = horizontalVelocity.x;
            motion.Velocity.z = horizontalVelocity.z;
        }

        motion.Position += motion.Velocity * deltaTime;

        // 범위: 반경을 벗어나면 원 위로 되돌리고 바깥 방향 속도를 없앱니다.
        Vector3 offset = motion.Position - scatterCenter;
        offset.y = 0f;
        if (offset.sqrMagnitude > scatterRadius * scatterRadius)
        {
            Vector3 outwardDirection = offset.normalized;
            motion.Position.x = scatterCenter.x + outwardDirection.x * scatterRadius;
            motion.Position.z = scatterCenter.z + outwardDirection.z * scatterRadius;

            float outwardSpeed =
                motion.Velocity.x * outwardDirection.x + motion.Velocity.z * outwardDirection.z;
            if (outwardSpeed > 0f)
            {
                motion.Velocity.x -= outwardDirection.x * outwardSpeed;
                motion.Velocity.z -= outwardDirection.z * outwardSpeed;
            }
        }

        motion.Rotation =
            Quaternion.AngleAxis(motion.SpinSpeed * deltaTime, motion.SpinAxis) * motion.Rotation;

        // 바닥: 조각의 현재 자세에서 중심이 바닥 위로 떠 있어야 하는 높이와 비교합니다.
        motion.GroundHeight = SampleGroundHeight(motion.Position, scatterCenter.y);
        float restHeight =
            motion.GroundHeight + VerticalHalfExtent(motion.Rotation, motion.Extents);
        if (motion.Position.y > restHeight || motion.Velocity.y > 0f)
        {
            return;
        }

        motion.Position.y = restHeight;
        float bounceSpeed = -motion.Velocity.y * bounciness;
        if (bounceSpeed < MinBounceSpeed)
        {
            motion.Velocity = Vector3.zero;
            motion.RestRotation = ResolveRestRotation(motion.Rotation, motion.ThinAxis);
            motion.State = PieceState.Settling;
            return;
        }

        motion.Velocity.y = bounceSpeed;
        motion.Velocity.x *= groundFriction;
        motion.Velocity.z *= groundFriction;
        motion.SpinSpeed *= groundFriction;
    }

    /// <summary>
    /// 조각을 현재 위치의 바닥에 눕힌 상태로 즉시 멈춥니다.
    /// </summary>
    private void PlaceAtRest(ref PieceMotion motion)
    {
        motion.GroundHeight = SampleGroundHeight(motion.Position, transform.position.y);
        motion.Velocity = Vector3.zero;
        motion.RestRotation = ResolveRestRotation(motion.Rotation, motion.ThinAxis);
        motion.Rotation = motion.RestRotation;
        motion.Position.y =
            motion.GroundHeight + VerticalHalfExtent(motion.Rotation, motion.Extents);
        motion.State = PieceState.Resting;
    }

    /// <summary>
    /// 낙하 과정 없이 반경 안의 무작위 위치에 조각을 눕혀 둡니다.
    /// </summary>
    private void SnapToRandomRest(ref PieceMotion motion, Vector3 scatterCenter)
    {
        Vector2 planarOffset = Random.insideUnitCircle * scatterRadius;
        Vector3 direction = new(planarOffset.x, 0f, planarOffset.y);
        float distance = direction.magnitude;

        // 벽 너머에 놓이지 않도록 조각의 원래 위치에서 목표 방향이 막혀 있는지 확인합니다.
        Vector3 probeOrigin = new(scatterCenter.x, motion.Position.y, scatterCenter.z);
        if (distance > 0.001f &&
            Physics.Raycast(
                probeOrigin,
                direction / distance,
                out RaycastHit wallHit,
                distance + WallProbeMargin,
                environmentMask,
                QueryTriggerInteraction.Ignore))
        {
            float clearDistance = Mathf.Max(0f, wallHit.distance - WallProbeMargin);
            direction = direction / distance * clearDistance;
        }

        motion.Position = new Vector3(
            scatterCenter.x + direction.x,
            motion.Position.y,
            scatterCenter.z + direction.z);
        motion.Rotation = Random.rotation;
        PlaceAtRest(ref motion);
    }

    private void BeginReassemble()
    {
        if (reassembleSeconds <= 0f)
        {
            RestoreAlive();
            return;
        }

        pieceRig.CaptureReturnStart();
        reassembleElapsed = 0f;
        phase = ScatterPhase.Reassembling;
    }

    private void TickReassemble()
    {
        reassembleElapsed += Time.deltaTime;
        float progress = Mathf.Clamp01(reassembleElapsed / reassembleSeconds);

        int pieceCount = Mathf.Min(motions.Length, pieceRig.PieceCount);
        for (int i = 0; i < pieceCount; i++)
        {
            float returnDelay = motions[i].ReturnDelay;
            // 늦게 출발한 조각일수록 빨리 날아와 모든 조각이 progress 1에 함께 도착합니다.
            float weight = Mathf.Clamp01((progress - returnDelay) / (1f - returnDelay));
            // 출발과 도착을 부드럽게 만듭니다.
            weight = weight * weight * (3f - 2f * weight);
            pieceRig.BlendToLiveBones(i, weight, reassembleArcHeight);
        }

        if (progress >= 1f)
        {
            RestoreAlive();
        }
    }

    private void RestoreAlive()
    {
        if (pieceRig != null)
        {
            pieceRig.Restore();
        }

        phase = ScatterPhase.Alive;
    }

    private float SampleGroundHeight(Vector3 position, float fallbackHeight)
    {
        Vector3 origin = position + Vector3.up * groundProbeHeight;
        bool hasHit = Physics.Raycast(
            origin,
            Vector3.down,
            out RaycastHit hit,
            groundProbeHeight + groundProbeDistance,
            environmentMask,
            QueryTriggerInteraction.Ignore);
        return hasHit ? hit.point.y : fallbackHeight;
    }

    /// <summary>
    /// 조각의 가장 얇은 축을 구합니다. 이 축이 수직이 되면 가장 넓은 면으로 눕게 됩니다.
    /// </summary>
    private static Vector3 ResolveThinAxis(Vector3 extents)
    {
        if (extents.x <= extents.y && extents.x <= extents.z)
        {
            return Vector3.right;
        }

        return extents.y <= extents.z ? Vector3.up : Vector3.forward;
    }

    /// <summary>
    /// 현재 자세에서 가장 적게 돌려 얇은 축이 수직이 되는 자세를 구합니다.
    /// </summary>
    private static Quaternion ResolveRestRotation(Quaternion rotation, Vector3 thinAxis)
    {
        Vector3 worldThinAxis = rotation * thinAxis;
        Vector3 vertical = worldThinAxis.y >= 0f ? Vector3.up : Vector3.down;
        return Quaternion.FromToRotation(worldThinAxis, vertical) * rotation;
    }

    /// <summary>
    /// 주어진 회전에서 조각(박스로 근사)의 중심부터 가장 낮은 점까지의 높이를 구합니다.
    /// </summary>
    private static float VerticalHalfExtent(Quaternion rotation, Vector3 extents)
    {
        Vector3 right = rotation * Vector3.right;
        Vector3 up = rotation * Vector3.up;
        Vector3 forward = rotation * Vector3.forward;
        return Mathf.Abs(right.y) * extents.x +
               Mathf.Abs(up.y) * extents.y +
               Mathf.Abs(forward.y) * extents.z;
    }

    private static Vector3 RandomHorizontalDirection()
    {
        Vector2 direction = Random.insideUnitCircle;
        if (direction.sqrMagnitude < 0.0001f)
        {
            return Vector3.forward;
        }

        direction.Normalize();
        return new Vector3(direction.x, 0f, direction.y);
    }

    private int BuildEnvironmentMask()
    {
        // 플레이어, 다른 몬스터, 아이템, 시체 위에 뼈가 얹히지 않도록 지형 판정에서 제외합니다.
        int mask = environmentLayers;
        mask &= ~Physics.IgnoreRaycastLayer;
        mask &= ~LayerBit("Character");
        mask &= ~LayerBit("WorldItem");
        mask &= ~LayerBit("CharacterDead");
        return mask;
    }

    private static int LayerBit(string layerName)
    {
        int layer = LayerMask.NameToLayer(layerName);
        return layer >= 0 ? 1 << layer : 0;
    }

    private bool IsNetworkReady()
    {
        return lifeState != null &&
               lifeState.Object != null &&
               lifeState.Object.IsValid;
    }

    private void EnsureReferences()
    {
        if (lifeState == null)
        {
            lifeState = GetComponent<NetworkLifeState>();
        }

        if (health == null)
        {
            health = GetComponent<NetworkHealth>();
        }

        if (skeletonAI == null)
        {
            skeletonAI = GetComponent<SkeletonMonsterAI>();
        }
    }

    private void ApplyDefinition()
    {
        if (skeletonAI == null || skeletonAI.Definition == null)
        {
            return;
        }

        SkeletonSpecialConfig specialConfig = skeletonAI.Definition.Special;
        scatterRadius = Mathf.Max(0.1f, specialConfig.BoneScatterRadius);
        reassembleSeconds = Mathf.Max(0f, specialConfig.BoneReassembleSeconds);
    }

    // 선택했을 때 뼈가 떨어질 수 있는 범위를 Scene 뷰에 표시합니다.
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Vector3 center = transform.position;
        Vector3 previousPoint = center + Vector3.right * scatterRadius;
        for (int i = 1; i <= GizmoSegmentCount; i++)
        {
            float angle = i * Mathf.PI * 2f / GizmoSegmentCount;
            Vector3 point = center +
                            new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * scatterRadius;
            Gizmos.DrawLine(previousPoint, point);
            previousPoint = point;
        }
    }
}
