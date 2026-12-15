using System.Collections;
using UnityEngine;

/// <summary>
/// 메인 메뉴에서 세션 시작(싱글 플레이, 방 생성, 방 참가)이 실제로 시작될 때 확정 소리를 내고,
/// 메뉴 화면을 화면 중앙 기준으로 확대하다가 암전합니다. 시작이 실패하면 확대를 되돌리고 화면을 다시 밝힙니다.
/// 암전은 씬 전환 페이드(ISceneFlowService)를 그대로 써서, 이어지는 로비 로드가 덮인 화면에서 시작됩니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class MainMenuStartTransition : MonoBehaviour
{
    [Tooltip("[게임 시작 연출] 시작 순간 확정 소리를 재생할 메인 메뉴 클릭 소리 컴포넌트입니다.")]
    [SerializeField] private UIClickSoundPlayer clickSoundPlayer;

    [Tooltip("[게임 시작 연출] 함께 확대할 Canvas 바로 아래 오브젝트들입니다. pivot이 화면 중앙이어야 화면 전체가 중앙 기준으로 확대됩니다.")]
    [SerializeField] private RectTransform[] zoomTargets = System.Array.Empty<RectTransform>();

    [Tooltip("[게임 시작 연출] 확대가 끝났을 때의 배율입니다.")]
    [SerializeField, Min(1f)] private float zoomScale = 1.2f;

    [Tooltip("[게임 시작 연출] 배율 1에서 zoomScale까지 확대하는 시간(초)입니다. 처음엔 느리고 갈수록 빨라집니다.")]
    [SerializeField, Min(0.01f)] private float zoomDuration = 2f;

    [Tooltip("[게임 시작 연출] 확대를 시작하고 암전을 시작하기까지 기다리는 시간(초)입니다.")]
    [SerializeField, Min(0f)] private float fadeDelay = 0.5f;

    private ISceneFlowService sceneFlowService;
    // 확대 중이거나 확대를 마치고 덮인 화면에서 로드를 기다리는 동안 null이 아닙니다. Cancel에서만 비웁니다.
    private Coroutine playRoutine;
    private bool fadeRequested;

    public void Bind(ISceneFlowService activeSceneFlowService)
    {
        sceneFlowService = activeSceneFlowService;
    }

    /// <summary>
    /// 확정 소리를 내고 확대를 시작합니다. 이미 재생 중이면 무시합니다.
    /// </summary>
    public void Play()
    {
        if (playRoutine != null)
        {
            return;
        }

        clickSoundPlayer.PlayConfirmSound();
        playRoutine = StartCoroutine(PlayRoutine());
    }

    /// <summary>
    /// 세션 시작이 실패했을 때 확대를 되돌리고, 이미 덮은 화면이 있으면 다시 밝힙니다.
    /// </summary>
    public void Cancel()
    {
        if (playRoutine != null)
        {
            StopCoroutine(playRoutine);
            playRoutine = null;
        }

        SetZoom(1f);
        if (fadeRequested)
        {
            fadeRequested = false;
            sceneFlowService.FadeInAfterSessionStartFailed();
        }
    }

    private IEnumerator PlayRoutine()
    {
        float elapsed = 0f;
        while (elapsed < zoomDuration || !fadeRequested)
        {
            elapsed += Time.unscaledDeltaTime;
            if (!fadeRequested && elapsed >= fadeDelay)
            {
                fadeRequested = true;
                sceneFlowService.FadeOutForSessionStart();
            }

            // 처음엔 천천히 밀려 들어가다가 암전에 가까워질수록 빨라지게 t²로 키웁니다.
            float t = Mathf.Clamp01(elapsed / zoomDuration);
            SetZoom(Mathf.Lerp(1f, zoomScale, t * t));
            yield return null;
        }
    }

    private void SetZoom(float scale)
    {
        foreach (RectTransform target in zoomTargets)
        {
            target.localScale = new Vector3(scale, scale, 1f);
        }
    }
}
