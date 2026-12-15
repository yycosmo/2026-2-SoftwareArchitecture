using System;
using UnityEngine;

[Flags]
public enum EnvironmentInteractionMode
{
    None = 0,
    Press = 1 << 0,
    Hold = 1 << 1
}

public readonly struct EnvironmentInteractionInfo
{
    public EnvironmentInteractionInfo(
        EnvironmentInteractionMode modes,
        int priority,
        string verb,
        bool isActionable = true,
        string holdVerb = null,
        bool isPressActionable = true,
        bool hidesPromptAfterPress = false)
    {
        Modes = modes;
        Priority = priority;
        Verb = verb;
        IsActionable = isActionable;
        HoldVerb = holdVerb ?? string.Empty;
        IsPressActionable = isPressActionable;
        HidesPromptAfterPress = hidesPromptAfterPress;
    }

    public EnvironmentInteractionMode Modes { get; }
    public int Priority { get; }
    public string Verb { get; }

    /// <summary>Press와 Hold를 함께 받는 대상에서 길게 눌렀을 때의 동작 안내입니다. Verb는 탭 동작 안내가 됩니다.</summary>
    public string HoldVerb { get; }

    /// <summary>false면 안내 문구만 보여 주고 입력은 받지 않습니다(예: 잠긴 문).</summary>
    public bool IsActionable { get; }

    /// <summary>false면 탭 동작만 안내 문구로 남기고 받지 않습니다. 길게 누르기는 그대로 받습니다(예: 가득 찬 가방에 넣기).</summary>
    public bool IsPressActionable { get; }

    /// <summary>true면 누른 플레이어 화면에서 안내를 지우고, 시선이 다른 대상으로 옮겨졌다가 돌아올 때 다시 보여 줍니다(예: SELL 표지판).</summary>
    public bool HidesPromptAfterPress { get; }
}

/// <summary>
/// 플레이어가 Context 슬롯으로 실행할 수 있는 환경 대상의 공통 계약입니다.
/// </summary>
public interface IEnvironmentInteractable
{
    /// <summary>
    /// 시선 판정에 쓰는 Collider입니다. 중첩 프리팹 안의 자식 Collider여도 됩니다.
    /// </summary>
    Collider InteractionCollider { get; }

    bool TryGetInteraction(
        IEnvironmentInteractor interactor,
        out EnvironmentInteractionInfo info);

    void Interact(
        IEnvironmentInteractor interactor,
        EnvironmentInteractionMode mode);
}
