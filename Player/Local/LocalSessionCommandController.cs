using UnityEngine;

[DisallowMultipleComponent]
public sealed class LocalSessionCommandController : MonoBehaviour, ISessionCommands
{
    private ISessionCoordinator sessionService;
    private bool isExiting;

    public void Bind(ISessionCoordinator activeSessionService)
    {
        Unbind();
        sessionService = activeSessionService;
    }

    public void Unbind()
    {
        sessionService = null;
        isExiting = false;
    }

    private void OnDisable()
    {
        Unbind();
    }

    public async void ExitToMainMenu()
    {
        if (isExiting)
        {
            return;
        }

        isExiting = true;
        if (sessionService == null)
        {
            Debug.LogError(
                $"{nameof(LocalSessionCommandController)}: 세션 서비스가 없습니다.",
                this);
            isExiting = false;
            return;
        }

        bool didLeave = await sessionService.LeaveSessionAsync();
        if (this != null && !didLeave)
        {
            Debug.LogError(
                $"{nameof(LocalSessionCommandController)}: 세션 종료를 완료하지 못했습니다.",
                this);
            isExiting = false;
        }
    }
}
