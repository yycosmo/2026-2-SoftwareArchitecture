using System;
using System.Collections.Generic;
using MoreMountains.Feedbacks;
using UnityEngine;

[Serializable]
public sealed class FeedbackCueBinding
{
    [SerializeField] private FeedbackCueId cueId;
    [SerializeField] private MMF_Player player;

    [Tooltip("입력 권한자 본인의 화면에서 player 대신 재생할 1인칭 연출입니다. 비우면 본인도 player를 재생합니다.")]
    [SerializeField] private MMF_Player firstPersonPlayer;

    public FeedbackCueId CueId => cueId;
    public MMF_Player Player => player;
    public MMF_Player FirstPersonPlayer => firstPersonPlayer;
}

/// <summary>
/// Cue ID를 이 오브젝트의 MMF_Player로 연결해 로컬에서 연출을 재생합니다.
/// 사운드, 흔들림, 빛 같은 실제 연출 내용은 전부 MMF_Player가 정의하며
/// 이 컴포넌트는 어떤 Player를 언제 재생하고 멈출지만 결정합니다.
/// 본인 몸에서 나는 소리처럼 본인과 다른 사람이 다르게 들어야 하는 Cue는
/// 1인칭 연출을 따로 연결해 두고, 재생하는 쪽이 본인 시점인지 알려 줍니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class FeedbackPlayer : MonoBehaviour
{
    [Tooltip("Cue ID와 재생할 MMF_Player의 연결 목록입니다.")]
    [SerializeField] private FeedbackCueBinding[] bindings = Array.Empty<FeedbackCueBinding>();

    private readonly Dictionary<FeedbackCueId, MMF_Player> playerLookup = new();
    private readonly Dictionary<FeedbackCueId, MMF_Player> firstPersonLookup = new();
    private readonly Dictionary<int, MMF_Player> activeLoops = new();
    private readonly HashSet<FeedbackCueId> warnedMissingCues = new();

    private void Awake() => BuildLookup();

    private void OnDisable() => StopAllLoops();

    /// <summary>
    /// 해당 Cue에 MMF_Player가 연결되어 있는지 확인합니다.
    /// 연결이 없어도 경고하지 않으므로, 연출이 선택 사항인 Cue를 분기할 때 사용합니다.
    /// </summary>
    public bool HasCue(FeedbackCueId cueId)
    {
        return playerLookup.TryGetValue(cueId, out MMF_Player player) &&
               player != null;
    }

    /// <summary>
    /// 일회성 연출을 재생합니다.
    /// 본인 시점이고 1인칭 연출이 연결되어 있으면 그것을, 아니면 기본 연출을 재생합니다.
    /// </summary>
    public bool Play(FeedbackCueId cueId, bool firstPerson = false)
    {
        if (!TryGetOneShotPlayer(cueId, firstPerson, out MMF_Player player))
        {
            return false;
        }

        player.PlayFeedbacks();
        return true;
    }

    /// <summary>
    /// 일회성 연출을 지정한 월드 위치에서 재생합니다.
    /// 타격 지점이나 착지 지점처럼 이 오브젝트의 위치가 아닌 곳에 띄우는 연출에 씁니다.
    /// </summary>
    public bool Play(FeedbackCueId cueId, Vector3 position, bool firstPerson = false)
    {
        if (!TryGetOneShotPlayer(cueId, firstPerson, out MMF_Player player))
        {
            return false;
        }

        player.PlayFeedbacks(position);
        return true;
    }

    private bool TryGetOneShotPlayer(
        FeedbackCueId cueId,
        bool firstPerson,
        out MMF_Player player)
    {
        if (!TryGetPlayer(cueId, out player))
        {
            return false;
        }

        if (firstPerson &&
            firstPersonLookup.TryGetValue(cueId, out MMF_Player firstPersonPlayer))
        {
            player = firstPersonPlayer;
        }

        return true;
    }

    /// <summary>
    /// 지정한 Cue의 연출(1인칭 연출 포함)이 아직 재생 중인지 확인합니다.
    /// </summary>
    public bool IsPlaying(FeedbackCueId cueId)
    {
        return (playerLookup.TryGetValue(cueId, out MMF_Player player) &&
                player != null &&
                player.IsPlaying) ||
               (firstPersonLookup.TryGetValue(cueId, out MMF_Player firstPersonPlayer) &&
                firstPersonPlayer.IsPlaying);
    }

    /// <summary>
    /// 지정한 Cue의 일회성 연출(1인칭 연출 포함)을 즉시 멈춥니다.
    /// </summary>
    public bool Stop(FeedbackCueId cueId)
    {
        if (!playerLookup.TryGetValue(cueId, out MMF_Player player) || player == null)
        {
            return false;
        }

        player.StopFeedbacks();
        if (firstPersonLookup.TryGetValue(cueId, out MMF_Player firstPersonPlayer))
        {
            firstPersonPlayer.StopFeedbacks();
        }

        return true;
    }

    /// <summary>
    /// 지정한 슬롯의 지속 연출 상태를 적용합니다.
    /// 같은 슬롯에 다른 Cue가 들어오면 이전 연출을 먼저 멈춥니다.
    /// </summary>
    public bool SetLoopState(int slot, bool isPlaying, FeedbackCueId cueId)
    {
        if (!isPlaying)
        {
            StopLoop(slot);
            return true;
        }

        if (!TryGetPlayer(cueId, out MMF_Player player))
        {
            StopLoop(slot);
            return false;
        }

        if (activeLoops.TryGetValue(slot, out MMF_Player currentPlayer))
        {
            if (currentPlayer == player)
            {
                return true;
            }

            StopLoop(slot);
        }

        player.PlayFeedbacks();
        activeLoops[slot] = player;
        return true;
    }

    public bool StopLoop(int slot)
    {
        if (!activeLoops.TryGetValue(slot, out MMF_Player player))
        {
            return false;
        }

        activeLoops.Remove(slot);
        if (player != null)
        {
            player.StopFeedbacks();
        }

        return true;
    }

    public void StopAllLoops()
    {
        foreach (MMF_Player player in activeLoops.Values)
        {
            if (player != null)
            {
                player.StopFeedbacks();
            }
        }

        activeLoops.Clear();
    }

    private bool TryGetPlayer(FeedbackCueId cueId, out MMF_Player player)
    {
        player = null;
        if (cueId == FeedbackCueId.None)
        {
            return false;
        }

        if (!playerLookup.TryGetValue(cueId, out player) || player == null)
        {
            WarnMissingCue(cueId);
            return false;
        }

        return true;
    }

    private void BuildLookup()
    {
        playerLookup.Clear();
        firstPersonLookup.Clear();
        if (bindings == null)
        {
            return;
        }

        foreach (FeedbackCueBinding binding in bindings)
        {
            if (binding == null || binding.CueId == FeedbackCueId.None)
            {
                continue;
            }

            if (playerLookup.ContainsKey(binding.CueId))
            {
                Debug.LogWarning(
                    $"{nameof(FeedbackPlayer)}: '{binding.CueId}' Cue ID가 중복되어 뒤의 항목을 무시합니다.",
                    this);
                continue;
            }

            playerLookup.Add(binding.CueId, binding.Player);
            if (binding.FirstPersonPlayer != null)
            {
                firstPersonLookup.Add(binding.CueId, binding.FirstPersonPlayer);
            }
        }
    }

    private void WarnMissingCue(FeedbackCueId cueId)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (warnedMissingCues.Add(cueId))
        {
            Debug.LogWarning(
                $"{nameof(FeedbackPlayer)}: '{cueId}'에 연결된 MMF_Player가 없어 연출을 재생하지 않습니다.",
                this);
        }
#endif
    }
}
