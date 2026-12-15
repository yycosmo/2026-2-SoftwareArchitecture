#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// 뼈 흩어짐 연출을 바로 확인할 수 있도록 Inspector에 스켈레톤 즉시 사망 버튼을 추가합니다.
/// </summary>
[CustomEditor(typeof(SkeletonBoneScatterView))]
public class SkeletonBoneScatterViewEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        SkeletonBoneScatterView scatterView = (SkeletonBoneScatterView)target;

        EditorGUILayout.Space(10);
        EditorGUILayout.LabelField("임시 테스트", EditorStyles.boldLabel);

        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            if (GUILayout.Button("즉시 사망 (테스트)"))
            {
                KillForTest(scatterView);
            }
        }
    }

    private static void KillForTest(SkeletonBoneScatterView scatterView)
    {
        // TryKill은 피해 차단(Dormant)을 거치지 않으므로 조립 도중에도 죽일 수 있습니다.
        // 낮/황혼에는 스켈레톤이 이미 사망 상태로 시작하므로 밤에 눌러야 낙하 연출을 볼 수 있습니다.
        // State Authority에서만 동작하므로 클라이언트 에디터에서는 실패합니다.
        bool wasKilled =
            scatterView.TryGetComponent(out NetworkHealth health) &&
            health.Object != null &&
            health.Object.IsValid &&
            health.TryKill();
        if (!wasKilled)
        {
            Debug.LogWarning(
                $"{scatterView.name}: 즉시 사망에 실패했습니다. 호스트(State Authority)에서 살아 있는 스켈레톤에만 동작합니다.",
                scatterView);
        }
    }
}
#endif
