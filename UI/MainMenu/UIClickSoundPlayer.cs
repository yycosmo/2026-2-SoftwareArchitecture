using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 마우스 왼쪽 버튼을 누른 순간 포인터 아래에 눌릴 수 있는 UI(Button, Toggle)가 있으면 클릭 소리를 재생합니다.
/// 버튼마다 리스너를 등록하지 않고 EventSystem 레이캐스트로 판정하므로,
/// 공개 방 목록 항목처럼 실행 중에 생성되는 버튼에도 따로 연결 없이 소리가 납니다.
/// interactable이 꺼진 버튼(방 생성 중인 Create 버튼 등)은 눌러도 소리를 내지 않습니다.
/// 싱글 플레이·방 생성·방 참가처럼 게임에 들어가는 버튼(확정 버튼)은 누를 때 소리를 내지 않습니다.
/// 확정 소리는 세션 시작이 실제로 시작될 때 MainMenuStartTransition이 PlayConfirmSound로 재생합니다.
/// 메인 메뉴 씬의 Canvas, GamePlayUI 프리팹의 ESC 패널(PauseMenuPanel), 로비 모니터 화면(LobbyComputerScreen의 Desktop)에 붙여 사용합니다.
/// 기본으로 이 오브젝트 아래의 버튼에만 반응하며, 붙은 오브젝트가 꺼져 있으면(ESC 패널이 닫힘) 동작하지 않습니다.
/// 로비 모니터는 사용 중인 본인 화면에서만 클릭 판정기가 켜지므로, 모니터 클릭 소리는 본인에게만 들립니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class UIClickSoundPlayer : MonoBehaviour
{
    [Tooltip("[UI 클릭 소리] UIClickSoundPlayer가 Button·Toggle을 누를 때 MMSoundManager의 UI 트랙으로 재생하는 클립입니다.")]
    [SerializeField] private AudioClip clickClip;

    [Tooltip("[UI 클릭 소리] UIClickSoundPlayer가 클릭 소리를 재생할 때 쓰는 볼륨입니다.")]
    [SerializeField, Range(0f, 1f)] private float volume = 1f;

    [Tooltip("[UI 클릭 소리] 켜면 UIClickSoundPlayer가 이 오브젝트 아래(자기 자신 포함)에 있는 UI를 눌렀을 때만 소리를 냅니다. 끄면 화면의 모든 UI에 소리를 냅니다. ESC 패널·모니터 화면처럼 화면 일부에만 소리를 줄 때 켭니다.")]
    [SerializeField] private bool onlyChildButtons = true;

    [Tooltip("[UI 클릭 소리] 켜면 UIClickSoundPlayer가 누를 수 있는 Button·Toggle에만 소리를 냅니다. 끄면 버튼이 아닌 곳(배경, 창 내용 등)을 눌러도 소리를 냅니다. 로비 모니터 화면에서 끕니다.")]
    [SerializeField] private bool buttonsOnly = true;

    [Header("확정 버튼")]
    [Tooltip("[UI 확정 소리] 세션 시작이 실제로 시작될 때 PlayConfirmSound가 재생하는 클립입니다. 비우면 소리를 내지 않습니다.")]
    [SerializeField] private AudioClip confirmClip;

    [Tooltip("[UI 확정 소리] UIClickSoundPlayer가 확정 소리를 재생할 때 쓰는 볼륨입니다.")]
    [SerializeField, Range(0f, 1f)] private float confirmVolume = 1f;

    [Tooltip("[UI 확정 소리] 누를 때 일반 클릭 소리를 내지 않는 게임 시작 버튼 목록입니다. 싱글 플레이 시작, 방 생성(Create), 방 참가(Join), 비밀번호 확인 버튼을 연결합니다. 이 버튼들의 확정 소리는 실제 시작 때 MainMenuStartTransition이 냅니다.")]
    [SerializeField] private Button[] confirmButtons = System.Array.Empty<Button>();

    // 매 클릭마다 할당하지 않도록 레이캐스트 버퍼를 재사용합니다.
    private readonly List<RaycastResult> raycastResults = new();
    private PointerEventData pointerEventData;
    private EventSystem pointerEventSystem;

    private void Update()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null || !mouse.leftButton.wasPressedThisFrame)
        {
            return;
        }

        if (!TryGetClickableUI(mouse.position.ReadValue(), out Selectable clicked))
        {
            return;
        }

        // 확정 버튼은 입력 검증이나 비밀번호 창 때문에 시작하지 않을 수도 있어, 누를 때가 아니라 실제 시작 때 확정 소리를 냅니다.
        if (IsConfirmButton(clicked))
        {
            return;
        }

        PlaySound(clickClip, volume);
    }

    /// <summary>
    /// 세션 시작이 실제로 시작될 때 MainMenuStartTransition이 확정 소리를 재생합니다.
    /// </summary>
    public void PlayConfirmSound()
    {
        PlaySound(confirmClip, confirmVolume);
    }

    /// <summary>
    /// 화면 좌표 아래 가장 위에 있는 UI가 현재 누를 수 있는 Button 또는 Toggle이면 반환합니다.
    /// </summary>
    private bool TryGetClickableUI(Vector2 screenPosition, out Selectable clicked)
    {
        clicked = null;
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null)
        {
            return false;
        }

        // EventSystem이 바뀌면 이전 EventSystem에 묶인 PointerEventData를 다시 만듭니다.
        if (pointerEventData == null || pointerEventSystem != eventSystem)
        {
            pointerEventData = new PointerEventData(eventSystem);
            pointerEventSystem = eventSystem;
        }

        pointerEventData.position = screenPosition;
        raycastResults.Clear();
        eventSystem.RaycastAll(pointerEventData, raycastResults);
        if (raycastResults.Count == 0)
        {
            return false;
        }

        // 같은 화면의 다른 UI(HUD, 로비 컴퓨터 등)는 이 컴포넌트의 담당이 아니므로 건너뜁니다.
        GameObject hit = raycastResults[0].gameObject;
        if (onlyChildButtons && !hit.transform.IsChildOf(transform))
        {
            return false;
        }

        // 가장 위에 맞은 그래픽(버튼 이미지, 버튼 문구 등)에서 부모 방향으로 눌릴 수 있는 UI를 찾습니다.
        Selectable selectable = hit.GetComponentInParent<Selectable>();
        if (!buttonsOnly)
        {
            // 모니터 화면처럼 버튼이 아닌 곳(바탕화면, 창 내용)을 눌러도 소리를 내는 모드입니다.
            clicked = selectable;
            return true;
        }

        if (selectable == null ||
            !(selectable is Button || selectable is Toggle) ||
            !selectable.IsInteractable())
        {
            return false;
        }

        clicked = selectable;
        return true;
    }

    private bool IsConfirmButton(Selectable selectable)
    {
        if (confirmButtons == null)
        {
            return false;
        }

        foreach (Button confirmButton in confirmButtons)
        {
            if (confirmButton != null && confirmButton == selectable)
            {
                return true;
            }
        }

        return false;
    }

    private static void PlaySound(AudioClip clip, float clipVolume)
    {
        // 싱글 플레이·Create·나가기처럼 누르자마자 씬이 바뀌는 버튼에서도 소리가 끊기지 않게 유지합니다.
        UISoundPlayback.Play(clip, clipVolume, surviveSceneLoad: true);
    }
}
