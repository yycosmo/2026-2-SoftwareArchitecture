using Kamgam.LocalizationForSettings;
using UnityEngine;

/// <summary>
/// 로컬 플레이어가 죽어 있고 아군을 관전하지 않는 동안 사망 화면을 켭니다.
/// 내가 죽은 순간(싱글·마지막 사망자 포함)에는 You Died를, 아군을 관전하던 중 전멸해 관전이 끝나면 All Dead를 띄웁니다.
/// 페이드 인과 흑백 연출은 패널 아래의 MMF_Player와 Volume이 켜질 때마다 스스로 재생합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class DeathScreenUI : MonoBehaviour
{
    // 번역 키(Term)이자 영어 원문입니다. 한국어 문구는 GameLocalizationProvider 번역 표에서 이 키로 찾습니다.
    private const string YouDiedMessage = "You Died";
    private const string AllDeadMessage = "All Dead";

    [Tooltip("[사망 화면] DeathScreenUI가 죽어 있고 아군을 관전하지 않는 동안 켜는 패널입니다. 켜질 때 페이드 인(MMF_Player)과 흑백 Volume이 함께 재생됩니다.")]
    [SerializeField] private GameObject deathPanel;

    [Tooltip("[사망 화면] DeathScreenUI가 상황에 맞는 번역 키(Term)를 넣는 사망 문구의 LocalizeTMPro(Settings Generator)입니다.")]
    [SerializeField] private LocalizeTMPro messageLocalizer;

    private IPlayerStatusReadModel status;
    private SpectatorController controller;
    private bool wasWatchingTeammate;

    public bool HasRequiredReferences =>
        deathPanel != null &&
        messageLocalizer != null;

    private void Awake()
    {
        deathPanel.SetActive(false);
    }

    private void OnDestroy()
    {
        Unbind();
    }

    public void Bind(IPlayerStatusReadModel localStatus, SpectatorController activeController)
    {
        Unbind();
        status = localStatus;
        controller = activeController;
        if (status == null || controller == null)
        {
            return;
        }

        status.StatusSnapshotChanged += HandleStatusChanged;
        controller.VisibilityChanged += HandleVisibilityChanged;
        Render();
    }

    public void Unbind()
    {
        if (status != null)
        {
            status.StatusSnapshotChanged -= HandleStatusChanged;
        }

        if (controller != null)
        {
            controller.VisibilityChanged -= HandleVisibilityChanged;
        }

        status = null;
        controller = null;
        wasWatchingTeammate = false;
        if (deathPanel != null)
        {
            deathPanel.SetActive(false);
        }
    }

    private void HandleStatusChanged(PlayerStatusSnapshot snapshot) => Render();
    private void HandleVisibilityChanged(bool isVisible) => Render();

    private void Render()
    {
        bool isWatchingTeammate = controller.IsVisible;
        bool visible = status.StatusSnapshot.IsDead && !isWatchingTeammate;
        if (visible && !deathPanel.activeSelf)
        {
            // 켜지는 순간의 문구를 정합니다. LocalizeTMPro는 패널이 켜질 때 이 키로 번역합니다.
            messageLocalizer.Term = wasWatchingTeammate ? AllDeadMessage : YouDiedMessage;
        }

        deathPanel.SetActive(visible);
        wasWatchingTeammate = isWatchingTeammate;
    }
}
