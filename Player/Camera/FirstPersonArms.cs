using UnityEngine;

/// <summary>
/// 1인칭 카메라에 붙은 로컬 전용 팔 리그입니다. 몸은 그림자만 남기고 화면에는 이 팔만 그립니다.
/// 시점을 빌린 플레이어의 팔 메시와 색을 입고, 몸 Animator의 상태를 따라 이동·들기·공격을 재생하며,
/// 그 플레이어가 든 아이템이 이 팔의 손을 기준으로 놓이게 합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Animator))]
public sealed class FirstPersonArms : MonoBehaviour
{
    static readonly int attack = Animator.StringToHash("doAttack");
    static readonly int cancelAttack = Animator.StringToHash("cancelAttack");

    [Tooltip("팔을 그릴 렌더러입니다. 시점을 빌린 플레이어의 팔 메시와 색으로 바꿉니다.")]
    [SerializeField] SkinnedMeshRenderer armsRenderer;

    [Tooltip("든 아이템을 붙일 오른손 소켓입니다. 같은 포즈에서 몸 리그 오른손 소켓과 같은 방향을 가리켜야 합니다. 두 리그의 손 뼈 축이 달라 로컬 값은 서로 다릅니다.")]
    [SerializeField] Transform rightHandSocket;

    [Tooltip("손바닥에 올려 드는 아이템을 놓을 오른손 손바닥 소켓입니다. 위의 손 소켓처럼 몸 리그 손바닥 소켓과 같은 포즈에서 같은 방향을 가리켜야 합니다.")]
    [SerializeField] Transform rightPalmSocket;

    Animator anim;
    PlayerCamera playerCamera;
    int twoHandLayer;
    int oneHandLayer;

    PlayerLook look;
    PlayerStatus status;
    PlayerInventory inventory;
    PlayerAnimatorController bodyAnimatorController;
    Animator bodyAnimator;
    // 몸 Animator의 파라미터 목록입니다. 팔 컨트롤러는 몸 컨트롤러와 같은 파라미터를 가집니다.
    AnimatorControllerParameter[] bodyParameters;
    bool isActive;

    void Awake()
    {
        anim = GetComponent<Animator>();
        playerCamera = GetComponentInParent<PlayerCamera>();
        twoHandLayer = anim.GetLayerIndex("Two Hand");
        oneHandLayer = anim.GetLayerIndex("One Hand");
        // 프리팹에서 켜져 있어도 시점을 빌리기 전까지는 그리지 않습니다.
        isActive = true;
        SetActive(false);
    }

    void OnEnable()
    {
        if (playerCamera == null)
        {
            return;
        }

        playerCamera.ViewTargetChanged += HandleViewTargetChanged;
        HandleViewTargetChanged(playerCamera.ViewTarget);
    }

    void OnDisable()
    {
        if (playerCamera != null)
        {
            playerCamera.ViewTargetChanged -= HandleViewTargetChanged;
        }

        HandleViewTargetChanged(null);
    }

    void HandleViewTargetChanged(Transform target)
    {
        SetActive(false);
        if (bodyAnimatorController != null)
        {
            bodyAnimatorController.TriggerSet -= HandleTriggerSet;
        }

        look = target != null ? target.GetComponent<PlayerLook>() : null;
        status = target != null ? target.GetComponent<PlayerStatus>() : null;
        inventory = target != null ? target.GetComponent<PlayerInventory>() : null;
        bodyAnimatorController = target != null
            ? target.GetComponentInChildren<PlayerAnimatorController>(true)
            : null;
        bodyAnimator = bodyAnimatorController != null
            ? bodyAnimatorController.GetComponent<Animator>()
            : null;
        bodyParameters = null;

        if (bodyAnimatorController != null)
        {
            bodyAnimatorController.TriggerSet += HandleTriggerSet;
        }

        if (target != null && target.TryGetComponent(out PlayerAppearance appearance))
        {
            appearance.ApplyArmsTo(armsRenderer);
        }
    }

    void Update()
    {
        // 카메라 대상 지정 직후에는 로컬 시선이 아직 연결되지 않았을 수 있어 매 프레임 다시 판단합니다.
        SetActive(look != null &&
                  status != null &&
                  inventory != null &&
                  bodyAnimator != null &&
                  look.IsLocallyControlled &&
                  playerCamera.IsFirstPersonView &&
                  !status.IsDead &&
                  !status.IsBoarded &&
                  // 던져져 넘어지는 머리 시점에 들기 자세의 팔이 떠 있지 않게 숨깁니다.
                  !status.IsDowned);
        if (!isActive)
        {
            return;
        }

        CopyBodyParameters();
        // Animator를 다시 켜면 레이어 가중치가 기본값으로 돌아가므로 매 프레임 몸과 맞춥니다.
        anim.SetLayerWeight(twoHandLayer, bodyAnimatorController.TwoHandWeight);
        anim.SetLayerWeight(oneHandLayer, bodyAnimatorController.OneHandWeight);
    }

    /// <summary>
    /// 몸 Animator의 파라미터 값을 그대로 옮겨 팔이 몸과 같은 상태 전이를 타게 합니다.
    /// 트리거는 값을 읽을 수 없어 HandleTriggerSet이 따로 겁니다.
    /// </summary>
    void CopyBodyParameters()
    {
        bodyParameters ??= bodyAnimator.parameters;
        foreach (AnimatorControllerParameter parameter in bodyParameters)
        {
            int hash = parameter.nameHash;
            switch (parameter.type)
            {
                case AnimatorControllerParameterType.Bool:
                    anim.SetBool(hash, bodyAnimator.GetBool(hash));
                    break;
                case AnimatorControllerParameterType.Float:
                    anim.SetFloat(hash, bodyAnimator.GetFloat(hash));
                    break;
                case AnimatorControllerParameterType.Int:
                    anim.SetInteger(hash, bodyAnimator.GetInteger(hash));
                    break;
            }
        }
    }

    void SetActive(bool active)
    {
        if (isActive == active)
        {
            return;
        }

        isActive = active;
        anim.enabled = active;
        armsRenderer.enabled = active;
        if (inventory != null)
        {
            inventory.SetFirstPersonCarry(
                active ? rightHandSocket : null,
                active ? rightPalmSocket : null);
        }
    }

    void HandleTriggerSet(int trigger)
    {
        if (!isActive)
        {
            return;
        }

        if (trigger == attack)
        {
            anim.ResetTrigger(cancelAttack);
            anim.ResetTrigger(attack);
        }

        anim.SetTrigger(trigger);
    }
}
