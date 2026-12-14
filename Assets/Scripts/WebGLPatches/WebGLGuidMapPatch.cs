// ============================================================================
// WebGLGuidMapPatch.cs (v9)
// 新建的独立补丁文件，不修改任何现有代码。仅 WebGL 平台编译（Editor/Android 完全不参与）。
//
// ======================= 这一版解决的真问题 =======================
//   现象：v8 之后黑屏遮罩已经撤掉（LoaderScreen 消失），主角也能移动，
//         但整个场景是空的 —— 只有相机背景色 (0.1, 0.05, 0.13) + 一个主角。
//
//   追下去发现两件事：
//     ① 日志里的 ArgumentNullException: key，来源是
//        Arena.ShowBack(GameObject prefab) 里的
//            if (!backs.ContainsKey(prefab)) ...
//        Dictionary 的 key 是 null 时就会抛这个异常；
//        而 prefab 来自 SelectorLevels.GetLevels.GetPrefabBack(Player.Level)
//        → LevelConfig.AssetBack.GetAsset()。
//     ② 也就是说「所有走 AssetLink 加载的美术资源」在 WebGL 包里全返回 null：
//        背景、皮纳塔、障碍、音效全都加载不到 —— 所以场景是空的。
//
//   AssetLink 的加载链路是：
//       AssetLink(assetGUID) → GUIDMapper.GUIDToAssetPath(guid)
//                            → 拼出 ResourcePath → Resources.Load(...)
//   而 GUIDMapper 在非 Editor 下靠 StreamingAssets/guids 这个 JSON 映射表；
//   该文件只由 Editor 打包前处理（GuidMapperBuildProcess）临时生成。
//   运行时代码的读取方式是：
//       WWW(file:///.../StreamingAssets/guids) 或 File.Exists(...)
//   在 WebGL 里 streamingAssetsPath 是 http(s) 地址，
//   既不含 "file:///" 也没有真实文件系统 → 两条路都失败 →
//   guidMap 永远是空字典 + isParse=true 被锁死 →
//   之后每一次 GUIDToAssetPath 都返回空字符串 →
//   每一个 AssetLink 都加载出 null。
//
// ======================= 修法（不改任何现有代码）=======================
//   把同一份 guid → 资源路径 的映射表，改成打包进 Resources 的 TextAsset
//   （Assets/Resources/WebGLPatches/guidmap.txt，由构建前脚本按同样的规则生成），
//   在 WebGL 启动最早期用反射把它塞进 GUIDMapper 的静态字段：
//       guidMap = 解析出来的字典
//       isParse = true     ← 顺便阻止它再去读那个读不到的 StreamingAssets 文件
//   之后 GUIDMapper 的全部逻辑（FullPath / ResourcePath / Resources.Load）原样生效，
//   所有 AssetLink 资源就都能正常加载了。
//
//   映射表内容与 GuidMapperBuildProcess 生成的 guids 完全等价：
//       guid <TAB> Assets/..../Resources/....prefab
// ============================================================================

#if UNITY_WEBGL && !UNITY_EDITOR

using System;
using System.Collections.Generic;
using System.Reflection;
using Modules.General.HelperClasses;
using UnityEngine;

namespace PinataMasters
{
    public static class WebGLGuidMapPatch
    {
        private const string Tag = "[WebGL补丁v9/GUID] ";
        private const string MapResourcePath = "WebGLPatches/guidmap";

        private static bool installed;
        private static bool failed;

        // ------------------------------------------------------------------
        // 启动：尽一切可能早于任何 AssetLink 的第一次使用
        // ------------------------------------------------------------------
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
        private static void InstallEarly()
        {
            Install("BeforeSplashScreen");
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InstallBeforeScene()
        {
            Install("BeforeSceneLoad");
        }

        private static void Install(string phase)
        {
            if (installed || failed)
            {
                return;
            }

            try
            {
                Type mapper = typeof(GUIDMapper);

                FieldInfo mapField = mapper.GetField("guidMap",
                    BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo parseField = mapper.GetField("isParse",
                    BindingFlags.NonPublic | BindingFlags.Static);

                if (mapField == null || parseField == null)
                {
                    failed = true;
                    Debug.LogError(Tag + "反射不到 GUIDMapper.guidMap / isParse，放弃注入");
                    return;
                }

                TextAsset mapText = Resources.Load<TextAsset>(MapResourcePath);

                if (mapText == null)
                {
                    // 早期阶段 Resources 可能还没就绪 —— 不打 failed，留给下一个回调再试
                    Debug.LogWarning(Tag + "(" + phase + ") 暂时读不到 Resources/" + MapResourcePath +
                                     ".txt，稍后再试");
                    return;
                }

                Dictionary<string, string> map = Parse(mapText.text);

                if (map.Count == 0)
                {
                    Debug.LogWarning(Tag + "(" + phase + ") 映射表解析出 0 条记录，稍后再试");
                    return;
                }

                mapField.SetValue(null, map);

                // 关键：让 GUIDMapper 不要再尝试读 StreamingAssets/guids
                parseField.SetValue(null, true);

                installed = true;

                Debug.Log(Tag + "已注入 " + map.Count + " 条 GUID→路径映射（" + phase +
                          "）。WebGL 下 StreamingAssets/guids 读不到，原本每次资源加载都会是 null");

                SelfCheck(map);
            }
            catch (Exception e)
            {
                failed = true;
                Debug.LogError(Tag + "注入映射表失败：" + e);
            }
        }

        // ------------------------------------------------------------------
        // 解析："guid<TAB>Assets/.../Resources/xxx.prefab" 每行一条
        // ------------------------------------------------------------------
        private static Dictionary<string, string> Parse(string text)
        {
            var map = new Dictionary<string, string>(512);

            if (string.IsNullOrEmpty(text))
            {
                return map;
            }

            string[] lines = text.Split('\n');

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];

                if (line.Length == 0)
                {
                    continue;
                }

                int end = line.Length;

                if (end > 0 && line[end - 1] == '\r')
                {
                    end--;
                }

                int tab = line.IndexOf('\t', 0, end);

                if (tab <= 0 || tab >= end - 1)
                {
                    continue;
                }

                string guid = line.Substring(0, tab);
                string path = line.Substring(tab + 1, end - tab - 1);

                if (guid.Length > 0 && path.Length > 0)
                {
                    map[guid] = path;
                }
            }

            return map;
        }

        // ------------------------------------------------------------------
        // 自检：证明 GUIDMapper 现在真的能给出路径
        // ------------------------------------------------------------------
        private static void SelfCheck(Dictionary<string, string> map)
        {
            try
            {
                string probeGuid = null;
                string probePath = null;

                foreach (KeyValuePair<string, string> pair in map)
                {
                    probeGuid = pair.Key;
                    probePath = pair.Value;
                    break;
                }

                if (probeGuid == null)
                {
                    return;
                }

                string resolved = GUIDMapper.GUIDToAssetPath(probeGuid);
                bool ok = !string.IsNullOrEmpty(resolved) && resolved == probePath;

                Debug.Log(Tag + "自检 " + (ok ? "通过" : "异常") + "：" + probePath + " → " +
                          (string.IsNullOrEmpty(resolved) ? "<空>" : resolved));
            }
            catch (Exception e)
            {
                Debug.LogWarning(Tag + "自检失败（不影响注入）：" + e.Message);
            }
        }
    }
}

#endif
