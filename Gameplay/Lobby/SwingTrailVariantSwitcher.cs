using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// [테스트 씬 전용] F7을 누를 때마다 씬의 모든 무기 휘두름 잔상을 다음 버전 모양으로 바꿉니다.
/// 무기를 들고 직접 휘둘러 잔상 버전을 비교하는 도구라 네트워크 상태 없이 이 클라이언트의 표현만 바꿉니다.
/// 플레이 중 Inspector에서 값을 고치면 지금 버전에 바로 반영됩니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class SwingTrailVariantSwitcher : MonoBehaviour
{
    [Serializable]
    private sealed class TrailLook
    {
        public string label;
        [Tooltip("끄면 잔상을 그리지 않습니다.")]
        public bool visible = true;
        [Min(0f)] public float time = 0.12f;
        [Tooltip("무기마다 원래 폭에 곱하는 배율입니다.")]
        [Min(0f)] public float widthScale = 1f;
        public AnimationCurve widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
        public Gradient colorGradient = new();
        public Material material;
    }

    [Tooltip("F7로 순환할 잔상 버전입니다. 첫 항목은 무기 프리팹의 현재 값과 같아야 합니다.")]
    [SerializeField] private TrailLook[] looks = Array.Empty<TrailLook>();

    private readonly Dictionary<TrailRenderer, float> originalWidths = new();
    private int index;
    private GUIStyle labelStyle;

    private void Update()
    {
        if (Keyboard.current == null || !Keyboard.current.f7Key.wasPressedThisFrame)
        {
            return;
        }

        index = (index + 1) % looks.Length;
        Apply();
    }

    private void OnValidate()
    {
        if (Application.isPlaying)
        {
            Apply();
        }
    }

    private void Apply()
    {
        // 플레이 중 Inspector에서 배열을 줄이면 지금 번호가 범위를 벗어날 수 있습니다.
        if (index >= looks.Length)
        {
            return;
        }

        TrailLook look = looks[index];
        foreach (WeaponSwingTrail weapon in FindObjectsByType<WeaponSwingTrail>(
                     FindObjectsInactive.Include,
                     FindObjectsSortMode.None))
        {
            TrailRenderer trail = weapon.Trail;
            if (!originalWidths.TryGetValue(trail, out float width))
            {
                width = trail.widthMultiplier;
                originalWidths.Add(trail, width);
            }

            trail.Clear();
            trail.enabled = look.visible;
            trail.time = look.time;
            trail.widthMultiplier = width * look.widthScale;
            trail.widthCurve = look.widthCurve;
            trail.colorGradient = look.colorGradient;
            trail.sharedMaterial = look.material;
        }
    }

    private void OnGUI()
    {
        if (index >= looks.Length)
        {
            return;
        }

        labelStyle ??= new GUIStyle(GUI.skin.box)
        {
            fontSize = 18,
            alignment = TextAnchor.MiddleLeft
        };

        // 상단 중앙은 EffectShowcaseRunner 안내가 쓰므로 그 아래 왼쪽에 둡니다.
        GUI.Box(
            new Rect(16f, 104f, 520f, 36f),
            $"잔상 {index + 1}/{looks.Length} {looks[index].label} — F7 다음",
            labelStyle);
    }
}
