using UnityEngine;

[CreateAssetMenu(menuName = "Game/Player/Area")]
public class PlayerActionAreaData : ScriptableObject
{
    [Tooltip("눈 위치에서 시선으로 감지 대상을 고를 수 있는 최대 거리입니다.")]
    [SerializeField, Min(0f)]
    public float gazeMaxDistance = 3f;

    [Tooltip("시선이 감지 대상을 빗나가도 선택으로 인정하는 반경입니다.")]
    [SerializeField, Min(0f)]
    public float gazeAssistRadius = 0.25f;

    private void OnValidate()
    {
        gazeMaxDistance = Mathf.Max(0f, gazeMaxDistance);
        gazeAssistRadius = Mathf.Max(0f, gazeAssistRadius);
    }
}
