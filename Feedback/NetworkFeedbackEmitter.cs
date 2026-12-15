using System;
using Fusion;
using UnityEngine;

public struct NetworkFeedbackEvent : INetworkStruct
{
    public int Sequence;
    public FeedbackCueId CueId;
    public FeedbackAudience Audience;
    public PlayerRef TargetPlayer;
}

public struct NetworkFeedbackLoopState : INetworkStruct
{
    public byte Slot;
    public NetworkBool IsPlaying;
    public FeedbackCueId CueId;
    public FeedbackAudience Audience;
    public PlayerRef TargetPlayer;
}

/// <summary>
/// 연출 Cue를 네트워크로 복제하고, 각 클라이언트의 FeedbackPlayer에 전달합니다.
/// 재생 내용은 알지 못하며 "누구에게 무엇을 언제" 보낼지만 담당합니다.
/// 이 클라이언트가 오브젝트의 입력 권한자이면 일회성 연출을 본인 시점(1인칭)으로 재생하라고 알립니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject), typeof(FeedbackPlayer))]
public sealed class NetworkFeedbackEmitter : NetworkBehaviour
{
    public const int OneShotEventCapacity = 16;
    public const int LoopSlotCapacity = 4;

    [SerializeField] private FeedbackPlayer feedbackPlayer;

    [Networked, Capacity(OneShotEventCapacity)]
    private NetworkArray<NetworkFeedbackEvent> OneShotEvents => default;

    [Networked]
    private int LatestOneShotSequence { get; set; }

    [Networked, Capacity(LoopSlotCapacity)]
    private NetworkArray<NetworkFeedbackLoopState> LoopStates => default;

    private readonly NetworkFeedbackLoopState[] appliedLoopStates =
        new NetworkFeedbackLoopState[LoopSlotCapacity];
    private readonly bool[] hasAppliedLoopState = new bool[LoopSlotCapacity];
    private int lastConsumedOneShotSequence;
    private bool didInitializePresentation;
    private bool hasWarnedInvalidAudience;
    private bool hasWarnedDroppedEvents;

    public bool IsLocalOneShotPlaying(FeedbackCueId cueId) =>
    feedbackPlayer != null && feedbackPlayer.IsPlaying(cueId);

    public bool StopLocalOneShot(FeedbackCueId cueId) =>
        feedbackPlayer != null && feedbackPlayer.Stop(cueId);

    private void Awake()
    {
        feedbackPlayer ??= GetComponent<FeedbackPlayer>();
    }

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            LatestOneShotSequence = 0;
            for (int index = 0; index < OneShotEventCapacity; index++)
            {
                OneShotEvents.Set(index, default);
            }

            for (int index = 0; index < LoopSlotCapacity; index++)
            {
                LoopStates.Set(index, CreateStoppedLoopState(index));
            }
        }

        lastConsumedOneShotSequence = LatestOneShotSequence;
        Array.Clear(hasAppliedLoopState, 0, hasAppliedLoopState.Length);
        didInitializePresentation = true;
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        StopAppliedLoops();
        didInitializePresentation = false;
    }

    public override void Render()
    {
        if (!didInitializePresentation)
        {
            return;
        }

        ConsumeOneShotEvents();
        ReconcileLoopStates();
    }

    /// <summary>
    /// State Authority가 모든 클라이언트 또는 특정 소유자에게 전달할
    /// 일회성 연출 Event를 기록합니다.
    /// </summary>
    public bool EmitOneShot(
        FeedbackCueId cueId,
        FeedbackAudience audience,
        PlayerRef targetPlayer)
    {
        if (!HasStateAuthority ||
            audience == FeedbackAudience.LocalOnly ||
            !ValidateNetworkCommand(cueId, audience, targetPlayer))
        {
            return false;
        }

        int sequence = LatestOneShotSequence + 1;
        int arrayIndex = sequence % OneShotEventCapacity;
        OneShotEvents.Set(arrayIndex, new NetworkFeedbackEvent
        {
            Sequence = sequence,
            CueId = cueId,
            Audience = audience,
            TargetPlayer = targetPlayer
        });
        LatestOneShotSequence = sequence;
        return true;
    }

    /// <summary>
    /// 네트워크 상태를 바꾸지 않고, 호출한 로컬 클라이언트에서만
    /// 일회성 연출을 즉시 재생합니다.
    /// </summary>
    public bool PlayLocalOneShot(FeedbackCueId cueId)
    {
        if (cueId == FeedbackCueId.None)
        {
            return false;
        }

        return feedbackPlayer != null && feedbackPlayer.Play(cueId, IsFirstPersonView);
    }

    /// <summary>
    /// 호출한 로컬 클라이언트에서만 일회성 연출을 지정한 월드 위치에 재생합니다.
    /// </summary>
    public bool PlayLocalOneShot(FeedbackCueId cueId, Vector3 position)
    {
        if (cueId == FeedbackCueId.None)
        {
            return false;
        }

        return feedbackPlayer != null &&
               feedbackPlayer.Play(cueId, position, IsFirstPersonView);
    }

    // 스폰되지 않은 HUD 오브젝트도 PlayLocalOneShot을 쓰므로 Object가 유효할 때만 입력 권한을 확인합니다.
    // 몬스터처럼 입력 권한자가 없는 오브젝트는 항상 3인칭으로 재생됩니다.
    private bool IsFirstPersonView =>
        Object != null && Object.IsValid && Object.HasInputAuthority;

    /// <summary>
    /// State Authority가 현재 지속 연출 상태를 갱신합니다.
    /// </summary>
    public bool SetLoopState(
        int slot,
        bool isPlaying,
        FeedbackCueId cueId,
        FeedbackAudience audience,
        PlayerRef targetPlayer)
    {
        if (!HasStateAuthority ||
            audience == FeedbackAudience.LocalOnly ||
            !IsValidLoopSlot(slot) ||
            !IsValidAudienceTarget(audience, targetPlayer) ||
            (isPlaying && cueId == FeedbackCueId.None))
        {
            if (audience != FeedbackAudience.LocalOnly)
            {
                WarnInvalidAudience();
            }
            return false;
        }

        NetworkFeedbackLoopState requested = new()
        {
            Slot = (byte)slot,
            IsPlaying = isPlaying,
            CueId = isPlaying ? cueId : FeedbackCueId.None,
            Audience = audience,
            TargetPlayer = targetPlayer
        };
        NetworkFeedbackLoopState current = LoopStates[slot];
        if (AreEqual(current, requested))
        {
            return true;
        }

        LoopStates.Set(slot, requested);
        return true;
    }

    /// <summary>
    /// 네트워크 상태를 바꾸지 않고, 호출한 로컬 클라이언트에서만
    /// 지속 연출 상태를 즉시 적용합니다.
    /// </summary>
    public bool SetLocalLoopState(
        int slot,
        bool isPlaying,
        FeedbackCueId cueId)
    {
        if (!IsValidLoopSlot(slot) ||
            (isPlaying && cueId == FeedbackCueId.None))
        {
            return false;
        }

        return feedbackPlayer != null && feedbackPlayer.SetLoopState(
            slot,
            isPlaying,
            isPlaying ? cueId : FeedbackCueId.None);
    }

    private void ConsumeOneShotEvents()
    {
        int latestSequence = LatestOneShotSequence;
        if (latestSequence <= lastConsumedOneShotSequence)
        {
            return;
        }

        int firstAvailableSequence = Math.Max(
            1,
            latestSequence - OneShotEventCapacity + 1);
        int firstSequenceToConsume = Math.Max(
            lastConsumedOneShotSequence + 1,
            firstAvailableSequence);
        if (firstSequenceToConsume > lastConsumedOneShotSequence + 1 &&
            !hasWarnedDroppedEvents)
        {
            hasWarnedDroppedEvents = true;
            Debug.LogWarning(
                $"{nameof(NetworkFeedbackEmitter)}: 보존 범위를 넘긴 OneShot Event가 있어 일부 연출을 재생하지 못했습니다.",
                this);
        }

        for (int sequence = firstSequenceToConsume;
             sequence <= latestSequence;
             sequence++)
        {
            NetworkFeedbackEvent feedbackEvent =
                OneShotEvents[sequence % OneShotEventCapacity];
            if (feedbackEvent.Sequence != sequence)
            {
                continue;
            }

            if (ShouldDeliver(feedbackEvent.Audience, feedbackEvent.TargetPlayer))
            {
                feedbackPlayer?.Play(feedbackEvent.CueId, IsFirstPersonView);
            }
        }

        lastConsumedOneShotSequence = latestSequence;
    }

    private void ReconcileLoopStates()
    {
        for (int index = 0; index < LoopSlotCapacity; index++)
        {
            NetworkFeedbackLoopState replicatedState = LoopStates[index];
            bool shouldPlay = replicatedState.IsPlaying &&
                              ShouldDeliver(
                                  replicatedState.Audience,
                                  replicatedState.TargetPlayer);
            NetworkFeedbackLoopState desiredState = replicatedState;
            desiredState.IsPlaying = shouldPlay;
            desiredState.CueId = shouldPlay
                ? replicatedState.CueId
                : FeedbackCueId.None;

            if (hasAppliedLoopState[index] &&
                AreEqual(appliedLoopStates[index], desiredState))
            {
                continue;
            }

            feedbackPlayer?.SetLoopState(
                index,
                desiredState.IsPlaying,
                desiredState.CueId);
            appliedLoopStates[index] = desiredState;
            hasAppliedLoopState[index] = true;
        }
    }

    private bool ShouldDeliver(FeedbackAudience audience, PlayerRef targetPlayer)
    {
        if (!IsValidAudienceTarget(audience, targetPlayer))
        {
            WarnInvalidAudience();
            return false;
        }

        return audience switch
        {
            FeedbackAudience.AllClients => true,
            FeedbackAudience.OwnerOnly => Runner != null &&
                                          Runner.LocalPlayer == targetPlayer,
            _ => false
        };
    }

    private bool ValidateNetworkCommand(
        FeedbackCueId cueId,
        FeedbackAudience audience,
        PlayerRef targetPlayer)
    {
        bool isValid = cueId != FeedbackCueId.None &&
                       IsValidAudienceTarget(audience, targetPlayer);
        if (!isValid)
        {
            WarnInvalidAudience();
        }

        return isValid;
    }

    private static bool IsValidAudienceTarget(
        FeedbackAudience audience,
        PlayerRef targetPlayer)
    {
        return audience switch
        {
            FeedbackAudience.AllClients => targetPlayer == PlayerRef.None,
            FeedbackAudience.OwnerOnly => targetPlayer != PlayerRef.None,
            FeedbackAudience.LocalOnly => targetPlayer == PlayerRef.None,
            _ => false
        };
    }

    private static bool IsValidLoopSlot(int slot) =>
        slot >= 0 && slot < LoopSlotCapacity;

    private static NetworkFeedbackLoopState CreateStoppedLoopState(int slot) => new()
    {
        Slot = (byte)slot,
        IsPlaying = false,
        CueId = FeedbackCueId.None,
        Audience = FeedbackAudience.AllClients,
        TargetPlayer = PlayerRef.None
    };

    private static bool AreEqual(
        in NetworkFeedbackLoopState left,
        in NetworkFeedbackLoopState right)
    {
        return left.Slot == right.Slot &&
               left.IsPlaying == right.IsPlaying &&
               left.CueId == right.CueId &&
               left.Audience == right.Audience &&
               left.TargetPlayer == right.TargetPlayer;
    }

    private void StopAppliedLoops()
    {
        if (feedbackPlayer == null)
        {
            return;
        }

        for (int index = 0; index < LoopSlotCapacity; index++)
        {
            if (hasAppliedLoopState[index] && appliedLoopStates[index].IsPlaying)
            {
                feedbackPlayer.StopLoop(index);
            }

            hasAppliedLoopState[index] = false;
            appliedLoopStates[index] = default;
        }
    }

    private void WarnInvalidAudience()
    {
        if (hasWarnedInvalidAudience)
        {
            return;
        }

        hasWarnedInvalidAudience = true;
        Debug.LogWarning(
            $"{nameof(NetworkFeedbackEmitter)}: Audience와 TargetPlayer 조합이 유효하지 않아 연출 명령을 무시합니다.",
            this);
    }
}
