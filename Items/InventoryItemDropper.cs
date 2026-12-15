using Fusion;
using UnityEngine;

public class InventoryItemDropper : NetworkBehaviour
{
    // 시선 끝이 막혀 있으면 눈 쪽으로 이만큼씩 물러나며 빈 자리를 찾습니다.
    private const float BackoffStep = 0.1f;

    // 놓은 자리 아래에 바닥이 있는지 확인하는 거리입니다. 맵 밖 허공으로 떨어뜨리는 것만 막습니다.
    private const float FloorSearchDistance = 100f;

    // 던질 때는 팔을 뻗은 자리가 아니라 눈에서 이만큼(m) 앞, 몸 가까이에서 출발시킵니다.
    private const float TossStartDistance = 0.4f;

    // 던지는 방향에 더하는 위쪽 성분입니다. 겨눈 방향으로 곧게 쏘지 않고 포물선으로 툭 던지게 합니다.
    private const float TossLift = 0.35f;

    // 던질 때 함께 주는 회전의 빠르기입니다. 던지는 속력 1m/s마다 이만큼(rad/s) 앞으로 구르게 돌립니다.
    private const float TossSpinPerSpeed = 2f;

    // 던질 때마다 회전이 똑같지 않도록 회전축을 기울이는 정도와 빠르기를 흔드는 비율입니다.
    private const float TossSpinAxisJitter = 0.5f;
    private const float TossSpinSpeedJitter = 0.3f;

    [Header("드롭 설정")]
    [Tooltip("눈에서 시선 방향으로 팔을 뻗어 놓는 거리입니다. 시선이 바닥이나 가구에 닿으면 그 앞에, 아니면 이 거리 끝 허공에 놓고 떨어뜨립니다.")]
    [SerializeField, Min(0.1f)] private float dropMaxDistance = 1f;

    [Tooltip("현재 위치보다 얼마나 위에서 바닥 탐색 레이캐스트를 시작할지 정합니다.")]
    [SerializeField, Min(0f)] private float dropRayStartHeight = 0.5f;

    [Tooltip("놓을 때 들고 있던 점의 속도를 물려주는 최대 속도입니다. 고감도로 화면을 휙 돌려도 이보다 빠르게 날아가지 않습니다. 1kg 이하에 그대로 적용하고, 더 무거우면 무게(kg)로 나눈 만큼만 허용합니다. 단위는 m/s입니다.")]
    [SerializeField, Min(0f)] private float maximumReleaseSpeed = 8f;

    WorldItemPhysics worldItemPhysics;

    public void Initialize(WorldItemPhysics origin)
    {
        worldItemPhysics = origin;
    }

    /// <param name="viewDirection">
    /// 시선 기준으로 내려놓을 방향입니다. 가방 창에서 커서가 가리킨 쪽으로 버릴 때 씁니다. null이면 시선 정면입니다.
    /// </param>
    /// <param name="tossSpeed">
    /// 내려놓는 방향으로 던지는 속력입니다. 1kg보다 무거우면 무게(kg)로 나눈 만큼만 줍니다. 단위는 m/s입니다.
    /// 0이면 던지지 않고 팔을 뻗은 자리에 그대로 놓습니다.
    /// 0보다 크면 몸 가까이에서 무작위 자세로 출발해 약간 위로 포물선을 그리며 날아가고, 속력에 비례해 앞으로 구르는 회전(dropAngularVelocity)도 받습니다.
    /// </param>
    public bool TryFindDropPose(
        NetworkObject playerObject,
        bool useRequestedDropPose,
        Vector3 requestedDropPosition,
        Quaternion requestedDropRotation,
        Vector3? viewDirection,
        float tossSpeed,
        out Vector3 dropPosition,
        out Quaternion dropRotation,
        out Vector3 recoveryPosition,
        out Vector3 dropVelocity,
        out Vector3 dropAngularVelocity)
    {
        dropPosition = transform.position;
        dropRotation = transform.rotation;
        recoveryPosition = transform.position;
        dropVelocity = Vector3.zero;
        dropAngularVelocity = Vector3.zero;

        if (worldItemPhysics == null ||
            !playerObject.TryGetComponent(out IPlayerInventoryView inventory))
        {
            return false;
        }

        // 주변에 둘러 놓는 요청 Pose는 들고 있던 점이 아니므로 속도를 물려주지 않습니다.
        if (useRequestedDropPose)
        {
            dropPosition = requestedDropPosition;
            dropRotation = requestedDropRotation;
            return TryGetDropRecoveryPosition(
                dropPosition,
                dropRotation,
                playerObject,
                out recoveryPosition);
        }

        if (!inventory.TryGetSimulationView(
                out Vector3 eyePosition,
                out Quaternion viewRotation) ||
            !TryGetCarryPose(inventory, out _, out Quaternion carryRotation))
        {
            return false;
        }

        // 휴대 Pose는 시선이나 손 기울기를 따라 기울어 있으므로 내려놓을 때는 수평 방향만 남깁니다.
        // 던질 때는 가방이나 손 칸에서 막 꺼낸 물건이므로, 반듯이 선 자세 대신 매번 다른 자세로 나타나게 합니다.
        bool isToss = tossSpeed > 0f;
        dropRotation = isToss
            ? Random.rotation
            : Quaternion.Euler(0f, carryRotation.eulerAngles.y, 0f);

        // 시선 끝(막힌 곳 또는 최대 거리)에서 눈 쪽으로 물러나며 관통 없는 첫 자리에 놓습니다.
        // 화면 안의 점은 항상 시선 앞쪽이므로, 앞을 향하지 않는 방향은 정면으로 취급합니다.
        Vector3 lookDirection = viewRotation *
                                (viewDirection.HasValue && viewDirection.Value.z > 0f
                                    ? viewDirection.Value.normalized
                                    : Vector3.forward);
        float distance = worldItemPhysics.GetLookHitDistance(
            eyePosition,
            lookDirection,
            isToss ? Mathf.Min(TossStartDistance, dropMaxDistance) : dropMaxDistance,
            playerObject);
        while (true)
        {
            dropPosition = eyePosition + lookDirection * distance;
            if (TryGetDropRecoveryPosition(
                    dropPosition,
                    dropRotation,
                    playerObject,
                    out recoveryPosition))
            {
                // 화면을 돌리거나 움직이며 놓으면 시선을 따라 움직이던 놓는 자리의 속도를 그대로 물려줍니다.
                // 밀려날 때와 같이 1kg 이하는 같은 상한, 무거울수록 낮은 상한을 둬 무거운 것은 세게 던질 수 없게 합니다.
                // 가방 창에서 버릴 때는 시점이 고정이라 물려줄 속도가 없으므로, 버린 방향으로 던지는 속도를 더합니다.
                float massDivisor = Mathf.Max(1f, worldItemPhysics.Mass);
                Vector3 inheritedVelocity =
                    inventory.GetViewAttachedPointVelocity(dropPosition);
                if (!isToss)
                {
                    dropVelocity = Vector3.ClampMagnitude(
                        inheritedVelocity,
                        maximumReleaseSpeed / massDivisor);
                    return true;
                }

                float appliedTossSpeed = tossSpeed / massDivisor;
                Vector3 tossDirection =
                    (lookDirection + Vector3.up * TossLift).normalized;
                dropVelocity = Vector3.ClampMagnitude(
                    inheritedVelocity + tossDirection * appliedTossSpeed,
                    maximumReleaseSpeed / massDivisor);

                // 손을 떠나며 걸리는 회전입니다. 시선의 오른쪽 축을 기준으로 윗부분이 던진 쪽으로 넘어가게 돌리되,
                // 던질 때마다 축과 빠르기를 조금씩 달리합니다. 버리기는 State Authority에서만 판정하므로 난수를 그대로 씁니다.
                Vector3 spinAxis =
                    (viewRotation * Vector3.right +
                     Random.insideUnitSphere * TossSpinAxisJitter).normalized;
                float spinSpeed =
                    appliedTossSpeed * TossSpinPerSpeed *
                    Random.Range(1f - TossSpinSpeedJitter, 1f + TossSpinSpeedJitter);
                dropAngularVelocity = spinAxis * spinSpeed;
                return true;
            }

            if (distance <= 0f)
            {
                return false;
            }

            distance = Mathf.Max(0f, distance - BackoffStep);
        }
    }

    private bool TryGetDropRecoveryPosition(
        Vector3 position,
        Quaternion rotation,
        NetworkObject playerObject,
        out Vector3 recoveryPosition)
        => worldItemPhysics.TryGetDropRecoveryPosition(
            position,
            rotation,
            playerObject,
            dropRayStartHeight,
            FloorSearchDistance,
            out recoveryPosition);

    /// <summary>
    /// 지금 손에 들려 있는 자리입니다. 한 손 아이템은 앞면이 든 사람을 향하게 돌린 회전을, 양손 아이템은 오른손 소켓 기준 오프셋까지 더합니다.
    /// </summary>
    private bool TryGetCarryPose(
        IPlayerInventoryView inventory,
        out Vector3 position,
        out Quaternion rotation)
    {
        if (!TryGetComponent(out TwoHandedItem twoHanded))
        {
            bool hasPose = inventory.TryGetCarryPose(
                ItemCarryPose.Default,
                out position,
                out rotation);
            rotation *= GetComponent<InventoryItem>().CarryFacing;
            return hasPose;
        }

        if (!inventory.TryGetCarryPose(
                ItemCarryPose.TwoHanded,
                out Vector3 socketPosition,
                out Quaternion socketRotation))
        {
            position = transform.position;
            rotation = transform.rotation;
            return false;
        }

        twoHanded.ResolveCarryPose(
            socketPosition,
            socketRotation,
            out position,
            out rotation);
        return true;
    }

    public void CheckOnValidate()
    {
        dropRayStartHeight = Mathf.Max(0f, dropRayStartHeight);
        maximumReleaseSpeed = Mathf.Max(0f, maximumReleaseSpeed);
    }
}
