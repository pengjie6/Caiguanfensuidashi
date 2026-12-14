#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// AdPlatformType 的中文下拉显示。
///
/// 为什么需要这个：
/// AdManager.adPlatformType 依赖枚举成员上的 [InspectorName("...")] 来显示中文。
/// 但 Unity 在某些情况下（程序集热重载未完成、Inspector 面板缓存、
/// 或工程内其他 Inspector 扩展接管绘制）会忽略 [InspectorName]，
/// 直接把枚举成员名 TickTok / TopOn / WebChat 显示出来。
///
/// 这里用 PropertyDrawer 显式接管该枚举的绘制，标签固定使用中文，
/// 不再依赖 [InspectorName] 是否被尊重。枚举值本身与顺序完全不变，
/// 序列化数据（场景 / prefab 里存的整数）不受任何影响。
/// </summary>
[CustomPropertyDrawer(typeof(AdPlatformType))]
public class AdPlatformTypeDrawer : PropertyDrawer
{
    private static readonly string[] Labels =
    {
        "抖音小游戏",
        "TopOn聚合",
        "微信小游戏",
    };

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        // 只处理枚举字段；其他类型交回默认绘制
        if (property.propertyType != SerializedPropertyType.Enum)
        {
            EditorGUI.PropertyField(position, property, label, true);
            return;
        }

        EditorGUI.BeginProperty(position, label, property);

        int count = System.Math.Min(Labels.Length, property.enumDisplayNames != null ? property.enumDisplayNames.Length : Labels.Length);
        string[] options = new string[count];
        for (int i = 0; i < count; i++)
        {
            options[i] = Labels[i];
        }

        // enumValueIndex 是成员在枚举中的顺序索引，和成员值一一对应，
        // 用它做 Popup 下标可以保证不会因为成员值跳跃而出错。
        int current = Mathf.Clamp(property.enumValueIndex, 0, Mathf.Max(0, count - 1));

        EditorGUI.BeginChangeCheck();
        int selected = EditorGUI.Popup(position, label.text, current, options);
        if (EditorGUI.EndChangeCheck())
        {
            property.enumValueIndex = selected;
        }

        EditorGUI.EndProperty();
    }
}
#endif
