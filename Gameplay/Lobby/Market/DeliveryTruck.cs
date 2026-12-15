using Fusion;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터 배송] 로비 도로 한쪽 끝에 나타나자마자 반대쪽 끝까지 달리는 배송 트럭입니다.
/// 판매 상자를 수거하는 묶음이면 발송 구역 앞에서 감속해 잠깐 멈췄다가 다시 가속합니다.
/// 경로·출발 Tick·속도·정차 위치만 복제하고 위치는 Tick으로 계산하므로, NetworkTransform 없이 모든 클라이언트가 같은 자리에 그립니다.
/// State Authority는 키네마틱 Rigidbody를 Tick 위치로 옮기고, 움직이는 동안 운전석에 닿은 플레이어는 죽여서, 물건은 그대로 트럭보다 빠르게 도로 밖 위로 쳐내며(한 번 쳐낸 물건과 래그돌은 다시 밀지 않음), 끝 Tick에 Despawn합니다.
/// 짐칸은 막기만 해서, 트렁크 뒤에서 던진 배송 상자가 짐칸에 닿은 것으로 잡혀도 쳐내지 않습니다.
/// 생성·출발·정차는 LobbyTruckDispatcher가 정합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject), typeof(Rigidbody))]
public sealed class DeliveryTruck : NetworkBehaviour
{
    // 피해 게이트만 통과하면 체력과 관계없이 한 번에 죽는 피해량입니다. NetworkHealth가 체력을 0 아래로 깎지 않습니다.
    private const int LethalDamage = 100000;
    private const int HitBufferSize = 8;

    // 운전석에 막혀 맞닿아 있는 플레이어도 겹침으로 잡히도록 판정 상자를 운전석 콜라이더보다 조금 키웁니다.
    private const float HitMargin = 0.1f;

    // 지금 속도를 구할 때 앞뒤로 달린 거리를 비교하는 시간 간격(초)입니다.
    private const float SpeedSampleSeconds = 0.05f;

    [Tooltip("[로비 컴퓨터 배송] 트럭 모델입니다. 호스트에서는 루트가 물리 Tick 위치로 움직이므로 이 모델만 렌더 보간 위치로 옮깁니다.")]
    [SerializeField] private Transform visual;

    [Tooltip("[로비 컴퓨터 배송] 배송 상자가 날아가기 시작하고 판매 상자가 빨려 들어가는 트렁크 위치입니다. 루트의 직계 자식이어야 합니다.")]
    [SerializeField] private Transform trunkSocket;

    [Tooltip("[로비 컴퓨터 배송] 배송 상자가 나오는 트럭 뒷문 영역입니다. 루트 기준 왼쪽 가장자리(X)·아래 가장자리 높이(Y)와 폭·높이(m)이고, 트렁크 소켓 깊이의 뒷면에 놓입니다. 짐칸 뒷면에서 테두리를 뺀 크기로 둡니다.")]
    [SerializeField] private Rect trunkDoor = new(-1.1f, 1f, 2.2f, 1.7f);

    [Tooltip("[로비 컴퓨터 배송] 트럭 앞머리(운전석) 콜라이더입니다. 달리는 동안 여기에 닿은 물건만 쳐내고, 플레이어 사망 판정 상자도 이 크기로 잡습니다.")]
    [SerializeField] private BoxCollider cabCollider;

    [Tooltip("[로비 컴퓨터 배송] 트럭 짐칸 콜라이더입니다. 물건과 플레이어를 막기만 하고 쳐내거나 죽이지 않습니다.")]
    [SerializeField] private BoxCollider cargoCollider;

    [Tooltip("[로비 컴퓨터 배송] 트럭에 닿으면 죽는 대상의 레이어입니다. 플레이어 CharacterController가 있는 Character 레이어를 넣습니다.")]
    [SerializeField] private LayerMask hitLayers;

    [Tooltip("[로비 컴퓨터 배송] 플레이어를 친 순간 충돌음 Cue를 모든 클라이언트에 보낼 연출 전송기입니다.")]
    [SerializeField] private NetworkFeedbackEmitter feedbackEmitter;

    [Tooltip("[로비 컴퓨터 배송] 트럭에 치인 플레이어와 물건을 트럭 기준으로 쳐내는 속도(m/s)입니다. 트럭이 빠르든 느리든 트럭에 대해 항상 이 세기로 쳐내고, 실제로 날아가는 속도는 트럭의 지금 속도가 더해져 트럭보다 늘 빠릅니다.")]
    [Min(0f)]
    [SerializeField] private float hitLaunchSpeed = 10f;

    [Tooltip("[로비 컴퓨터 배송] 트럭에 치인 플레이어와 물건이 진행 방향에서 위로 들려 날아가는 각도(도)입니다.")]
    [Range(0f, 90f)]
    [SerializeField] private float hitLaunchAngle = 15f;

    [Tooltip("[로비 컴퓨터 배송] 트럭에 치인 플레이어와 물건이 진행 방향에서 있던 쪽(트럭 중심선 기준) 바깥으로 꺾여 날아가는 각도(도)입니다. 클수록 도로 옆으로 멀리 떨어집니다.")]
    [Range(0f, 90f)]
    [SerializeField] private float hitLaunchSideAngle = 30f;

    [Tooltip("[로비 컴퓨터 배송] 트럭에 치인 플레이어와 물건이 도는 속도(rad/s)입니다. 다리가 앞으로 쓸려 뒤로 넘어가는 방향으로 돕니다. 5면 초당 약 0.8바퀴 돕니다.")]
    [Min(0f)]
    [SerializeField] private float hitSpinSpeed = 5f;

    [Tooltip("[로비 컴퓨터 판매] 발송 구역 앞에서 멈출 때 감속하는 거리이자 다시 출발할 때 가속하는 거리(m)입니다. 짧을수록 급하게 서고 급하게 출발합니다.")]
    [Min(0.1f)]
    [SerializeField] private float brakeDistance = 7f;

    [Networked] private Vector3 StartPosition { get; set; }
    [Networked] private Vector3 EndPosition { get; set; }
    [Networked] private int DepartTick { get; set; }

    /// <summary>
    /// 경로 끝에 닿아 Despawn되는 Tick입니다. LobbyTruckDispatcher가 다음 트럭 출발을 어림할 때 읽습니다.
    /// </summary>
    [Networked] public int EndTick { get; private set; }

    [Networked] private float Speed { get; set; }

    // 정차할 때 루트가 경로 시작점에서 달린 거리(m)와 서 있는 시간(초)입니다. 정차 시간이 0이면 멈추지 않습니다.
    [Networked] private float StopDistance { get; set; }
    [Networked] private float StopSeconds { get; set; }

    private readonly Collider[] hitBuffer = new Collider[HitBufferSize];
    private Rigidbody body;

    /// <summary>
    /// 트렁크 소켓의 루트 기준 위치입니다. LobbyTruckDispatcher가 발송 구역 앞 정차 거리를 정할 때 씁니다.
    /// </summary>
    public Vector3 TrunkLocalPosition => trunkSocket.localPosition;

    public float BrakeDistance => brakeDistance;

    /// <summary>
    /// 정차 구간 밖에서 일정하게 달리는 속도(m/s)입니다. 엔진 소리가 지금 속도의 비율을 정할 때 씁니다.
    /// </summary>
    public float CruiseSpeed => Speed;

    /// <summary>
    /// 트럭이 달리는 방향입니다. 판매 상자가 트렁크 뒤쪽에서 빨려 들어가는 곡선을 만들 때 씁니다.
    /// </summary>
    public Vector3 Forward => (EndPosition - StartPosition).normalized;

    /// <summary>
    /// 월드 위치를 트럭 경로에 투영했을 때 경로 시작점에서의 거리(m)입니다. 발송 구역 앞 정차 거리를 정할 때 씁니다.
    /// </summary>
    public float GetRouteDistance(Vector3 worldPosition)
    {
        return Vector3.Dot(worldPosition - StartPosition, Forward);
    }

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
    }

    public override void Spawned()
    {
        // 클라이언트는 프리팹 기본 위치로 생성되므로 복제된 경로의 현재 위치로 바로 옮깁니다.
        GetPose(Runner.Tick, out Vector3 position, out Quaternion rotation);
        transform.SetPositionAndRotation(position, rotation);
        body.position = position;
        body.rotation = rotation;
    }

    /// <summary>
    /// LobbyTruckDispatcher가 Spawn의 생성 전 콜백에서 달릴 경로, 출발 Tick, 속도를 기록합니다. 정차 없이 등속으로 달립니다.
    /// </summary>
    internal void InitializeRoute(
        Vector3 startPosition,
        Vector3 endPosition,
        int departTick,
        float speed)
    {
        if (!HasStateAuthority)
        {
            return;
        }

        StartPosition = startPosition;
        EndPosition = endPosition;
        DepartTick = departTick;
        Speed = speed;
        StopDistance = 0f;
        StopSeconds = 0f;
        EndTick = GetTickAtDistance(Vector3.Distance(startPosition, endPosition));
    }

    /// <summary>
    /// 생성 직후 정차 거리와 시간을 정합니다. 경로 시작점에서 stopDistance만큼 달린 곳에 stopSeconds 동안 멈춥니다.
    /// </summary>
    internal void SetStop(float stopDistance, float stopSeconds)
    {
        if (!HasStateAuthority)
        {
            return;
        }

        StopDistance = stopDistance;
        StopSeconds = stopSeconds;
        EndTick = GetTickAtDistance(Vector3.Distance(StartPosition, EndPosition));
    }

    /// <summary>
    /// 정차 시간을 stopSeconds로 늘립니다. 지금보다 짧으면 그대로 둡니다.
    /// 판매가 시작돼 판매할 상자 수가 정해졌을 때 LobbyTruckDispatcher가 부릅니다. 정차 중에 늘려도 서 있는 자리는 같고 출발만 늦어지므로 트럭이 튀지 않습니다.
    /// </summary>
    internal void ExtendStop(float stopSeconds)
    {
        if (!HasStateAuthority || StopSeconds <= 0f || stopSeconds <= StopSeconds)
        {
            return;
        }

        StopSeconds = stopSeconds;
        EndTick = GetTickAtDistance(Vector3.Distance(StartPosition, EndPosition));
    }

    /// <summary>
    /// 루트가 경로 시작점에서 distance만큼 달린 곳에 처음 닿는 Tick입니다. 배송 지점 옆을 지나는 도착 시각과 정차 시각을 정할 때 씁니다.
    /// </summary>
    public int GetTickAtDistance(float distance)
    {
        int tick = DepartTick;
        while (GetDistance((tick - DepartTick) * Runner.DeltaTime) < distance)
        {
            tick++;
        }

        return tick;
    }

    /// <summary>
    /// 정차 지점에 완전히 멈춘 Tick입니다. 정차하지 않는 트럭이면 의미가 없습니다.
    /// </summary>
    public int GetStopStartTick()
    {
        return GetTickAtDistance(StopDistance);
    }

    /// <summary>
    /// 지정한 Tick에 트렁크가 있는 월드 위치입니다. 상자를 던지는 시작 위치와 판매 상자가 빨려 들어가는 위치로 씁니다.
    /// </summary>
    public Vector3 GetTrunkPosition(int tick)
    {
        GetPose(tick, out Vector3 position, out Quaternion rotation);
        return position + rotation * trunkSocket.localPosition;
    }

    /// <summary>
    /// 지정한 Tick에 뒷문 영역 안에서 무작위로 고른, 배송 상자가 나올 월드 위치(상자 바닥 가운데)입니다.
    /// 폭·높이가 boxSize인 상자가 뒷문 밖으로 삐져나오지 않게 고르고, 뒷문에서 backDistance(m)만큼 뒤로 뗍니다.
    /// </summary>
    public Vector3 GetRandomTrunkDoorPoint(int tick, Vector2 boxSize, float backDistance)
    {
        GetPose(tick, out Vector3 position, out Quaternion rotation);
        Vector3 localPoint = new(
            Random.Range(trunkDoor.xMin + 0.5f * boxSize.x, trunkDoor.xMax - 0.5f * boxSize.x),
            Random.Range(trunkDoor.yMin, trunkDoor.yMax - boxSize.y),
            trunkSocket.localPosition.z - backDistance);
        return position + rotation * localPoint;
    }

    /// <summary>
    /// 화면에 그려지는 지금 순간의 속도(m/s)입니다. 엔진 소리가 공회전과 주행 소리를 섞을 때 읽습니다.
    /// </summary>
    public float GetRenderSpeed()
    {
        float elapsedSeconds = (Runner.Tick + Runner.LocalAlpha - DepartTick) * Runner.DeltaTime;
        return (GetDistance(elapsedSeconds + SpeedSampleSeconds) -
                GetDistance(elapsedSeconds - SpeedSampleSeconds)) /
               (2f * SpeedSampleSeconds);
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        int tick = Runner.Tick;
        if (tick >= EndTick)
        {
            Runner.Despawn(Object);
            return;
        }

        GetPose(tick, out Vector3 position, out Quaternion rotation);
        body.MovePosition(position);
        body.MoveRotation(rotation);

        // 정차 중에는 서 있는 차라서 닿아도 죽이지 않습니다.
        float speed = GetTickSpeed(tick);
        if (speed > 0f)
        {
            KillOverlappingPlayers(position, rotation, speed);
        }
    }

    public override void Render()
    {
        GetPose(Runner.Tick + Runner.LocalAlpha, out Vector3 position, out Quaternion rotation);

        // 호스트의 루트는 물리 Tick 위치로 움직이므로 모델만 보간 위치에 둡니다.
        // 클라이언트는 루트를 옮겨 로컬 플레이어의 CharacterController가 보이는 트럭 위치와 부딪히게 합니다.
        if (HasStateAuthority)
        {
            visual.SetPositionAndRotation(position, rotation);
        }
        else
        {
            transform.SetPositionAndRotation(position, rotation);
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        KnockAway(collision);
    }

    // 서 있는 트럭에 기대 있던 물건은 트럭이 출발해 닿은 채 밀기 시작할 때 쳐냅니다.
    private void OnCollisionStay(Collision collision)
    {
        KnockAway(collision);
    }

    // 달리는 트럭의 운전석에 닿은 물건을 치인 플레이어와 같은 방식으로 한 번 쳐내고, 그 뒤로는 트럭과 부딪히지 않게 해 다시 밀지 않습니다.
    // 짐칸에 닿은 물건과 서 있는 트럭은 쳐내지 않고 충돌도 그대로 두어, 막히기만 하고 차체 안으로 빠지지 않게 합니다.
    private void KnockAway(Collision collision)
    {
        Rigidbody other = collision.rigidbody;
        if (!IsSimulatedBody(other) || collision.GetContact(0).thisCollider != cabCollider)
        {
            return;
        }

        int tick = Runner.Tick;
        float speed = GetTickSpeed(tick);
        if (speed <= 0f)
        {
            return;
        }

        GetPose(tick, out Vector3 position, out Quaternion rotation);
        GetLaunch(other.position, position, rotation, speed, out Vector3 launchVelocity, out Vector3 launchAngularVelocity);
        other.linearVelocity = launchVelocity;
        other.angularVelocity = launchAngularVelocity;
        Physics.IgnoreCollision(cabCollider, collision.collider, true);
        Physics.IgnoreCollision(cargoCollider, collision.collider, true);
    }

    // 물리는 호스트만 계산하므로 접촉 처리도 호스트에서, 물리로 움직이는 물건에만 합니다.
    private bool IsSimulatedBody(Rigidbody other)
    {
        return Object != null &&
               Object.IsValid &&
               HasStateAuthority &&
               other != null &&
               !other.isKinematic;
    }

    private void KillOverlappingPlayers(Vector3 position, Quaternion rotation, float speed)
    {
        // autoSyncTransforms가 꺼져 있으므로 콜라이더 대신 이번 Tick 위치로 판정 상자를 직접 계산합니다.
        Vector3 center = position + rotation * cabCollider.center;
        Vector3 halfExtents = cabCollider.size * 0.5f + Vector3.one * HitMargin;
        int count = Physics.OverlapBoxNonAlloc(
            center,
            halfExtents,
            hitBuffer,
            rotation,
            hitLayers,
            QueryTriggerInteraction.Ignore);
        Vector3 direction = rotation * Vector3.forward;
        for (int index = 0; index < count; index++)
        {
            if (!DamageTargetResolver.TryResolve(hitBuffer[index], out DamageTarget target))
            {
                continue;
            }

            GetLaunch(
                target.TargetTransform.position,
                position,
                rotation,
                speed,
                out Vector3 launchVelocity,
                out Vector3 launchAngularVelocity);

            // 피격 직후 무적으로 막혀도 트럭에 겹쳐 있는 동안 매 Tick 다시 시도합니다. 이미 죽었으면 NetworkHealth가 거절합니다.
            DamageRequest request = new(
                LethalDamage,
                Object,
                Object,
                target.TargetTransform.position,
                direction,
                DamageType.Environment,
                launchVelocity: launchVelocity,
                launchAngularVelocity: launchAngularVelocity);
            // 무적이나 이미 죽어서 거절된 시도는 소리 없이 넘기고, 실제로 친 순간에만 충돌음을 냅니다.
            if (target.Receiver.TryApplyDamage(request, out _))
            {
                feedbackEmitter.EmitOneShot(FeedbackCueId.TruckHit, FeedbackAudience.AllClients, PlayerRef.None);
            }
        }
    }

    /// <summary>
    /// 트럭에 치인 대상이 날아갈 속도와 각속도입니다. 트럭의 지금 속도를 그대로 이어받고 그 위에 트럭 기준 같은 세기로,
    /// 트럭 중심선 기준 대상이 있던 쪽으로 꺾여 도로 밖 위로 날아가고 다리가 쓸려 뒤로 돕니다. 그래서 트럭이 쳐낸 대상을 따라잡지 않습니다.
    /// </summary>
    private void GetLaunch(
        Vector3 targetPosition,
        Vector3 position,
        Quaternion rotation,
        float truckSpeed,
        out Vector3 velocity,
        out Vector3 angularVelocity)
    {
        float side = Vector3.Dot(targetPosition - position, rotation * Vector3.right) >= 0f ? 1f : -1f;
        Quaternion launchRotation = rotation * Quaternion.Euler(0f, side * hitLaunchSideAngle, 0f);
        velocity = rotation * Vector3.forward * truckSpeed +
                   launchRotation * Quaternion.Euler(-hitLaunchAngle, 0f, 0f) * Vector3.forward * hitLaunchSpeed;
        angularVelocity = launchRotation * Vector3.left * hitSpinSpeed;
    }

    /// <summary>
    /// 직전 Tick부터 이번 Tick까지 달린 거리로 구한 속도(m/s)입니다. 정차 중이면 0입니다.
    /// </summary>
    private float GetTickSpeed(int tick)
    {
        float deltaTime = Runner.DeltaTime;
        return (GetDistance((tick - DepartTick) * deltaTime) -
                GetDistance((tick - 1 - DepartTick) * deltaTime)) /
               deltaTime;
    }

    private void OnDrawGizmosSelected()
    {
        if (trunkSocket == null)
        {
            return;
        }

        // 배송 상자가 나오는 뒷문 영역을 씬에서 맞춰 볼 수 있게 그립니다.
        Gizmos.color = new Color(0.9f, 0.6f, 0.2f, 0.8f);
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(
            new Vector3(trunkDoor.center.x, trunkDoor.center.y, trunkSocket.localPosition.z),
            new Vector3(trunkDoor.width, trunkDoor.height, 0f));
    }

    private void GetPose(float tick, out Vector3 position, out Quaternion rotation)
    {
        Vector3 route = EndPosition - StartPosition;
        float routeLength = route.magnitude;
        float distance = Mathf.Min(GetDistance((tick - DepartTick) * Runner.DeltaTime), routeLength);
        position = routeLength > Mathf.Epsilon
            ? StartPosition + route * (distance / routeLength)
            : StartPosition;
        rotation = routeLength > Mathf.Epsilon
            ? Quaternion.LookRotation(route, Vector3.up)
            : transform.rotation;
    }

    /// <summary>
    /// 출발 뒤 elapsedSeconds초에 루트가 경로 시작점에서 달린 거리(m)입니다.
    /// 정차가 있으면 등속 → 등감속(정차 지점 앞 감속 거리부터) → 정지 → 등가속(감속 거리만큼) → 등속 순서로 달립니다.
    /// </summary>
    private float GetDistance(float elapsedSeconds)
    {
        if (elapsedSeconds <= 0f)
        {
            return 0f;
        }

        if (StopSeconds <= 0f)
        {
            return Speed * elapsedSeconds;
        }

        float brakeStart = StopDistance - brakeDistance;
        float rampSeconds = 2f * brakeDistance / Speed;
        float halfAcceleration = Speed * Speed / (4f * brakeDistance);
        float time = elapsedSeconds - brakeStart / Speed;
        if (time < 0f)
        {
            return Speed * elapsedSeconds;
        }

        if (time < rampSeconds)
        {
            return brakeStart + Speed * time - halfAcceleration * time * time;
        }

        time -= rampSeconds;
        if (time < StopSeconds)
        {
            return StopDistance;
        }

        time -= StopSeconds;
        if (time < rampSeconds)
        {
            return StopDistance + halfAcceleration * time * time;
        }

        return StopDistance + brakeDistance + Speed * (time - rampSeconds);
    }
}
