using UnityEngine;

/// <summary>
/// [로비 컴퓨터] 옛날 웹의 깜빡이는 글자처럼 오브젝트를 일정 간격으로 보였다 숨겼다 합니다(CanvasGroup 투명도).
/// 켜고 끄는 것은 쓰는 쪽이 enabled로 정하고, 꺼지면 다시 보이게 돌려 둡니다. 의뢰 카드의 D-DAY 꼬리표가 씁니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(CanvasGroup))]
public sealed class RetroBlink : MonoBehaviour
{
    [Tooltip("[로비 컴퓨터] 보이는 시간과 숨는 시간(초)입니다. 0.5면 1초에 한 번 깜빡입니다.")]
    [Min(0.05f)]
    [SerializeField] private float interval = 0.5f;

    private CanvasGroup canvasGroup;

    private void Awake()
    {
        canvasGroup = GetComponent<CanvasGroup>();
    }

    private void Update()
    {
        canvasGroup.alpha = Mathf.Repeat(Time.unscaledTime, interval * 2f) < interval ? 1f : 0f;
    }

    private void OnDisable()
    {
        if (canvasGroup != null)
        {
            canvasGroup.alpha = 1f;
        }
    }
}
