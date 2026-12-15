using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Audio;

/// <summary>
/// 씬 전환 중 검은 오버레이로 화면을 덮고, 같은 정도로 게임 소리(믹서 World 그룹)를 줄입니다.
/// 언제 덮고 언제 걷을지는 SceneFlowManager가 결정합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class SceneTransitionFader : MonoBehaviour
{
    private const float MinimumVolume = 0.0001f;

    [Tooltip("알파를 조절할 오버레이 CanvasGroup입니다.")]
    [SerializeField] private CanvasGroup canvasGroup;
    [Tooltip("화면이 덮이는 만큼 볼륨을 줄일 게임 오디오 믹서입니다.")]
    [SerializeField] private AudioMixer audioMixer;
    [Tooltip("화면과 함께 줄일 믹서 그룹의 노출 볼륨 파라미터 이름입니다.")]
    [SerializeField] private string volumeParameter = "WorldVolume";
    [Tooltip("화면이 검게 덮이는 데 걸리는 시간(초)입니다.")]
    [SerializeField] private float fadeOutDuration = 1f;
    [Tooltip("검은 화면이 걷히는 데 걸리는 시간(초)입니다.")]
    [SerializeField] private float fadeInDuration = 1f;
    [Tooltip("로드가 빨리 끝나도 검은 화면을 최소한 유지할 시간(초)입니다.")]
    [SerializeField] private float minimumCoveredDuration = 1f;

    private int fadeGeneration;
    private float coveredAt;

    private void Awake()
    {
        // 앱 첫 화면이 검정에서 밝아지도록 덮인 상태로 시작합니다.
        SetAlpha(1f);
        coveredAt = Time.unscaledTime;
    }

    /// <summary>
    /// 화면을 검게 덮습니다. 완전히 덮인 뒤 완료됩니다.
    /// </summary>
    public Task FadeOutAsync()
    {
        return FadeAsync(++fadeGeneration, 1f, fadeOutDuration, 0f);
    }

    /// <summary>
    /// 최소 암전 시간을 채운 뒤 검은 화면을 걷습니다.
    /// </summary>
    public Task FadeInAsync()
    {
        return FadeAsync(
            ++fadeGeneration,
            0f,
            fadeInDuration,
            coveredAt + minimumCoveredDuration);
    }

    // 새 페이드 요청이 오면 generation이 바뀌어 진행 중이던 페이드는 현재 알파에서 조용히 멈춥니다.
    private async Task FadeAsync(
        int generation,
        float targetAlpha,
        float duration,
        float startAt)
    {
        while (Time.unscaledTime < startAt)
        {
            await Task.Yield();
            if (this == null || generation != fadeGeneration)
            {
                return;
            }
        }

        float startAlpha = canvasGroup.alpha;
        // 남은 알파 차이만큼만 시간을 써서, 이미 덮였거나 중간에 끊긴 페이드가 자연스럽게 이어집니다.
        float remaining = duration * Mathf.Abs(targetAlpha - startAlpha);
        float elapsed = 0f;
        while (elapsed < remaining)
        {
            await Task.Yield();
            if (this == null || generation != fadeGeneration)
            {
                return;
            }

            elapsed += Time.unscaledDeltaTime;
            SetAlpha(Mathf.Lerp(startAlpha, targetAlpha, elapsed / remaining));
        }

        SetAlpha(targetAlpha);
        if (targetAlpha >= 1f)
        {
            coveredAt = Time.unscaledTime;
        }
    }

    private void SetAlpha(float alpha)
    {
        canvasGroup.alpha = alpha;
        canvasGroup.blocksRaycasts = alpha > 0f;
        audioMixer.SetFloat(
            volumeParameter,
            Mathf.Log10(Mathf.Max(1f - alpha, MinimumVolume)) * 20f);
    }
}
