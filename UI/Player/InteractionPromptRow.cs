using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 상호작용 안내 한 줄을 키 아이콘과 동작 안내로 그립니다.
/// 길게 눌러야 하는 동작은 키 아이콘 둘레의 링이 누르는 동안 차오르고, 실행할 수 없는 안내는 키 없이 이유만 보여 줍니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class InteractionPromptRow : MonoBehaviour
{
    [Tooltip("실행할 수 없는 안내일 때 숨길 키 아이콘입니다.")]
    [SerializeField] private GameObject keyIcon;

    [SerializeField] private TMP_Text keyText;
    [SerializeField] private TMP_Text verbText;

    [Tooltip("홀드 동작일 때만 표시할 링 바탕입니다.")]
    [SerializeField] private GameObject holdRingTrack;

    [Tooltip("누른 정도만큼 채울 Filled 방식의 링 이미지입니다. 홀드 동작일 때만 표시합니다.")]
    [SerializeField] private Image holdRingFill;

    public bool IsHold { get; private set; }

    public bool HasRequiredReferences =>
        keyIcon != null &&
        keyText != null &&
        verbText != null &&
        holdRingTrack != null &&
        holdRingFill != null;

    public void Show(string binding, InteractionPromptAction action)
    {
        IsHold = action.IsActionable && action.Gesture == InteractionGesture.Hold;
        keyIcon.SetActive(action.IsActionable);
        keyText.text = binding;
        // 상호작용 대상이 넘기는 영어 동작 이름("Pick Up", "Open" 등)을 GameText 번역 표에서 현재 언어 문구로 바꿉니다.
        verbText.text = GameText.Get(action.Verb);
        holdRingTrack.SetActive(IsHold);
        holdRingFill.gameObject.SetActive(IsHold);
        holdRingFill.fillAmount = 0f;
    }

    public void SetHoldProgress(float progress)
    {
        holdRingFill.fillAmount = progress;
    }
}
