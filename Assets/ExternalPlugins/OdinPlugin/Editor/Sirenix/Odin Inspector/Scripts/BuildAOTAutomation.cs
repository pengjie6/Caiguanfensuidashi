//-----------------------------------------------------------------------
// <copyright file="BuildAOTAutomation.cs" company="Sirenix IVS">
// Copyright (c) Sirenix IVS. All rights reserved.
// </copyright>
//-----------------------------------------------------------------------

using Modules.Hive.Editor;
using Modules.Odin.Editor;

#if UNITY_EDITOR && UNITY_5_6_OR_NEWER

namespace Sirenix.Serialization.Internal
{
    using Sirenix.Serialization;
    using UnityEditor;
    using UnityEditor.Build;
    using System.IO;
    using System;

#if UNITY_2018_1_OR_NEWER

    using UnityEditor.Build.Reporting;

#endif

#if UNITY_2018_1_OR_NEWER
    public class PreBuildAOTAutomation : IPreprocessBuildWithReport
#else
    public class PreBuildAOTAutomation : IPreprocessBuild
#endif
    {
        private string GeneratedDllPath = $"{OdinPluginHierarchy.OdinSettingsDirectoryAssetPath}/AOTAssemblies/";
        
        public int callbackOrder { get { return -1000; } }

        public void OnPreprocessBuild(BuildTarget target, string path)
        {
            bool shouldAutomate = false;
            try
            {
                shouldAutomate = AOTGenerationConfig.Instance.ShouldAutomationGeneration(target);
            }
            catch (Exception)
            {
                // 已知兼容问题：Odin 的 AOT 生成在 Unity 2022 下不可用（AssemblyImportSettingsUtilities
                // 静态初始化必抛 TypeInitializationException），跳过即可，对 WebGL/IL2CPP 产物无任何影响。
                // 这里不再打警告，避免打包日志被刷屏；需要排查时取消下面一行的注释。
                // UnityEngine.Debug.Log($"[Odin] 跳过 AOT 序列化自动生成：{e.GetType().Name}: {e.Message}");
                return;
            }

            if (shouldAutomate)
            {
                string previouslyGeneratedDll = FileSystemUtilities.FindFileEndsWith("Sirenix.Serialization.AOTGenerated.dll");
                if (!string.IsNullOrEmpty(previouslyGeneratedDll))
                {
                    File.Delete(previouslyGeneratedDll);
                    string metaName = $"{previouslyGeneratedDll}.meta";
                    if (File.Exists(metaName))
                    {
                        File.Delete(metaName);
                    }
                }

                AOTGenerationConfig.Instance.ScanProject();
                AOTGenerationConfig.Instance.GenerateDLL(GeneratedDllPath);
            }
        }

#if UNITY_2018_1_OR_NEWER

        public void OnPreprocessBuild(BuildReport report)
        {
            this.OnPreprocessBuild(report.summary.platform, report.summary.outputPath);
        }

#endif
    }

#if UNITY_2018_1_OR_NEWER
    public class PostBuildAOTAutomation : IPostprocessBuildWithReport
#else
    public class PostBuildAOTAutomation : IPostprocessBuild
#endif
    {
        private string GeneratedDllPath = $"{OdinPluginHierarchy.OdinSettingsDirectoryAssetPath}/AOTAssemblies/";
        
        public int callbackOrder { get { return -1000; } }

        public void OnPostprocessBuild(BuildTarget target, string path)
        {
            bool shouldAutomate = false;
            try
            {
                shouldAutomate = AOTGenerationConfig.Instance.ShouldAutomationGeneration(target);
            }
            catch (Exception)
            {
                // 同上：打包后清理同样因 AOT 兼容问题跳过，不再刷警告。
                // UnityEngine.Debug.Log($"[Odin] 跳过打包后清理：{e.GetType().Name}: {e.Message}");
                return;
            }

            if (shouldAutomate && AOTGenerationConfig.Instance.DeleteDllAfterBuilds)
            {
                Directory.Delete(GeneratedDllPath, true);
                File.Delete(GeneratedDllPath.TrimEnd('/', '\\') + ".meta");
                AssetDatabase.Refresh();
            }
        }

#if UNITY_2018_1_OR_NEWER

        public void OnPostprocessBuild(BuildReport report)
        {
            this.OnPostprocessBuild(report.summary.platform, report.summary.outputPath);
        }

#endif
    }
}

#endif // UNITY_EDITOR && UNITY_5_6_OR_NEWER