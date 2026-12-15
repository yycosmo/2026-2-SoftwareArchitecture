using Fusion;
using UnityEngine;

/// <summary>
/// 플레이어 시선의 단일 출처입니다. 입력으로 받은 수평, 상하 시선을 네트워크 상태로 유지하고
/// 시뮬레이션용과 화면 표시용 눈 위치, 시선 회전을 제공합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerStatus), typeof(PlayerMovement), typeof(NetworkCharacterController))]
public sealed class PlayerLook : NetworkBehaviour
{
    public const float MaximumPitch = 80f;

    // 놓는 속도를 구할 시선 기록 길이입니다. 64Hz에서 약 0.09초로, 프레임이 틱보다 느려 시선이 안 바뀐 틱이 끼어도 고르게 평균냅니다.
    private const int ViewHistoryTicks = 6;

    [Header("눈 위치")]
    [Tooltip("서 있을 때 플레이어 루트에서 눈까지의 높이입니다.")]
    [SerializeField, Min(0f)] private float standingEyeHeight = 1.6f;

    [Tooltip("웅크렸을 때 플레이어 루트에서 눈까지의 높이입니다.")]
    [SerializeField, Min(0f)] private float crouchingEyeHeight = 1f;

    [Tooltip("자동차에 탑승했을 때 플레이어 루트에서 눈까지의 높이입니다.")]
    [SerializeField, Min(0f)] private float boardedEyeHeight = 1.1f;

    [Tooltip("눈 위치를 몸 중심에서 시선 수평 방향으로 내미는 거리입니다.")]
    [SerializeField, Min(0f)] private float eyeForwardOffset = 0.1f;

    [Tooltip("화면에 표시하는 눈 높이가 목표 높이를 따라가는 시간입니다.")]
    [SerializeField, Min(0f)] private float eyeHeightSmoothTime = 0.1f;

    /// <summary>
    /// 상하 시선 각도(도)입니다. 아래를 볼수록 값이 커집니다.
    /// </summary>
    [Networked] public float Pitch { get; private set; }

    // 마지막으로 받은 클라이언트의 원시 수평 시선 각도입니다.
    [Networked] private float InputYaw { get; set; }

    // 서버가 강제로 방향을 바꿀 때 원시 수평 시선 각도에 더하는 보정값입니다.
    [Networked] private float YawOffset { get; set; }

    private PlayerStatus status;
    private PlayerMovement movement;
    private ILocalLookSource localSource;
    private float renderPitch;
    private float renderYawOffset;
    private float renderFreeLookYaw;
    private bool renderFollowsBody = true;
    private float renderEyeHeight;
    private float eyeHeightVelocity;
    private NetworkCharacterController characterController;
    private readonly Quaternion[] viewRotationHistory = new Quaternion[ViewHistoryTicks];
    private int viewHistoryCount;
    private int viewHistoryNext;

    /// <summary>
    /// 이 기기의 로컬 시선 입력으로 조종되는 플레이어인지 여부입니다.
    /// </summary>
    public bool IsLocallyControlled => localSource != null;

    /// <summary>
    /// 화면 표시 기준으로 몸 방향이 시선을 따라 도는 상태인지 여부입니다.
    /// </summary>
    public bool RenderFollowsBody => renderFollowsBody;

    /// <summary>
    /// 서 있을 때 루트에서 눈까지의 높이입니다. 직렬화 값이라 스폰 전에도 읽을 수 있습니다.
    /// </summary>
    public float StandingEyeHeight => standingEyeHeight;

    /// <summary>
    /// 시뮬레이션 틱 기준의 월드 수평 시선 각도입니다.
    /// </summary>
    public float SimulationYaw => InputYaw + YawOffset;

    public Quaternion SimulationViewRotation =>
        Quaternion.Euler(Pitch, SimulationYaw, 0f);

    public Vector3 SimulationViewOrigin =>
        GetViewOrigin(SimulationYaw, GetTargetEyeHeight());

    /// <summary>
    /// 화면 표시 기준의 월드 수평 시선 각도입니다. 로컬 플레이어는 프레임마다 누적한 값을 사용합니다.
    /// </summary>
    public float RenderYaw
    {
        get
        {
            if (localSource != null)
            {
                return localSource.RawYaw + renderYawOffset;
            }

            return renderFollowsBody
                ? transform.eulerAngles.y
                : renderFreeLookYaw;
        }
    }

    public float RenderPitch => localSource != null
        ? localSource.Pitch
        : renderPitch;

    public Quaternion RenderViewRotation =>
        Quaternion.Euler(RenderPitch, RenderYaw, 0f);

    public Vector3 RenderViewOrigin =>
        GetViewOrigin(RenderYaw, renderEyeHeight);

    private void Awake()
    {
        status = GetComponent<PlayerStatus>();
        movement = GetComponent<PlayerMovement>();
        characterController = GetComponent<NetworkCharacterController>();
        renderEyeHeight = standingEyeHeight;
    }

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            // 스폰 회전을 보정값으로 옮겨 원시 수평 시선 각도 0이 스폰 방향이 되게 합니다.
            InputYaw = 0f;
            YawOffset = transform.eulerAngles.y;
            Pitch = 0f;
        }

        renderPitch = Pitch;
        renderYawOffset = YawOffset;
        renderFreeLookYaw = SimulationYaw;
        renderFollowsBody = status.CanMove;
        renderEyeHeight = GetTargetEyeHeight();
        eyeHeightVelocity = 0f;
        viewHistoryCount = 0;
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        localSource = null;
    }

    public override void FixedUpdateNetwork()
    {
        if (GetInput(out NetworkInputData input) &&
            input.hasLook &&
            float.IsFinite(input.lookYaw) &&
            float.IsFinite(input.lookPitch))
        {
            InputYaw = input.lookYaw;
            Pitch = Mathf.Clamp(input.lookPitch, -MaximumPitch, MaximumPitch);
        }

        if (status.CanMove)
        {
            transform.rotation = Quaternion.Euler(0f, SimulationYaw, 0f);
        }

        if (HasStateAuthority)
        {
            viewRotationHistory[viewHistoryNext] = SimulationViewRotation;
            viewHistoryNext = (viewHistoryNext + 1) % ViewHistoryTicks;
            viewHistoryCount = Mathf.Min(viewHistoryCount + 1, ViewHistoryTicks);
        }
    }

    /// <summary>
    /// 지금 시선에 붙어 함께 움직이는 월드 점의 속도입니다. 손에 든 물체를 놓을 때 들고 있던 점의 속도를 물려주는 데 씁니다.
    /// 몸 이동은 순간이동이 빠지는 캐릭터 이동 속도로, 시선 회전은 최근 몇 틱의 시선 기록 평균으로 구합니다.
    /// 시선 기록은 State Authority에만 쌓입니다.
    /// </summary>
    public Vector3 GetViewAttachedPointVelocity(Vector3 worldPoint)
    {
        Vector3 velocity = characterController.Velocity;
        if (viewHistoryCount < 2)
        {
            return velocity;
        }

        int newest = (viewHistoryNext - 1 + ViewHistoryTicks) % ViewHistoryTicks;
        int oldest = (viewHistoryNext - viewHistoryCount + ViewHistoryTicks) % ViewHistoryTicks;
        Vector3 eyePosition = SimulationViewOrigin;
        Vector3 localOffset =
            Quaternion.Inverse(viewRotationHistory[newest]) * (worldPoint - eyePosition);
        Vector3 oldWorldPoint = eyePosition + viewRotationHistory[oldest] * localOffset;
        return velocity +
               (worldPoint - oldWorldPoint) * Runner.TickRate / (viewHistoryCount - 1);
    }

    public override void Render()
    {
        NetworkBehaviourBufferInterpolator interpolator = new(this);
        renderPitch = interpolator.Valid
            ? interpolator.Float(nameof(Pitch))
            : Pitch;
        renderYawOffset = YawOffset;
        renderFreeLookYaw = SimulationYaw;
        renderFollowsBody = status.CanMove;
        renderEyeHeight = Mathf.SmoothDamp(
            renderEyeHeight,
            GetTargetEyeHeight(),
            ref eyeHeightVelocity,
            eyeHeightSmoothTime);
    }

    /// <summary>
    /// 입력에 담긴 수평 시선 각도를 서버 보정이 적용된 월드 각도로 변환합니다.
    /// </summary>
    public float ResolveWorldYaw(in NetworkInputData input)
    {
        return (input.hasLook ? input.lookYaw : InputYaw) + YawOffset;
    }

    /// <summary>
    /// State Authority에서 순간이동처럼 방향을 강제로 바꾼 뒤 시선을 그 방향에 맞춥니다.
    /// </summary>
    /// <param name="worldYaw">맞출 월드 수평 각도(도)입니다.</param>
    public void SnapYaw(float worldYaw)
    {
        if (HasStateAuthority)
        {
            YawOffset = Mathf.DeltaAngle(InputYaw, worldYaw);
            // 강제로 돌린 방향이 놓는 속도로 잡히지 않게 시선 기록을 새로 시작합니다.
            viewHistoryCount = 0;
        }
    }

    public void BindLocalLookSource(ILocalLookSource source)
    {
        localSource = source;
        if (localSource == null)
        {
            return;
        }

        // 로컬 누적값을 현재 네트워크 상태에 맞춰 바인딩 직후 시선이 튀지 않게 합니다.
        localSource.ResetLook(InputYaw, Pitch);
        renderYawOffset = YawOffset;
    }

    public void UnbindLocalLookSource(ILocalLookSource source)
    {
        if (localSource == source)
        {
            localSource = null;
        }
    }

    private float GetTargetEyeHeight()
    {
        if (status.IsBoarded)
        {
            return boardedEyeHeight;
        }

        // 던져져 눕고 일어나는 동안은 눈을 낮춰 1인칭 시점이 누운 몸 위 허공에 서 있지 않게 합니다.
        if (status.IsDowned)
        {
            return crouchingEyeHeight;
        }

        return movement.IsCrouching
            ? crouchingEyeHeight
            : standingEyeHeight;
    }

    private Vector3 GetViewOrigin(float worldYaw, float eyeHeight)
    {
        Vector3 planarForward =
            Quaternion.Euler(0f, worldYaw, 0f) * Vector3.forward;
        return transform.position +
               Vector3.up * eyeHeight +
               planarForward * eyeForwardOffset;
    }
}
