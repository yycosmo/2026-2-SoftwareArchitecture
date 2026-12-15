using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Scripting.APIUpdating;

/// <summary>
/// 관전 상태를 구독해, 아군을 관전하는 동안 관전 안내와 화면 가장자리 비네트를 켭니다.
/// </summary>
[MovedFrom(true, sourceClassName: "SpectatorView")]
[DisallowMultipleComponent]
public sealed class SpectatorUI : MonoBehaviour
{
    [Tooltip("관전 모드에 들어가면 표시할 UI 오브젝트입니다.")]
    [SerializeField] private GameObject spectatorPanel;

    [Tooltip("관전하는 동안 켤 화면 가장자리 비네트 Volume입니다.")]
    [SerializeField] private Volume spectatorVignette;

    private SpectatorController controller;

    public bool HasRequiredReferences =>
        spectatorPanel != null &&
        spectatorVignette != null;

    private void Awake()
    {
        Render(false);
    }

    private void OnDisable()
    {
        Render(false);
    }

    private void OnDestroy()
    {
        Unbind();
    }

    public void Bind(SpectatorController activeController)
    {
        Unbind();
        controller = activeController;
        if (controller == null)
        {
            return;
        }

        controller.VisibilityChanged += Render;
        Render(controller.IsVisible);
    }

    public void Unbind()
    {
        if (controller != null)
        {
            controller.VisibilityChanged -= Render;
        }

        controller = null;
        Render(false);
    }

    private void Render(bool isVisible)
    {
        if (spectatorPanel != null)
        {
            spectatorPanel.SetActive(isVisible);
        }

        if (spectatorVignette != null)
        {
            spectatorVignette.enabled = isVisible;
        }
    }
}
