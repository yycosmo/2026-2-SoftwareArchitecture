using System;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 조작 안내 한 줄입니다. 입력 액션의 바인딩을 키 아이콘으로, 동작 이름을 글자로 표시합니다.
/// </summary>
[Serializable]
public struct ControlHint
{
    [Tooltip("안내할 입력 액션입니다.")]
    [SerializeField] private InputActionReference action;

    [Tooltip("키 아이콘으로 표시할 바인딩 순번입니다. 액션에 바인딩이 여러 개일 때 고릅니다.")]
    [SerializeField, Min(0)] private int bindingIndex;

    [Tooltip("키캡에 표시할 글자입니다. 비우면 바인딩 표시 문자열을 씁니다. 마우스 버튼은 글자 대신 마우스 아이콘을 씁니다.")]
    [SerializeField] private string keyText;

    [Tooltip("키 아이콘 옆에 표시할 동작 이름입니다.")]
    [SerializeField] private string label;

    public InputAction Action => action != null ? action.action : null;
    public int BindingIndex => bindingIndex;
    public string KeyText => keyText;
    public string Label => label;
}
