using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [섬광탄 눈부심] 섬광탄을 아주 가까이에서 본 로컬 플레이어 화면을 가장자리까지 빈틈없이 하얗게 덮는 전체 화면 UI입니다.
/// 렌즈 플레어(FlashbangFlashView)는 가운데가 진하고 가장자리로 갈수록 옅어지는 원이라 주변이 비쳐 보이므로,
/// 그 위에 이 단색 화면을 겹쳐 주변도 보이지 않게 합니다.
/// 실행 순서: FlashbangFlashView.Play가 거리 단계 표의 WhiteoutAlpha가 0보다 크면 Create로 만들고
/// → FlashbangFlashView.LateUpdate가 매 프레임 SetAlpha로 플레어와 같은 시간 흐름(유지 → 걷어 내기)에 맞춰 진하기를 바꿈
/// → 눈부심이 끝나 FlashbangFlashView 오브젝트가 사라질 때 자식인 이 오브젝트도 함께 사라짐.
/// Screen Space Overlay Canvas라서 카메라·포스트프로세싱과 관계없이 모든 카메라 그림 위에 그립니다.
/// 당하는 본인 화면에만 보이는 연출이므로 네트워크 상태는 쓰지 않습니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class FlashbangScreenWhiteout : MonoBehaviour
{
    private const string ObjectName = "Flashbang Whiteout";
    private const int UILayer = 5;

    private Image fill;

    /// <summary>
    /// parent 아래에 전체 화면 하얀 Canvas를 만들고, 처음에는 완전히 투명하게 둡니다.
    /// sortingOrder가 HUD보다 크고 ESC 패널(PauseMenuUI, 100)보다 작으면 HUD까지 덮되 ESC 메뉴는 가리지 않습니다.
    /// </summary>
    public static FlashbangScreenWhiteout Create(Transform parent, int sortingOrder)
    {
        GameObject root = new GameObject(ObjectName, typeof(RectTransform));
        root.layer = UILayer;
        root.transform.SetParent(parent, false);

        Canvas canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;

        GameObject fillObject = new GameObject("Fill", typeof(RectTransform));
        fillObject.layer = UILayer;
        fillObject.transform.SetParent(root.transform, false);

        // 앵커를 화면 네 귀퉁이에 맞춰 해상도와 관계없이 화면 전체를 채웁니다.
        RectTransform fillRect = (RectTransform)fillObject.transform;
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = Vector2.one;
        fillRect.offsetMin = Vector2.zero;
        fillRect.offsetMax = Vector2.zero;

        FlashbangScreenWhiteout whiteout = root.AddComponent<FlashbangScreenWhiteout>();
        whiteout.fill = fillObject.AddComponent<Image>();
        // 보이기만 하는 연출이므로 클릭을 가로채지 않게 합니다(GraphicRaycaster도 붙이지 않습니다).
        whiteout.fill.raycastTarget = false;
        whiteout.SetAlpha(0f);
        return whiteout;
    }

    /// <summary>
    /// 하얀 화면의 불투명도(0이면 보이지 않음, 1이면 주변이 전혀 보이지 않음)를 정합니다.
    /// </summary>
    public void SetAlpha(float alpha)
    {
        if (fill == null)
        {
            return;
        }

        float clamped = Mathf.Clamp01(alpha);
        fill.color = new Color(1f, 1f, 1f, clamped);
        // 완전히 투명할 때는 그리지 않아 화면 전체를 덮는 UI의 그리기 비용을 아낍니다.
        fill.enabled = clamped > 0f;
    }
}
