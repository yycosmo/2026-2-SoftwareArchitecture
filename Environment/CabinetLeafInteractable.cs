using System;
using UnityEngine;

/// <summary>
/// 가구 문짝·서랍 하나의 짧은 Context 입력을 부모 컨트롤러의 열기·닫기 요청으로 연결합니다.
/// 열리는 방식은 힌지 회전 각도와 밀어 빼는 거리로 지정합니다.
/// </summary>
public sealed class CabinetLeafInteractable : EnvironmentInteractableBehaviour
{
    [Tooltip("완전히 열렸을 때 닫힌 로컬 회전 기준 openAxis 축 회전 각도(도)입니다. 서랍은 0으로 둡니다.")]
    [SerializeField] private float openAngle;

    [Tooltip("힌지 회전축(닫힌 로컬 기준)입니다. 여닫이 문짝은 Y, 아래로 젖히는 트렁크 문은 가로축입니다.")]
    [SerializeField] private Vector3 openAxis = Vector3.up;

    [Tooltip("완전히 열렸을 때 로컬 +Z로 밀려 나오는 거리(m)입니다. 문짝은 0으로 둡니다.")]
    [SerializeField, Min(0f)] private float slideDistance;

    [Tooltip("양쪽 문에서 함께 열리고 닫히는 반대쪽 문짝입니다. 외짝 문이나 서랍은 비워 둡니다.")]
    [SerializeField] private CabinetLeafInteractable pairedLeaf;

    private CabinetLeafController leafController;
    private int leafIndex = -1;

    public float OpenAngle => openAngle;
    public Vector3 OpenAxis => openAxis;
    public float SlideDistance => slideDistance;
    public CabinetLeafInteractable PairedLeaf => pairedLeaf;

    private CabinetLeafController Controller
    {
        get
        {
            if (leafController == null)
            {
                leafController = GetComponentInParent<CabinetLeafController>();
                leafIndex = leafController != null && leafController.Leaves != null
                    ? Array.IndexOf(leafController.Leaves, this)
                    : -1;
            }

            return leafController;
        }
    }

    protected override bool HasRequiredActions =>
        Controller != null && leafIndex >= 0;

    protected override string MissingActionsWarning =>
        "부모 CabinetLeafController에 등록되지 않아 상호작용을 비활성화합니다.";

    protected override EnvironmentInteractionInfo GetInteractionInfo(
        IEnvironmentInteractor interactor)
    {
        return CreateInteractionInfo(
            EnvironmentInteractionMode.Press,
            Controller.IsOpen(leafIndex) ? "Close" : "Open");
    }

    protected override void ExecuteInteraction(
        IEnvironmentInteractor interactor,
        EnvironmentInteractionMode mode)
    {
        if (Controller == null || Controller.Object == null)
        {
            return;
        }

        bool shouldOpen = !Controller.IsOpen(leafIndex);
        TryRequestAuthorizedInteraction(
            interactor,
            Controller.Object,
            InteractionSlot.Context,
            mode,
            CabinetLeafController.ToOptionId(leafIndex, shouldOpen));
    }
}
