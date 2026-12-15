using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 화면 중앙의 조준점을 표시하고, 상호작용할 수 있는 대상을 조준하면 색을 바꿉니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class CrosshairUI : MonoBehaviour
{
    [Tooltip("화면 중앙에 표시할 조준점 그래픽입니다.")]
    [SerializeField] private Graphic crosshairGraphic;

    [Tooltip("조준한 대상이 없을 때의 조준점 색입니다.")]
    [SerializeField] private Color defaultColor = new(1f, 1f, 1f, 0.6f);

    [Tooltip("상호작용할 수 있는 대상을 조준했을 때의 조준점 색입니다.")]
    [SerializeField] private Color interactableColor = Color.white;

    private IInputModeService inputModes;
    private IInteractionPromptReadModel promptReadModel;

    public bool HasRequiredReferences => crosshairGraphic != null;

    private void Awake()
    {
        Refresh();
    }

    private void OnDestroy()
    {
        Unbind();
    }

    public void Bind(LocalPlayerContext context)
    {
        Unbind();
        inputModes = context.InputModes;
        promptReadModel = context.InteractionPromptReadModel;
        if (inputModes != null)
        {
            inputModes.ModeChanged += HandleModeChanged;
        }

        if (promptReadModel != null)
        {
            promptReadModel.InteractionPromptChanged += HandlePromptChanged;
        }

        Refresh();
    }

    public void Unbind()
    {
        if (inputModes != null)
        {
            inputModes.ModeChanged -= HandleModeChanged;
        }

        if (promptReadModel != null)
        {
            promptReadModel.InteractionPromptChanged -= HandlePromptChanged;
        }

        inputModes = null;
        promptReadModel = null;
        Refresh();
    }

    private void HandleModeChanged(LocalInputMode mode) => Refresh();

    private void HandlePromptChanged(InteractionPromptSnapshot snapshot) => Refresh();

    private void Refresh()
    {
        if (crosshairGraphic == null)
        {
            return;
        }

        // 커서로 조작하는 화면이나 관전 중에는 조준할 대상이 없으므로 숨깁니다.
        crosshairGraphic.enabled =
            inputModes != null && inputModes.AllowsGameplayInput;
        crosshairGraphic.color =
            promptReadModel != null &&
            promptReadModel.InteractionPromptSnapshot.IsVisible &&
            promptReadModel.InteractionPromptSnapshot.IsActionable
                ? interactableColor
                : defaultColor;
    }
}
