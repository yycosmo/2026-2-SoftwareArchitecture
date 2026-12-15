using UnityEngine;

/// <summary>
/// 가구 컨트롤러의 네트워크 상태에서 계산한 열림 진행도를 문짝 회전·서랍 이동으로 표현하는 뷰입니다.
/// 상태를 소유하지 않으며, 늦게 들어온 클라이언트도 첫 프레임부터 올바른 자세를 봅니다.
/// 상태 권한 측은 컨트롤러가 Rigidbody를 틱 자세로 옮기므로 덮어쓰지 않습니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(CabinetLeafController))]
public sealed class CabinetLeafSwing : MonoBehaviour
{
    private CabinetLeafController leafController;

    private void Awake()
    {
        leafController = GetComponent<CabinetLeafController>();
    }

    private void LateUpdate()
    {
        if (leafController == null ||
            !leafController.HasRequiredReferences ||
            !leafController.IsSpawned ||
            leafController.HasStateAuthority)
        {
            return;
        }

        CabinetLeafInteractable[] leaves = leafController.Leaves;
        for (int i = 0; i < leaves.Length; i++)
        {
            leafController.GetLeafPose(
                i,
                leafController.GetRenderOpenProgress(i),
                out Quaternion localRotation,
                out Vector3 localPosition);
            Transform leaf = leaves[i].transform;
            leaf.localRotation = localRotation;
            leaf.localPosition = localPosition;
        }
    }
}
