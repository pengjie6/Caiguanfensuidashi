// ============================================================================
// WebGLGuidMapGenerator.cs
// 新建的独立编辑器脚本（只在 Editor 下编译），不修改任何现有代码。
//
// 作用：一键重新生成 Assets/Resources/WebGLPatches/guidmap.txt
//       —— 也就是 WebGL 包里替代 StreamingAssets/guids 的那份「GUID → 资源路径」表。
//
// 什么时候需要点它：
//   · 新增/改名/删除 Resources 下的资源（背景、皮纳塔、障碍、音效…）之后
//   · 打包前想确认映射表是最新的
//
// 菜单：Tools/WebGL/重新生成 GUID 映射表
// ============================================================================

#if UNITY_EDITOR

using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace PinataMasters.EditorTools
{
    public static class WebGLGuidMapGenerator
    {
        private const string OutputPath = "Assets/Resources/WebGLPatches/guidmap.txt";

        [MenuItem("Tools/WebGL/重新生成 GUID 映射表")]
        public static void Generate()
        {
            var map = new Dictionary<string, string>();
            string[] paths = AssetDatabase.GetAllAssetPaths();

            for (int i = 0; i < paths.Length; i++)
            {
                string path = paths[i];

                if (!path.StartsWith("Assets/", System.StringComparison.Ordinal))
                {
                    continue;
                }

                if (path.EndsWith(".cs", System.StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (path.Contains("/Editor/"))
                {
                    continue;
                }

                // 与 GuidMapperBuildProcess 保持一致：只收 Resources 下的资源
                if (!path.Contains("/Resources/"))
                {
                    continue;
                }

                string guid = AssetDatabase.AssetPathToGUID(path);

                if (string.IsNullOrEmpty(guid))
                {
                    continue;
                }

                map[guid] = path;
            }

            var sb = new StringBuilder(map.Count * 64);

            foreach (KeyValuePair<string, string> pair in map)
            {
                sb.Append(pair.Key).Append('\t').Append(pair.Value).Append('\n');
            }

            string directory = Path.GetDirectoryName(OutputPath);

            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(OutputPath, sb.ToString(), new UTF8Encoding(false));
            AssetDatabase.ImportAsset(OutputPath);

            Debug.Log("[WebGL] GUID 映射表已更新：" + OutputPath + "，共 " + map.Count + " 条");
        }
    }
}

#endif
