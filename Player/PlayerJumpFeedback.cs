using System;
using Fusion;
using UnityEngine;

/// <summary>
/// 플레이어의 점프음과 착지음을 재생합니다.
/// PlayerMovement.JumpSequence와 NetworkCharacterController.Grounded는 이미 복제되므로
/// 각 기기가 Update에서 그 변화를 보고 로컬에서만 재생하며, 발소리(FootstepEmitter)처럼 네트워크 상태를 추가하지 않습니다.
/// 착지음은 FootstepEmitter의 발밑 표면 판정을 빌려 표면별 착지 Cue로 바꿔 재생하고,
/// 점프 없이 떨어진 경우도 유예 시간보다 오래 떠 있었으면 착지음을 냅니다.
/// 실제 클립은 FeedbackPlayer에 바인딩된 MMF_Player(Jump, LandGrass, LandWood)가 정의합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(
    typeof(NetworkFeedbackEmitter),
    typeof(PlayerMovement),
    typeof(NetworkCharacterController))]
public sealed class PlayerJumpFeedback : MonoBehaviour
{
    [Serializable]
    private struct LandCueBinding
    {
        [Tooltip("[점프·착지 연출음] FootstepEmitter가 발밑 표면에서 고른 발소리 Cue입니다.")]
        public FeedbackCueId footstepCue;

        [Tooltip("[점프·착지 연출음] 그 표면에 착지했을 때 PlayerJumpFeedback이 재생할 착지 Cue입니다.")]
        public FeedbackCueId landCue;
    }

    [Header("Cue")]
    [Tooltip("[점프·착지 연출음] 점프하는 순간 PlayerJumpFeedback이 재생할 Cue입니다.")]
    [SerializeField] private FeedbackCueId jumpCue = FeedbackCueId.Jump;

    [Tooltip("[점프·착지 연출음] 발밑 표면의 발소리 Cue가 아래 표에 없을 때 PlayerJumpFeedback이 재생할 착지 Cue입니다.")]
    [SerializeField] private FeedbackCueId defaultLandCue = FeedbackCueId.LandGrass;

    [Tooltip("[점프·착지 연출음] 발소리 Cue를 착지 Cue로 바꾸는 표입니다. 표면 판정은 FootstepEmitter와 같은 발밑 Raycast를 씁니다.")]
    [SerializeField] private LandCueBinding[] landCues =
    {
        new() { footstepCue = FeedbackCueId.FootstepGrass, landCue = FeedbackCueId.LandGrass },
        new() { footstepCue = FeedbackCueId.FootstepWood, landCue = FeedbackCueId.LandWood }
    };

    [Header("착지 판정")]
    [Tooltip("[점프·착지 연출음] 점프 없이 땅에서 떨어졌을 때 이 시간(초)보다 오래 떠 있어야 착지음을 냅니다. 내리막·계단의 접지 깜빡임을 거릅니다. 점프한 뒤의 착지는 항상 재생합니다.")]
    [SerializeField, Min(0f)] private float fallGraceTime = 0.15f;

    private NetworkFeedbackEmitter feedbackEmitter;
    private FootstepEmitter footstepEmitter;
    private PlayerMovement movement;
    private NetworkCharacterController characterController;
    private PlayerStatus status;

    private bool hasObservedState;
    private int lastJumpSequence;
    private bool wasGrounded;
    private float airborneTime;

    private void Awake()
    {
        feedbackEmitter = GetComponent<NetworkFeedbackEmitter>();
        footstepEmitter = GetComponent<FootstepEmitter>();
        movement = GetComponent<PlayerMovement>();
        characterController = GetComponent<NetworkCharacterController>();
        status = GetComponent<PlayerStatus>();
    }

    private void Update()
    {
        // 스폰 전이나 디스폰 뒤에는 복제 상태를 읽을 수 없으므로 다음 스폰에서 기준값부터 다시 잡습니다.
        if (movement == null || !movement.StateBufferIsValid)
        {
            hasObservedState = false;
            return;
        }

        int jumpSequence = movement.JumpSequence;
        bool isGrounded = characterController.Grounded;

        // 처음 관찰하는 프레임(스폰 직후, 늦게 접속한 시점)은 기준값만 잡고 연출을 재생하지 않습니다.
        if (!hasObservedState)
        {
            hasObservedState = true;
            lastJumpSequence = jumpSequence;
            wasGrounded = isGrounded;
            airborneTime = 0f;
            return;
        }

        // 사망·탑승 중에는 래그돌이나 차량이 움직이는 것이라 점프·착지음을 내지 않습니다.
        bool canPlay = status == null || (!status.IsDead && !status.IsBoarded);

        if (jumpSequence != lastJumpSequence)
        {
            lastJumpSequence = jumpSequence;
            // 점프한 뒤의 착지는 접지 유예와 관계없이 항상 울리도록 공중 시간을 채워 둡니다.
            airborneTime = float.PositiveInfinity;
            if (canPlay)
            {
                feedbackEmitter.PlayLocalOneShot(jumpCue);
            }
        }

        if (isGrounded)
        {
            if (!wasGrounded && airborneTime > fallGraceTime && canPlay)
            {
                PlayLanding();
            }

            airborneTime = 0f;
        }
        else
        {
            airborneTime += Time.deltaTime;
        }

        wasGrounded = isGrounded;
    }

    /// <summary>
    /// 발밑 표면의 발소리 Cue를 착지 Cue로 바꿔 재생합니다. 표면을 못 찾거나 표에 없으면 기본 착지 Cue를 씁니다.
    /// </summary>
    private void PlayLanding()
    {
        FeedbackCueId landCue = defaultLandCue;
        if (footstepEmitter != null)
        {
            FeedbackCueId surfaceCue = footstepEmitter.ResolveSurfaceCue();
            foreach (LandCueBinding binding in landCues)
            {
                if (binding.footstepCue == surfaceCue)
                {
                    landCue = binding.landCue;
                    break;
                }
            }
        }

        feedbackEmitter.PlayLocalOneShot(landCue);
    }
}
