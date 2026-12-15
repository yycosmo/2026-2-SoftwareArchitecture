using UnityEngine;

/// <summary>
/// Trigger에 진입한 권한 플레이어를 연결된 전환 컴포넌트에 전달합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Collider), typeof(AreaTeleporter))]
public sealed class TriggerTransitionActivator : MonoBehaviour
{
    private AreaTeleporter teleporter;
    private Collider triggerCollider;

    private void Awake()
    {
        teleporter = GetComponent<AreaTeleporter>();
        triggerCollider = GetComponent<Collider>();
        if (triggerCollider == null || !triggerCollider.isTrigger)
        {
            Debug.LogError(
                $"{nameof(TriggerTransitionActivator)}: 자동 전환에는 Is Trigger가 활성화된 Collider가 필요합니다.",
                this);
            enabled = false;
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        if (!TryGetPlayerTransitionController(
                other,
                out PlayerAreaTransitionController player))
        {
            return;
        }

        teleporter?.TryTeleport(player);
    }

    private static bool TryGetPlayerTransitionController(
        Collider hitCollider,
        out PlayerAreaTransitionController player)
    {
        player = null;
        if (hitCollider == null)
        {
            return false;
        }

        player =
            hitCollider.GetComponentInParent<PlayerAreaTransitionController>();
        if (player != null)
        {
            return true;
        }

        Transform rootTransform = hitCollider.transform.root;
        if (rootTransform != null)
        {
            player =
                rootTransform.GetComponent<PlayerAreaTransitionController>();
        }

        return player != null;
    }
}
