using MoreMountains.Tools;
using UnityEngine;

/// <summary>
/// UI 효과음(버튼 클릭, 로비 컴퓨터 구매 완료 등)을 이 기기에서만 2D로 재생하는 공용 진입점입니다.
/// 모든 UI 소리를 MMSoundManager의 UI 트랙으로 보내 볼륨 조절을 한곳에서 할 수 있게 합니다.
/// MMSoundManager는 Bootstrap 씬에서 만들어져 유지되며, 없으면 조용히 건너뜁니다.
/// </summary>
public static class UISoundPlayback
{
    /// <summary>
    /// 클립을 UI 트랙에서 한 번 재생합니다.
    /// </summary>
    /// <param name="clip">재생할 클립입니다. null이면 아무것도 하지 않습니다.</param>
    /// <param name="volume">재생 볼륨(0~1)입니다.</param>
    /// <param name="surviveSceneLoad">
    /// true면 씬이 바뀌어도 끝까지 재생합니다. Feel은 씬을 불러올 때 지속 표시가 없는 소리를 끄므로,
    /// 누르자마자 씬이 바뀌는 버튼(싱글 플레이, Create, 나가기 등)에서 켭니다.
    /// </param>
    public static void Play(AudioClip clip, float volume = 1f, bool surviveSceneLoad = false)
    {
        if (clip == null || !MMSoundManager.HasInstance)
        {
            return;
        }

        MMSoundManagerPlayOptions options = MMSoundManagerPlayOptions.Default;
        options.MmSoundManagerTrack = MMSoundManager.MMSoundManagerTracks.UI;
        options.Volume = volume;
        options.SpatialBlend = 0f;
        options.Persistent = surviveSceneLoad;
        MMSoundManager.Instance.PlaySound(clip, options);
    }
}
