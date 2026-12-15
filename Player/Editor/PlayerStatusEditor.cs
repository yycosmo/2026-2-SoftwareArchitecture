#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(PlayerStatus))]
public class PlayerStatusEditor : Editor
{
    int debugDamageAmount = 10;

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        PlayerStatus playerStatus = (PlayerStatus)target;

        EditorGUILayout.Space(10);
        EditorGUILayout.LabelField("임시 테스트", EditorStyles.boldLabel);

        debugDamageAmount = EditorGUILayout.IntField("데미지량", debugDamageAmount);

        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            if (GUILayout.Button("데미지 적용 (테스트)"))
            {
                playerStatus.DebugApplyDamage(debugDamageAmount);
            }
        }
    }
}
#endif
