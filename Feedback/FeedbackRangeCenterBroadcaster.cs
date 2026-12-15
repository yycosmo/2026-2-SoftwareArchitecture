using MoreMountains.Feedbacks;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 이 오브젝트(로컬 카메라)의 Transform을 Feel MMF_Player의 거리 판정 기준점(RangeCenter)으로 알립니다.
/// "Only Play If Within Range"를 켠 MMF_Player(예: 문 파괴 카메라 흔들림)는 이 기준점과의 거리로
/// 재생 여부와 세기를 정하므로, 각 클라이언트가 자기 카메라 기준으로 가까운 연출만 받게 됩니다.
/// LocalPlayerManager 프리팹의 Main Camera에 붙여 사용합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class FeedbackRangeCenterBroadcaster : MonoBehaviour
{
    private void OnEnable()
    {
        // 씬이 추가로 로드되면 그 씬의 MMF_Player가 새로 등록되므로 다시 알립니다.
        SceneManager.sceneLoaded += HandleSceneLoaded;

        // 비활성화됐다가 다시 켜진 경우를 위해 즉시 알립니다.
        Broadcast();
    }

    private void Start()
    {
        // 같은 씬에 있는 MMF_Player는 OnEnable에서 이벤트를 등록합니다.
        // 오브젝트 간 OnEnable 순서는 보장되지 않으므로, 모든 OnEnable이 끝난 뒤인 Start에서 한 번 더 알립니다.
        Broadcast();
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        Broadcast();
    }

    /// <summary>
    /// 이벤트를 듣고 있는 모든 MMF_Player의 RangeCenter를 이 Transform으로 설정합니다.
    /// </summary>
    private void Broadcast()
    {
        MMSetFeedbackRangeCenterEvent.Trigger(transform);
    }
}
