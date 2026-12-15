using UnityEngine;

/// <summary>
/// 문 컨트롤러의 네트워크 상태에서 계산한 열림 진행도를 문짝 힌지 회전으로 표현하는 뷰입니다.
/// 상태를 소유하지 않으며, 늦게 들어온 클라이언트도 첫 프레임부터 올바른 자세를 봅니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(OpenableDoorController))]
public sealed class OpenableDoorLeafSwing : MonoBehaviour
{
    private OpenableDoorController doorController;

    private void Awake()
    {
        doorController = GetComponent<OpenableDoorController>();
    }

    private void LateUpdate()
    {
        if (doorController == null ||
            !doorController.HasRequiredReferences ||
            !doorController.IsSpawned)
        {
            return;
        }

        doorController.GetLeafLocalPose(
            doorController.RenderOpenProgress,
            out Vector3 localPosition,
            out Quaternion localRotation);
        Transform leaf = doorController.DoorLeaf;
        leaf.localPosition = localPosition;
        leaf.localRotation = localRotation;
    }
}
