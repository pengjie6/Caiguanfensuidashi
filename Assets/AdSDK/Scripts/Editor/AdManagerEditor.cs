#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// AdManager 的自定义 Inspector。
///
/// 为什么需要它：
/// 依赖枚举成员上的 [InspectorName("抖音小游戏")]，或者依赖 [CustomPropertyDrawer]，
/// 在 Unity 热重载 / Inspector 缓存 / 面板重建不完整的情况下都可能失效，
/// 结果把枚举原名 TickTok 直接显示出来，看起来像“脚本被改了”。
///
/// 这里直接接管整个 Inspector 的绘制：平台那一行固定用中文下拉框，
/// 其余字段仍然走 Unity 默认的 SerializedProperty 绘制，字段顺序、Header、
/// 列表控件和原来完全一致，Inspector 里存的值也不会发生任何变化。
///
/// 注意：本文件不改动 AdManager.cs，只是在编辑器侧接管显示。
/// </summary>
[CustomEditor(typeof(AdManager))]
[CanEditMultipleObjects]
public class AdManagerEditor : Editor
{
    // 与 AdPlatformType 的成员顺序一一对应。
    private static readonly string[] PlatformLabels =
    {
        "抖音小游戏",
    };

    private const string PlatformFieldName = "adPlatformType";
    private const string ScriptFieldName = "m_Script";

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        SerializedProperty property = serializedObject.GetIterator();
        bool enterChildren = true;

        while (property.NextVisible(enterChildren))
        {
            // 只在第一层（脚本自身字段）遍历，避免把嵌套类型的子属性全展开
            enterChildren = false;

            if (property.name == ScriptFieldName)
            {
                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.PropertyField(property, true);
                }

                continue;
            }

            if (property.name == PlatformFieldName && property.propertyType == SerializedPropertyType.Enum)
            {
                DrawPlatformPopup(property);
                continue;
            }

            EditorGUILayout.PropertyField(property, true);
        }

        serializedObject.ApplyModifiedProperties();
    }

    private static void DrawPlatformPopup(SerializedProperty property)
    {
        int optionCount = Mathf.Min(PlatformLabels.Length, property.enumDisplayNames.Length);
        if (optionCount <= 0)
        {
            EditorGUILayout.PropertyField(property, true);
            return;
        }

        string[] options = new string[optionCount];
        for (int i = 0; i < optionCount; i++)
        {
            options[i] = PlatformLabels[i];
        }

        // enumValueIndex 是成员在枚举里的顺序索引，用它当下标不会因为成员值跳跃而错位。
        int current = Mathf.Clamp(property.enumValueIndex, 0, optionCount - 1);

        EditorGUI.BeginChangeCheck();
        int selected = EditorGUILayout.Popup(new GUIContent("平台"), current, options);
        if (EditorGUI.EndChangeCheck())
        {
            property.enumValueIndex = selected;
        }
    }
}
#endif
