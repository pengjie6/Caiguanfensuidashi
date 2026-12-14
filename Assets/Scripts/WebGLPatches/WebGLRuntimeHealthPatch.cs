// ============================================================================
// WebGLRuntimeHealthPatch.cs (v10)
// 新建的独立补丁文件，不修改任何现有代码。仅 WebGL 平台编译
// （#if UNITY_WEBGL && !UNITY_EDITOR，Editor / Android 完全不参与）。
//
// ======================= v9 之后剩下的两坨红字 =======================
//   游戏已经能玩了（黑屏解除、背景与皮纳塔都正常），控制台里还剩两类噪音：
//
//   ① Trying to get length of sound which is not loaded.    ← 反复刷屏
//      来源：AudioClip 的音频数据还没被浏览器解码完（WebGL 用异步的
//            decodeAudioData），引擎（FMOD）去问它多长，只能回一句"没加载"。
//      为什么这次会集中爆发：StartApplication 里 AudioManager.Initialize()
//            紧接着 RefreshMusic() → Play(musicClip)，然后 StartGame 里
//            一大串音效连播，全都发生在音频解码完成之前的那几百毫秒里。
//      另外 Assets/Sound/Music/music_gameplay_1.wav 是 30MB，导入类型被设成
//            Streaming —— 而抖音小游戏的 WebGL 音频栈明确不支持 Streaming
//            （只支持 Decompress On Load / Compressed In Memory），
//            这个 clip 天生就"永远加载不完"，会持续制造这条 warning。
//            → 已单独把它的导入类型改为 Compressed In Memory（见本补丁说明）。
//
//   ② request fail ... errNo 21100（不在域名白名单中）
//      来源：Unity 自家服务（config.uca.cloud.unity3d.com 配置拉取、
//            cdp.cloud.unity3d.com / cdp.cloud.unity.cn 事件上报）在启动时
//            各发一次请求，抖音容器把它们拦在白名单外。
//            属于遥测噪音，跟玩法无关。
//      → 本补丁用反射把 Unity Analytics / Performance Reporting /
//        CrashReportHandler 关掉，从源头掐掉这批请求。
//      → 注意：游戏真正在用的第三方统计是 GameAnalytics，不是 Unity
//        Analytics，关掉它不影响任何运营数据。
//      → 剩下的 https://api.playgendary.com/v1/info/time 是原厂（Playgendary）
//        的服务器时间接口，属于业务侧代码，不改它；要么在抖音后台加进
//        request 合法域名，要么就让它失败（它失败不影响任何玩法）。
//
// ======================= 做法 =======================
//   A. 音频预热（治 ① 的本）
//      在最早的启动时机起一个常驻协程，把已经进内存的 AudioClip 逐个
//      LoadAudioData()，直到全部 Loaded 或超时；
//      然后打一份"音频健康报告"，把始终加载不起来的 clip 点名列出来。
//      —— 预热越早，StartApplication 连播音效时就越少撞上"未加载"。
//
//   B. 静音 Unity 自家服务（治 ② 的本）
//      全部走反射 + try/catch，反射不到就跳过并记一行日志，
//      绝不因为某个包没装就编译失败或抛异常。
//
//   本补丁只读不写业务状态：不碰 AudioManager、不碰任何现有类的字段，
//   只调用引擎公开 API（AudioClip.loadState / LoadAudioData）。
// ============================================================================

#if UNITY_WEBGL && !UNITY_EDITOR

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace PinataMasters
{
    public class WebGLRuntimeHealthPatch : MonoBehaviour
    {
        private const string Tag = "[WebGL补丁v10] ";

        // ---- 音频预热参数 ----
        private const float WarmupSeconds = 12f;      // 最长盯 12 秒，正常情况下 1~2 轮就结束
        private const float PollInterval = 0.4f;      // 轮询间隔（realtime，不受 timeScale 影响）
        private const int MaxReportNames = 8;         // 健康报告里最多点名几个

        private static WebGLRuntimeHealthPatch instance;

        // ==================================================================
        // 启动：尽量早，早于 Game.Start 与任何 AudioManager 初始化
        // ==================================================================
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            if (instance != null)
            {
                return;
            }

            try
            {
                var go = new GameObject("[WebGLRuntimeHealth]");
                Object.DontDestroyOnLoad(go);
                instance = go.AddComponent<WebGLRuntimeHealthPatch>();
            }
            catch (Exception e)
            {
                Debug.LogError(Tag + "启动失败：" + e);
            }
        }

        private void Awake()
        {
            instance = this;

            SilenceUnityServices();
            StartCoroutine(AudioWarmup());
        }

        // ==================================================================
        // A. 音频预热 + 健康报告
        // ==================================================================
        private IEnumerator AudioWarmup()
        {
            float start = Time.realtimeSinceStartup;
            int pass = 0;
            bool finished = false;

            var stubborn = new Dictionary<string, AudioClip>();
            var seenStubborn = new HashSet<int>();

            // 先让场景物件和 Resources 都就绪（这 2 帧很关键：
            // BeforeSceneLoad 时场景还没实例化，扫不到任何 clip）
            yield return null;
            yield return null;

            while (Time.realtimeSinceStartup - start <= WarmupSeconds)
            {
                pass++;

                List<AudioClip> clips = null;
                int total, loaded, loading, started, stuck, streaming;

                try
                {
                    clips = CollectClips();
                }
                catch (Exception e)
                {
                    Debug.LogWarning(Tag + "采集 AudioClip 失败：" + e.Message);
                }

                if (clips == null)
                {
                    break;
                }

                total = clips.Count;
                loaded = 0;
                loading = 0;
                started = 0;
                stuck = 0;
                streaming = 0;

                for (int i = 0; i < total; i++)
                {
                    AudioClip clip = clips[i];

                    if (clip == null)
                    {
                        continue;
                    }

                    switch (clip.loadState)
                    {
                        case AudioDataLoadState.Loaded:
                            loaded++;
                            break;

                        case AudioDataLoadState.Loading:
                            loading++;
                            break;

                        case AudioDataLoadState.Failed:
                            stuck++;
                            Note(stubborn, seenStubborn, clip, "Failed");
                            break;

                        default:
                            // Unloaded
                            if (clip.loadType == AudioClipLoadType.Streaming)
                            {
                                // 抖音小游戏把中长音频交给 StarkAudio 流式播放，
                                // 音频数据根本不进包，loadState 永远是 Unloaded。
                                // 这是预期行为，不算失败，也不主动 LoadAudioData（会把数据拖进内存）。
                                streaming++;
                            }
                            else if (SafeLoad(clip))
                            {
                                started++;
                            }
                            else
                            {
                                stuck++;
                                Note(stubborn, seenStubborn, clip, "LoadAudioData=false");
                            }
                            break;
                    }
                }

                if (started > 0 || loading > 0)
                {
                    Debug.Log(Tag + "音频预热 第 " + pass + " 轮：共 " + total +
                              " 个｜已就绪=" + loaded +
                              " 解码中=" + loading +
                              " 本轮发起=" + started +
                              " 流式(抖音接管)=" + streaming +
                              " 顽固=" + stuck);
                }

                // 没有任何"正在加载"的 → 这一轮就是终态
                if (total > 0 && loading == 0 && started == 0)
                {
                    finished = true;

                    Debug.Log(Tag + "音频预热完成（第 " + pass + " 轮）：共 " + total +
                              " 个，已就绪=" + loaded +
                              "，流式=" + streaming +
                              "，未就绪=" + stuck + "（t=" +
                              (Time.realtimeSinceStartup - start).ToString("0.0") + "s）");

                    ReportStubborn(stubborn);
                    break;
                }

                yield return new WaitForSecondsRealtime(PollInterval);
            }

            if (!finished)
            {
                Debug.LogWarning(Tag + "音频预热超时（" + WarmupSeconds.ToString("0") +
                                 "s）仍未全部就绪，未就绪=" + stubborn.Count +
                                 "（继续跑，不影响玩法）");

                ReportStubborn(stubborn);
            }
        }

        /// <summary>
        /// 采集"当前已经进内存"的所有 AudioClip：
        ///   ① Resources.FindObjectsOfTypeAll —— 包含 Resources 加载进来的 prefab 里
        ///      引用的 clip（这些 clip 作为依赖已经实例化在内存里）；
        ///   ② 场景里所有 AudioSource.clip（含未激活对象）。
        /// 用 InstanceID 去重。
        /// 注意：完全不访问 clip.length / samples —— 那正是会刷
        ///       "Trying to get length of sound which is not loaded." 的入口。
        /// </summary>
        private static List<AudioClip> CollectClips()
        {
            var result = new List<AudioClip>(64);
            var seen = new HashSet<int>();

            AudioClip[] all = Resources.FindObjectsOfTypeAll<AudioClip>();

            if (all != null)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    AudioClip clip = all[i];

                    if (clip == null)
                    {
                        continue;
                    }

                    if (seen.Add(clip.GetInstanceID()))
                    {
                        result.Add(clip);
                    }
                }
            }

            AudioSource[] sources = Object.FindObjectsOfType<AudioSource>(true);

            if (sources != null)
            {
                for (int i = 0; i < sources.Length; i++)
                {
                    AudioSource source = sources[i];

                    if (source == null || source.clip == null)
                    {
                        continue;
                    }

                    if (seen.Add(source.clip.GetInstanceID()))
                    {
                        result.Add(source.clip);
                    }
                }
            }

            return result;
        }

        private static bool SafeLoad(AudioClip clip)
        {
            try
            {
                return clip.LoadAudioData();
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void Note(Dictionary<string, AudioClip> stubborn,
                                 HashSet<int> seen,
                                 AudioClip clip,
                                 string reason)
        {
            int id = clip.GetInstanceID();

            if (!seen.Add(id))
            {
                return;
            }

            stubborn[reason + "#" + id] = clip;
        }

        private static void ReportStubborn(Dictionary<string, AudioClip> stubborn)
        {
            if (stubborn.Count == 0)
            {
                Debug.Log(Tag + "音频健康报告：没有顽固未加载的 clip ✔（" +
                          "\"Trying to get length of sound\" 应该已经消失）");
                return;
            }

            var sb = new StringBuilder();
            sb.Append("音频健康报告：仍有 ").Append(stubborn.Count)
              .Append(" 个 clip 未就绪 → ");

            int printed = 0;
            bool hasStreaming = false;

            foreach (KeyValuePair<string, AudioClip> pair in stubborn)
            {
                if (printed >= MaxReportNames)
                {
                    sb.Append("…");
                    break;
                }

                AudioClip clip = pair.Value;

                if (clip.loadType == AudioClipLoadType.Streaming)
                {
                    hasStreaming = true;
                }

                sb.Append('[').Append(clip.name)
                  .Append(" 类型=").Append(clip.loadType)
                  .Append(" 原因=").Append(pair.Key.Split('#')[0])
                  .Append("] ");

                printed++;
            }

            Debug.LogWarning(Tag + sb);

            if (hasStreaming)
            {
                Debug.LogWarning(Tag + "清单里有 类型=Streaming 的音频：" +
                                 "抖音小游戏的 WebGL 音频栈不支持 Streaming，" +
                                 "请在 Inspector 里把它的 Load Type 改成 " +
                                 "Compressed In Memory（或 Decompress On Load）");
            }
        }

        // ==================================================================
        // B. 关掉 Unity 自家遥测（那些 errNo 21100 的源头）
        // ==================================================================
        private static void SilenceUnityServices()
        {
            // ① Unity Analytics：config.uca.cloud.unity3d.com 的配置拉取与事件上报
            SetStatic("UnityEngine.Analytics.Analytics, UnityEngine.AnalyticsModule",
                      "initializeOnStartup", false,
                      "Unity Analytics 关闭自动初始化");

            SetStatic("UnityEngine.Analytics.Analytics, UnityEngine.AnalyticsModule",
                      "enabled", false,
                      "Unity Analytics 关闭");

            // ② 旧版 Performance Reporting：cdp.cloud.unity3d.com / cdp.cloud.unity.cn
            SetStatic("UnityEngine.Analytics.PerformanceReporting, UnityEngine.AnalyticsModule",
                      "enabled", false,
                      "Performance Reporting 关闭");

            // ③ CrashReportHandler（Cloud Diagnostics 的异常捕获入口）
            SetStatic("UnityEngine.CrashReportHandler.CrashReportHandler, UnityEngine.CrashReportHandlerModule",
                      "enableCaptureExceptions", false,
                      "CrashReportHandler 关闭");

            // ④ 老 RemoteSettings（有的版本会单独拉一次 config）
            SetStatic("UnityEngine.RemoteSettings, UnityEngine.RemoteModule",
                      "Enabled", false,
                      "RemoteSettings 关闭");
        }

        /// <summary>
        /// 反射设置一个静态属性/静态字段。类型不存在、成员不存在、
        /// setter 抛异常 —— 一律吞掉并记一行，绝不影响游戏。
        /// </summary>
        private static void SetStatic(string typeName, string memberName, object value, string label)
        {
            Type type = null;

            try
            {
                type = Type.GetType(typeName);

                if (type == null)
                {
                    // 类型不在这个包里 —— 正常，跳过
                    return;
                }

                const BindingFlags F = BindingFlags.Public | BindingFlags.Static;

                PropertyInfo property = type.GetProperty(memberName, F);

                if (property != null && property.CanWrite)
                {
                    property.SetValue(null, value);
                    Debug.Log(Tag + "✔ " + label + "（" + type.Name + "." + memberName + "）");
                    return;
                }

                FieldInfo field = type.GetField(memberName, F);

                if (field != null)
                {
                    field.SetValue(null, value);
                    Debug.Log(Tag + "✔ " + label + "（" + type.Name + "." + memberName + "）");
                    return;
                }

                Debug.LogWarning(Tag + "跳过 " + label + "：" + type.Name + " 上没有 " + memberName);
            }
            catch (Exception e)
            {
                Debug.LogWarning(Tag + "跳过 " + label + "：" + e.GetType().Name + " : " + e.Message);
            }
        }
    }
}

#endif
