using Fusion;
using UnityEngine;

/// <summary>
/// 권한을 가진 플레이어를 연결된 목적지로 순간이동시킵니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class AreaTeleporter : MonoBehaviour
{
    private static readonly Color DestinationGizmoColor =
        new Color(0.2f, 0.85f, 1f, 1f);

    [Tooltip("플레이어가 이동할 도착 지점입니다.")]
    [SerializeField] private AreaTransitionDestination destination;
    [Tooltip("순간 이동 직후 다른 전환이 실행되지 않도록 막는 시간입니다.")]
    [SerializeField, Min(0f)] private float teleportCooldown = 0.5f;
    [Tooltip("순간 이동에 성공했을 때 이동한 플레이어 본인에게만 재생할 연출 Cue입니다. 연출을 재생하는 쪽의 FeedbackPlayer에 연결된 Cue를 지정하며, None이면 재생하지 않습니다.")]
    [SerializeField] private FeedbackCueId teleportCue = FeedbackCueId.None;
    [Tooltip("연출을 재생할 도착 쪽 Emitter입니다. 도착 지점의 문처럼 소리가 나야 하는 위치의 오브젝트를 지정합니다. 비워 두면 이동한 플레이어 쪽에서 재생합니다.")]
    [SerializeField] private NetworkFeedbackEmitter arrivalFeedbackEmitter;
    private NetworkObject transitionObject;

    internal NetworkObject TransitionObject => transitionObject;

    /// <summary>
    /// 이 문이 플레이어를 보내는 도착 지점입니다. 나침반이 다른 구역으로 가는 문을 찾을 때(AreaPositionLocator) 읽기만 합니다.
    /// </summary>
    public AreaTransitionDestination Destination => destination;

    private void Awake()
    {
        transitionObject = GetComponent<NetworkObject>();
    }

    public bool TryTeleport(PlayerAreaTransitionController player)
    {
        if (player == null ||
            player.Object == null ||
            !player.Object.HasStateAuthority ||
            transitionObject == null ||
            !transitionObject.IsValid ||
            !transitionObject.HasStateAuthority ||
            transitionObject.Runner != player.Runner ||
            !player.TryGetComponent(
                out NetworkCharacterController networkController))
        {
            return false;
        }

        if (destination == null)
        {
            Debug.LogWarning(
                $"{nameof(AreaTeleporter)}: 목적지가 연결되지 않았습니다.",
                this);
            return false;
        }

        if (!player.TryGetComponent(out PlayerAreaState areaState))
        {
            Debug.LogWarning(
                $"{nameof(AreaTeleporter)}: 플레이어 구역 상태 컴포넌트가 없습니다.",
                player);
            return false;
        }

        if (!player.IsTeleportCooldownReady())
        {
            return false;
        }

        if (!areaState.TrySetArea(destination.Area))
        {
            return false;
        }

        player.TryBeginTeleportCooldown(teleportCooldown);
        Quaternion currentRotation = player.transform.rotation;
        Quaternion arrivalRotation =
            destination.GetArrivalRotation(currentRotation);
        networkController.Teleport(
            destination.GetArrivalPosition(),
            arrivalRotation);

        // 도착 방향이 바뀐 경우에만 시선을 맞춰 클라이언트 누적 시선이 방향을 되돌리지 않게 합니다.
        if (Quaternion.Angle(currentRotation, arrivalRotation) > 0.01f &&
            player.TryGetComponent(out PlayerLook look))
        {
            look.SnapYaw(arrivalRotation.eulerAngles.y);
        }

        PlayTeleportFeedback(player);
        return true;
    }

    private void PlayTeleportFeedback(PlayerAreaTransitionController player)
    {
        if (teleportCue == FeedbackCueId.None)
        {
            return;
        }

        PlayerRef traveler = player.Object.InputAuthority;

        // 이동한 플레이어는 이 지점에서 멀어지므로 텔레포터가 아닌 도착 쪽에서 재생하고,
        // 도착 쪽 Emitter가 없으면 플레이어 쪽에서 재생합니다.
        if (arrivalFeedbackEmitter != null &&
            arrivalFeedbackEmitter.Object != null &&
            arrivalFeedbackEmitter.Object.IsValid &&
            arrivalFeedbackEmitter.EmitOneShot(
                teleportCue,
                FeedbackAudience.OwnerOnly,
                traveler))
        {
            return;
        }

        if (player.TryGetComponent(out NetworkFeedbackEmitter playerEmitter))
        {
            playerEmitter.EmitOneShot(
                teleportCue,
                FeedbackAudience.OwnerOnly,
                traveler);
        }
    }

    private void OnValidate()
    {
        teleportCooldown = Mathf.Max(0f, teleportCooldown);
    }

    private void OnDrawGizmosSelected()
    {
        if (destination == null)
        {
            return;
        }

        Gizmos.color = DestinationGizmoColor;
        Gizmos.DrawLine(transform.position, destination.transform.position);
        Gizmos.DrawWireSphere(destination.transform.position, 0.2f);
    }
}
