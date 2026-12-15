using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 로컬 플레이어의 시선 입력을 누적해 수평, 상하 시선 각도를 유지합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerInput))]
public sealed class LocalLookController : MonoBehaviour, ILocalLookSource
{
    [Header("시선 감도")]
    [Tooltip("마우스를 1픽셀 움직였을 때 회전하는 각도입니다.")]
    [SerializeField, Min(0f)] private float mouseSensitivity = 0.1f;

    [Tooltip("스틱을 끝까지 기울였을 때 초당 회전하는 각도입니다.")]
    [SerializeField, Min(0f)] private float stickSensitivity = 180f;

    [Tooltip("상하 시선 입력을 반전합니다.")]
    [SerializeField] private bool invertY;

    private InputAction lookAction;
    private PlayerStatus status;
    private IInputModeService inputModeController;

    public float RawYaw { get; private set; }
    public float Pitch { get; private set; }

    private void Awake()
    {
        lookAction = GetComponent<PlayerInput>().actions["Look"];
    }

    private void Update()
    {
        if (status == null ||
            !status.StateBufferIsValid ||
            inputModeController == null ||
            !inputModeController.AllowsGameplayInput ||
            status.IsDead ||
            // 던져져 누운 동안은 시점이 몸의 머리를 따라가므로 입력을 쌓지 않습니다. 풀릴 때 몸 방향과 어긋나지 않습니다.
            status.IsDowned)
        {
            return;
        }

        Vector2 lookDelta = ReadLookDelta();
        RawYaw = Mathf.Repeat(RawYaw + lookDelta.x, 360f);
        Pitch = Mathf.Clamp(
            Pitch + lookDelta.y,
            -PlayerLook.MaximumPitch,
            PlayerLook.MaximumPitch);
    }

    /// <summary>
    /// 관전 중 이번 프레임의 시선 입력을 각도(도)로 돌려줍니다. 누적 시선 각도는 바꾸지 않습니다.
    /// </summary>
    /// <returns>x는 수평, y는 상하 회전량입니다. 아래를 볼수록 y가 커집니다.</returns>
    public Vector2 ReadSpectatorLookDelta()
    {
        return inputModeController != null &&
               inputModeController.AllowsSpectatorInput
            ? ReadLookDelta()
            : Vector2.zero;
    }

    private Vector2 ReadLookDelta()
    {
        if (!Application.isFocused)
        {
            return Vector2.zero;
        }

        Vector2 lookInput = lookAction.ReadValue<Vector2>();
        if (lookInput == Vector2.zero)
        {
            return Vector2.zero;
        }

        // 포인터 delta는 프레임당 이동량이고, 스틱은 기울기이므로 시간으로 환산합니다.
        float scale = lookAction.activeControl?.device is Pointer
            ? mouseSensitivity
            : stickSensitivity * Time.deltaTime;
        float pitchDelta = lookInput.y * scale;
        return new Vector2(
            lookInput.x * scale,
            invertY ? pitchDelta : -pitchDelta);
    }

    public void Bind(PlayerStatus localStatus, IInputModeService modeController)
    {
        status = localStatus;
        inputModeController = modeController;
    }

    public void Unbind()
    {
        status = null;
        inputModeController = null;
    }

    public void ResetLook(float rawYaw, float pitch)
    {
        RawYaw = Mathf.Repeat(rawYaw, 360f);
        Pitch = Mathf.Clamp(
            pitch,
            -PlayerLook.MaximumPitch,
            PlayerLook.MaximumPitch);
    }
}
