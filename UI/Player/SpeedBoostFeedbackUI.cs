using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [음료] 로컬 플레이어가 음료 강화 중인 동안 화면 전체에 강화 효과를 겹쳐 표시합니다.
/// HUD는 관전 중 다른 플레이어를 보여 줄 수 있지만, 화면 전체 효과는 언제나 로컬 플레이어를 따라가므로
/// PlayerHUDUI가 로컬 바인딩 때만 이 컴포넌트에 로컬 상태를 넘깁니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class SpeedBoostFeedbackUI : MonoBehaviour
{
    [Tooltip("[음료] 강화가 지속되는 동안 화면에 겹쳐 표시할 그래픽입니다. 같은 오브젝트의 CanvasGroup 알파로 페이드하고, 두근거림은 애니메이션이 그래픽 색의 알파로 표현합니다.")]
    [SerializeField] private Graphic speedBoostFeedback;
    [Tooltip("[음료] 두근거림을 반복 재생할 애니메이터입니다. 강화 효과가 보이는 동안만 켭니다.")]
    [SerializeField] private Animator speedBoostAnimator;
    [Tooltip("[음료] 강화가 시작·종료될 때 효과가 나타나고 사라지는 시간(초)입니다.")]
    [Min(0f)]
    [SerializeField] private float speedBoostFadeSeconds = 0.3f;

    // 강화 효과의 페이드 인·아웃을 담당합니다. 두근거림은 그래픽 색의 알파 애니메이션과 곱해져 표시됩니다.
    private CanvasGroup speedBoostGroup;
    // 강화가 끝나는 화면 시각(Time.unscaledTime)입니다. 스냅샷을 받을 때마다 남은 시간으로 다시 맞춥니다.
    private float speedBoostEndTime;
    private IPlayerStatusReadModel statusReadModel;
    private PlayerStatusSnapshot statusSnapshot;

    public bool HasRequiredReferences => speedBoostFeedback != null;

    private void OnEnable()
    {
        InitializeSpeedBoostFeedback();
        UpdateSpeedBoostFeedback(true);
    }

    private void Update()
    {
        UpdateSpeedBoostFeedback(false);
    }

    private void OnDestroy()
    {
        Unbind();
    }

    public void Bind(IPlayerStatusReadModel localStatus)
    {
        Unbind();
        statusReadModel = localStatus;
        if (statusReadModel != null)
        {
            statusReadModel.StatusSnapshotChanged += HandleStatusChanged;
            statusSnapshot = statusReadModel.StatusSnapshot;
            SyncSpeedBoostEndTime();
        }

        UpdateSpeedBoostFeedback(true);
    }

    public void Unbind()
    {
        if (statusReadModel != null)
        {
            statusReadModel.StatusSnapshotChanged -= HandleStatusChanged;
        }

        statusReadModel = null;
        statusSnapshot = default;
        UpdateSpeedBoostFeedback(true);
    }

    private void HandleStatusChanged(PlayerStatusSnapshot snapshot)
    {
        statusSnapshot = snapshot;
        SyncSpeedBoostEndTime();
    }

    /// <summary>
    /// 강화 효과 그래픽의 페이드를 맡을 CanvasGroup을 준비하고, 애니메이터가 멈출 때 원래 색으로 돌아가게 합니다.
    /// </summary>
    private void InitializeSpeedBoostFeedback()
    {
        if (speedBoostFeedback != null && speedBoostGroup == null)
        {
            if (!speedBoostFeedback.TryGetComponent(out speedBoostGroup))
            {
                speedBoostGroup = speedBoostFeedback.gameObject.AddComponent<CanvasGroup>();
            }

            // 화면 전체를 덮는 효과가 다른 UI 입력을 막지 않게 합니다.
            speedBoostGroup.interactable = false;
            speedBoostGroup.blocksRaycasts = false;
        }

        if (speedBoostAnimator != null)
        {
            speedBoostAnimator.writeDefaultValuesOnDisable = true;
        }
    }

    /// <summary>
    /// 스냅샷의 남은 강화 시간으로 화면 기준 종료 시각을 다시 맞춥니다.
    /// 강화 중에는 스냅샷이 자주 오지 않으므로 종료 시각을 기억해 두고 매 프레임 비교합니다.
    /// </summary>
    private void SyncSpeedBoostEndTime()
    {
        if (statusSnapshot.IsBoosted)
        {
            speedBoostEndTime = Time.unscaledTime + statusSnapshot.BoostRemainingSeconds;
        }
    }

    /// <summary>
    /// 강화 중이면 효과를 페이드 인, 아니면 페이드 아웃합니다. 보이는 동안만 두근거림 애니메이터를 켭니다.
    /// immediate가 true이면 페이드 없이 바로 적용합니다.
    /// </summary>
    private void UpdateSpeedBoostFeedback(bool immediate)
    {
        if (speedBoostFeedback == null || speedBoostGroup == null)
        {
            return;
        }

        float remaining = speedBoostEndTime - Time.unscaledTime;
        // 바인딩 전후의 빈 스냅샷과 사망 상태(데스캠·관전)에서는 표시하지 않습니다.
        bool active = statusReadModel != null &&
                      !statusSnapshot.IsDead &&
                      statusSnapshot.IsBoosted &&
                      remaining > 0f;
        float targetAlpha = active ? 1f : 0f;
        speedBoostGroup.alpha = immediate || speedBoostFadeSeconds <= 0f
            ? targetAlpha
            : Mathf.MoveTowards(
                speedBoostGroup.alpha,
                targetAlpha,
                Time.unscaledDeltaTime / speedBoostFadeSeconds);

        // 완전히 투명할 때는 그래픽과 애니메이터를 꺼 화면을 다시 그리지 않게 합니다.
        bool visible = speedBoostGroup.alpha > 0f;
        speedBoostFeedback.enabled = visible;
        if (speedBoostAnimator != null)
        {
            speedBoostAnimator.enabled = visible;
        }
    }
}
