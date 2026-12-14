// ============================================================================
// WebGLQuietGuardPatch.cs  (v11)
// 新建的独立补丁文件，不修改任何现有代码。
// 只在 WebGL 平台参与编译（#if UNITY_WEBGL && !UNITY_EDITOR），
// Editor / Android / iOS 完全不参与，不影响任何一个现有构建。
//
// 配套文件：Assets/Plugins/WebGLPatches/WebGLQuietGuard.jslib
//
// ---------------------------- 它做什么 ----------------------------
// 本身几乎不做事，只有一个用途：把 jslib 里那个静音函数"钉住"。
//
// 为什么要这一层？
//   ① Emscripten 在 Release 构建里会做 Dead Code Elimination：
//      如果 jslib 里的函数没有任何 C# 侧引用，它可能连同 __postset
//      一起被优化掉 —— 静音就失效了。这里用 DllImport 建立强引用，
//      保证符号一定存在。
//   ② __postset 已在框架初始化时执行过一次（那是最早、最关键的一次），
//      这里在 SubsystemRegistration（所有 RuntimeInitializeOnLoadMethod
//      中最早的一档）再调一次做兜底确认，安装函数本身是幂等的，
//      重复调用不会重复包装 console。
//
// ---------------------------- 关于 OPS 混淆 ----------------------------
// 项目 WebGL 构建启用了 OPS Obfuscator（会重命名类型/方法/字段）。
// 所以 DllImport 必须用 EntryPoint 显式写死导出名，
// 不能依赖"方法名 == 导出名"这个默认规则，否则混淆后一调就崩。
// 同时用 [Preserve] 防止托管裁剪把这个方法整个删掉。
// ============================================================================

#if UNITY_WEBGL && !UNITY_EDITOR

using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Scripting;
using Debug = UnityEngine.Debug;

namespace PinataMasters
{
    public static class WebGLQuietGuardPatch
    {
        private const string Tag = "[WebGL补丁v11] ";

        // EntryPoint 必须显式指定：混淆器会改方法名，但改不到这里的字符串。
        [DllImport("__Internal", EntryPoint = "WebGLQuietGuard_Install")]
        private static extern void QuietGuardInstallInternal();

        [Preserve]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Install()
        {
            try
            {
                QuietGuardInstallInternal();
            }
            catch (Exception e)
            {
                // 静音失败绝不能影响游戏 —— 只留一行提示，剩下照常跑
                Debug.LogWarning(Tag + "console 静音安装失败（不影响玩法）：" +
                                 e.GetType().Name + " : " + e.Message);
            }
        }
    }
}

#endif
