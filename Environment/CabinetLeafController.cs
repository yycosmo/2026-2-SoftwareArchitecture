using Fusion;
using UnityEngine;

/// <summary>
/// 가구 하나에 달린 문짝·서랍들의 열림 상태를 소유하고 열기·닫기 요청을 검증합니다.
/// 문짝마다 목표 상태 비트와 전환 시작 틱을 동기화해 모든 피어가 같은 자세를 계산합니다.
/// 상태 권한 측은 문짝의 kinematic Rigidbody를 틱 자세로 옮겨, 안에 넣은 아이템이 서랍에 실려 움직이고
/// 닫히는 문짝에 밀려 들어가게 합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class CabinetLeafController : NetworkBehaviour, IAuthorizedInteractionHandler
{
    public const int MaxLeaves = 8;

    [Tooltip("이 가구의 문짝·서랍 상호작용 컴포넌트입니다. 순서가 네트워크 인덱스가 되므로 바꾸지 않습니다.")]
    [SerializeField] private CabinetLeafInteractable[] leaves;

    [Tooltip("문짝이 완전히 열리거나 닫히는 데 걸리는 시간(초)입니다.")]
    [SerializeField, Min(0f)] private float swingDuration = 0.6f;

    private Quaternion[] closedLocalRotations;
    private Vector3[] closedLocalPositions;
    private Rigidbody[] leafBodies;
    private float[] appliedProgress;

    [Networked] private int OpenMask { get; set; }

    [Networked, Capacity(MaxLeaves)]
    private NetworkArray<int> TransitionStartTicks => default;

    public CabinetLeafInteractable[] Leaves => leaves;
    public float SwingDuration => swingDuration;
    public bool IsSpawned => Object != null && Object.IsValid;

    public bool HasRequiredReferences
    {
        get
        {
            if (leaves == null || leaves.Length == 0 || leaves.Length > MaxLeaves)
            {
                return false;
            }

            foreach (CabinetLeafInteractable leaf in leaves)
            {
                if (leaf == null)
                {
                    return false;
                }
            }

            return true;
        }
    }

    private void Awake()
    {
        if (!HasRequiredReferences)
        {
            Debug.LogError(
                $"{nameof(CabinetLeafController)}: 문짝을 1~{MaxLeaves}개 연결해야 합니다.",
                this);
            enabled = false;
            return;
        }

        closedLocalRotations = new Quaternion[leaves.Length];
        closedLocalPositions = new Vector3[leaves.Length];
        leafBodies = new Rigidbody[leaves.Length];
        appliedProgress = new float[leaves.Length];
        for (int i = 0; i < leaves.Length; i++)
        {
            closedLocalRotations[i] = leaves[i].transform.localRotation;
            closedLocalPositions[i] = leaves[i].transform.localPosition;
            appliedProgress[i] = -1f;
            if (!leaves[i].TryGetComponent(out leafBodies[i]))
            {
                Debug.LogError(
                    $"{nameof(CabinetLeafController)}: 문짝 {leaves[i].name}에 kinematic Rigidbody가 없습니다.",
                    this);
                enabled = false;
                return;
            }
        }
    }

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (!HasStateAuthority || Object.IsResume)
        {
            return;
        }

        // 닫힘 진행도는 1 - 경과비율이라 시작 틱을 현재 틱으로 두면 "방금 닫히기 시작한" 상태가 되어
        // 첫 틱에 서랍이 완전히 열린 자세로 튀어나갔다가 닫힙니다. 그러면 안에 놓인 아이템이 바닥을 잃고 떨어지므로,
        // 닫힘 전환이 이미 끝난 과거 틱을 시작 틱으로 넣어 첫 틱부터 닫힌 자세로 둡니다.
        int settledStartTick = Runner.Tick - GetSwingDurationTicks();

        OpenMask = 0;
        for (int i = 0; i < leaves.Length; i++)
        {
            TransitionStartTicks.Set(i, settledStartTick);
        }
    }

    /// <summary>
    /// 문짝 하나가 완전히 열리거나 닫히는 데 걸리는 틱 수입니다. 소수 틱은 올림해 전환이 확실히 끝난 시점을 가리킵니다.
    /// </summary>
    private int GetSwingDurationTicks()
    {
        return Runner.DeltaTime > Mathf.Epsilon
            ? Mathf.CeilToInt(swingDuration / Runner.DeltaTime)
            : 0;
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        for (int i = 0; i < leaves.Length; i++)
        {
            // 멈춘 문짝까지 매 틱 옮기면 그 위에 놓인 아이템이 잠들지 못합니다.
            float progress = GetSimulationOpenProgress(i);
            if (progress == appliedProgress[i])
            {
                continue;
            }

            appliedProgress[i] = progress;
            GetLeafPose(i, progress, out Quaternion localRotation, out Vector3 localPosition);
            Transform parent = leaves[i].transform.parent;
            leafBodies[i].MovePosition(parent.TransformPoint(localPosition));
            leafBodies[i].MoveRotation(parent.rotation * localRotation);
        }
    }

    public bool IsOpen(int index)
    {
        return IsSpawned && (OpenMask & (1 << index)) != 0;
    }

    /// <summary>렌더 보간을 포함한 열림 진행도(0=닫힘, 1=열림)입니다.</summary>
    public float GetRenderOpenProgress(int index)
    {
        if (!IsSpawned || Runner == null)
        {
            return 0f;
        }

        float transitionProgress = OpenableDoorSwingMath.ProgressFromTicks(
            Runner.Tick,
            TransitionStartTicks[index],
            Runner.LocalAlpha,
            Runner.DeltaTime,
            swingDuration);
        return IsOpen(index) ? transitionProgress : 1f - transitionProgress;
    }

    public void GetLeafPose(
        int index,
        float openProgress,
        out Quaternion localRotation,
        out Vector3 localPosition)
    {
        CabinetLeafInteractable leaf = leaves[index];
        Quaternion closedRotation = closedLocalRotations[index];
        float progress = Mathf.Clamp01(openProgress);
        localRotation = closedRotation * Quaternion.AngleAxis(
            Mathf.SmoothStep(0f, leaf.OpenAngle, progress),
            leaf.OpenAxis);
        float slide = Mathf.SmoothStep(0f, leaf.SlideDistance, progress);
        localPosition = closedLocalPositions[index] +
            closedRotation * Vector3.forward * slide;
    }

    /// <summary>
    /// 상태 권한 측에서 문짝의 목표 상태를 바꿉니다. 전환 중이면 현재 진행도에서 이어가고,
    /// 양쪽 문은 짝이 되는 문짝도 같은 시작 틱으로 함께 바꿉니다.
    /// </summary>
    public bool TrySetOpen(int index, bool open)
    {
        if (!HasStateAuthority || !IsValidIndex(index) || IsOpen(index) == open)
        {
            return false;
        }

        float currentProgress = GetSimulationOpenProgress(index);
        float elapsedFraction = open ? currentProgress : 1f - currentProgress;
        int elapsedTicks = Runner.DeltaTime > Mathf.Epsilon
            ? Mathf.RoundToInt(
                Mathf.Clamp01(elapsedFraction) * swingDuration / Runner.DeltaTime)
            : 0;
        int startTick = Runner.Tick - elapsedTicks;

        SetLeafOpen(index, open, startTick);
        int pairedIndex = System.Array.IndexOf(leaves, leaves[index].PairedLeaf);
        if (pairedIndex >= 0 && pairedIndex != index)
        {
            SetLeafOpen(pairedIndex, open, startTick);
        }

        return true;
    }

    private void SetLeafOpen(int index, bool open, int startTick)
    {
        TransitionStartTicks.Set(index, startTick);
        OpenMask = open
            ? OpenMask | (1 << index)
            : OpenMask & ~(1 << index);
    }

    public static byte ToOptionId(int index, bool open)
    {
        return (byte)(index * 2 + (open ? 1 : 2));
    }

    public InteractionResult ValidateInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request,
        out InteractionAuthorityRequirements requirements)
    {
        requirements = default;
        if (!TryParseOption(request.OptionId, out int index, out bool open) ||
            Object == null ||
            request.TargetObject != Object ||
            request.Slot != InteractionSlot.Context ||
            request.Gesture != InteractionGesture.Press)
        {
            return InteractionResult.InvalidTarget;
        }

        if (IsOpen(index) == open)
        {
            return InteractionResult.Unavailable;
        }

        requirements = InteractionAuthorityRequirements.Gaze(
            leaves[index].InteractionCollider);
        return InteractionResult.Success;
    }

    public InteractionResult ExecuteInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request)
    {
        if (!HasStateAuthority ||
            !TryParseOption(request.OptionId, out int index, out bool open))
        {
            return InteractionResult.DomainRejected;
        }

        return TrySetOpen(index, open)
            ? InteractionResult.Success
            : InteractionResult.DomainRejected;
    }

    private float GetSimulationOpenProgress(int index)
    {
        float transitionProgress = OpenableDoorSwingMath.ProgressFromTicks(
            Runner.Tick,
            TransitionStartTicks[index],
            0f,
            Runner.DeltaTime,
            swingDuration);
        return IsOpen(index) ? transitionProgress : 1f - transitionProgress;
    }

    private bool TryParseOption(byte optionId, out int index, out bool open)
    {
        index = (optionId - 1) / 2;
        open = optionId % 2 == 1;
        return optionId >= 1 && IsValidIndex(index);
    }

    private bool IsValidIndex(int index)
    {
        return leaves != null && index >= 0 && index < leaves.Length;
    }

    private void OnValidate()
    {
        swingDuration = Mathf.Max(0f, swingDuration);
    }
}
