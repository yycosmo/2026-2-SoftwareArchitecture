using Fusion;
using UnityEngine;

/// <summary>
/// [로비 포장] 포장대에서 아이템이 방금 판매 상자로 바뀌었을 때, 모든 클라이언트에서 상자가 연기와 함께 통통 튀어나오는 연출입니다.
/// LobbyPackingService가 생성 전 콜백에서 MarkPacked로 포장 Tick을 기록하고, 생성 직후인 상자만 Spawned에서 연출을 재생합니다.
/// 씬 전환 뒤 다시 생성되거나 늦게 들어온 클라이언트가 받은 상자는 재생하지 않습니다.
/// 렌더러만 있는 모델 자식(visual)의 크기만 바꾸므로 상자의 콜라이더·물리는 그대로입니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class SalePackagePopInView : NetworkBehaviour
{
    // 포장 Tick부터 이 시간(초) 안에 생성을 받은 상자만 방금 포장한 것으로 봅니다.
    private const float FreshWindowSeconds = 0.5f;

    [Tooltip("[로비 포장] 튀어나오며 커지는 상자 모델입니다. 콜라이더가 없는 렌더러 전용 자식이어야 합니다.")]
    [SerializeField] private Transform visual;

    [Tooltip("[로비 포장] 상자가 나타날 때 연기와 효과음(ItemPacked Cue)을 재생할 FeedbackPlayer입니다. 상자 프리팹 안 자식을 연결합니다.")]
    [SerializeField] private FeedbackPlayer feedbackPlayer;

    [Tooltip("[로비 포장] 상자가 0에서 원래 크기까지 튀어나오는 시간(초)입니다.")]
    [Min(0.01f)]
    [SerializeField] private float popSeconds = 0.35f;

    [Tooltip("[로비 포장] 튀어나올 때 원래 크기를 넘었다가 돌아오는 정도입니다. 0이면 넘지 않고 커집니다.")]
    [Min(0f)]
    [SerializeField] private float overshoot = 1.7f;

    [Networked] private int PackedTick { get; set; }

    private Vector3 restLocalScale;
    private float popStartTime = -1f;

    private void Awake()
    {
        restLocalScale = visual.localScale;
    }

    /// <summary>
    /// LobbyPackingService가 Spawn의 생성 전 콜백에서 방금 포장한 상자라고 기록합니다.
    /// </summary>
    internal void MarkPacked()
    {
        if (HasStateAuthority)
        {
            PackedTick = Runner.Tick;
        }
    }

    public override void Spawned()
    {
        if (PackedTick <= 0 ||
            Mathf.Abs(Runner.Tick - PackedTick) * Runner.DeltaTime > FreshWindowSeconds)
        {
            return;
        }

        popStartTime = Time.time;
        visual.localScale = Vector3.zero;
        if (feedbackPlayer != null)
        {
            feedbackPlayer.Play(FeedbackCueId.ItemPacked);
        }
    }

    private void LateUpdate()
    {
        if (popStartTime < 0f)
        {
            return;
        }

        float progress = Mathf.Clamp01((Time.time - popStartTime) / popSeconds);
        visual.localScale = restLocalScale * EaseOutBack(progress);
        if (progress >= 1f)
        {
            visual.localScale = restLocalScale;
            popStartTime = -1f;
        }
    }

    // 끝 무렵 원래 크기를 살짝 넘었다가 돌아오는 곡선입니다.
    private float EaseOutBack(float progress)
    {
        float shifted = progress - 1f;
        return 1f + (overshoot + 1f) * shifted * shifted * shifted + overshoot * shifted * shifted;
    }
}
