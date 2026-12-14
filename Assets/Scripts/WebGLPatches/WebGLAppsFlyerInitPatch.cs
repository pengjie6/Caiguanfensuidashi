// ============================================================================
// WebGLAppsFlyerInitPatch.cs (v8)
// 新建的独立补丁文件，不修改任何现有代码。仅 WebGL 平台编译（Editor/Android 完全不参与）。
//
// ======================= 已经确认的事实链 =======================
//   · 启动链路：Game.Start() → ServiceInitialization.Initialize()
//       → InitializationQueue.Apply() → 逐个 RegisterService 串行初始化
//       → 全完成 → onComplete → ServiceInitialization_OnServicesInitialized
//       → StartApplication() → 最后一句 loaderScreen.Hide()
//   · 黑屏 = LoaderScreen.Show() 里 backImage = Color.black 那块全屏黑底。
//     只有 Hide() 被走到才会淡出消失。
//   · v5 确认：卡死原因是 AnalyticsProcessor 的 await 永不返回
//     （AppsFlyer IsAsyncInitializationEnabled 在 WebGL 写死 true + Task.Run 无线程池）。
//   · v7 确认：把 IAnalyticsManagerSettings.Services 换成空数组后，
//     ServicesInitializer 走「空数组同步完成」分支，队列能自然走完（剩余 0）。
//   · v8 本轮确认（v7 日志）：队列确实走空了，但 StartApplication() 内部
//     抛了 NullReferenceException + ArgumentNullException(key)，
//     于是它最后一行 loaderScreen.Hide() 永远执行不到 —— 黑屏的真正最后一环。
//
// ======================= v8 的修法 =======================
//   不再「等它炸完再抢救」，而是把队列的完成回调整体接管：
//     ① 在 InitializationQueue.OnServicePreInit（Apply 内部、onComplete 已设置、
//        但尚未 Invoke 的唯一时机）用反射取出官方 onComplete，
//        再把 onComplete 换成本补丁的包装方法；
//     ② 包装方法先 try/catch 调官方回调（= StartApplication）：
//          成功 → 什么都不做，说明官方已经把黑屏撤了；
//          抛异常 → 记下异常类型/消息，然后进入 ③；
//     ③ 兜底收尾：把 StartApplication 里「还没走到的后续步骤」逐条补跑，
//        每条单独 try/catch 并打日志 —— 这样下一步日志会直接告诉我们是哪一条炸的；
//        最后一定执行 loaderScreen.Hide()；
//        若 1 秒后 LoaderScreen 还在（DOTween 淡出没跑），直接把它的 GameObject 关掉
//        并替它广播 OnLoaderHide，让 Game 走自己的销毁流程。
//   v7 的看门狗、清空分析服务、三层兜底全部保留，作为最后保险。
// ============================================================================

#if UNITY_WEBGL && !UNITY_EDITOR

using System;
using System.Collections;
using System.Reflection;
using Modules.Analytics;
using Modules.General;
using Modules.General.Abstraction;
using Modules.General.InitializationQueue;
using Modules.General.ServicesInitialization;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace PinataMasters
{
    public class WebGLStartupBypassPatch : MonoBehaviour
    {
        private const string Tag = "[WebGL补丁v8] ";

        // ---- 时间参数（全部基于 Elapsed() 的相对时间，不受 timeScale 影响）----
        private const float TickInterval = 0.25f;
        private const float VerboseUntil = 3f;
        private const float StallThreshold = 1.2f;
        private const float KickWait = 1.0f;
        private const float PumpWait = 1.0f;
        private const float ForceWait = 1.0f;
        private const float RescueAfter = 3.0f;
        private const float HardDeadline = 8f;

        // ---- 静态状态 ----
        private static object analyticsInstance;
        private static bool settingsNeutralized;
        private static bool hookInstalled;

        private static Action capturedQueueComplete;   // 官方 onComplete（=StartApplication 入口）
        private static bool completeWrapped;           // 是否已接管
        private static bool finishStartupDone;         // 兜底收尾只做一次
        private static float completeTime = -1f;       // 队列完成时刻

        // ---- 反射成员 ----
        private FieldInfo queueField;
        private FieldInfo onCompleteField;
        private FieldInfo itemServiceTypeField;
        private MethodInfo registerServiceMethod;
        private FieldInfo onInitializedField;
        private MethodInfo beforeInitMethod;
        private MethodInfo afterInitMethod;

        private bool reflectOk;

        // ---- 运行时状态 ----
        private float bootTime;
        private float lastTickTime;
        private float lastChangeTime;
        private int lastCount = -1;
        private string lastSignature = "";

        private bool analyticsKicked;
        private bool pumpDone;
        private bool forceDone;
        private bool rescueDone;
        private bool hardHid;
        private bool reportedStarted;
        private float kickTime = -1f;
        private float pumpTime = -1f;
        private float forceTime = -1f;
        private float emptyTime = -1f;
        private float rescueTime = -1f;
        private int postChecks;

        // ------------------------------------------------------------------
        // 启动
        // ------------------------------------------------------------------
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            HookQueuePreInit();

            var go = new GameObject("[WebGLStartupBypass]");
            Object.DontDestroyOnLoad(go);
            go.AddComponent<WebGLStartupBypassPatch>();
        }

        private static void HookQueuePreInit()
        {
            try
            {
                InitializationQueue.Instance.OnServicePreInit += OnServicePreInit;
                hookInstalled = true;
                Debug.Log(Tag + "已挂上 InitializationQueue.OnServicePreInit（接管完成回调 + 蹲点分析服务）");
            }
            catch (Exception e)
            {
                hookInstalled = false;
                Debug.LogError(Tag + "挂 OnServicePreInit 失败：" + e);
            }
        }

        /// <summary>
        /// OnServicePreInit 在 Apply() 内部、每个服务 InitializeService 之前触发。
        /// 这一刻：onComplete 已经被 ServiceInitialization.Initialize() 设好，但还没被 Invoke，
        /// 是唯一能干净接管「官方收尾」的时机。
        /// </summary>
        private static void OnServicePreInit(object registerable)
        {
            TryWrapQueueComplete();

            if (registerable == null)
            {
                return;
            }

            string typeName = registerable.GetType().Name;

            if (typeName.IndexOf("AnalyticsProcessor", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return;
            }

            analyticsInstance = registerable;
            Debug.Log(Tag + "蹲到 AnalyticsProcessor 实例：" + registerable.GetType().FullName);

            NeutralizeAnalyticsSettings();
        }

        // ------------------------------------------------------------------
        // ① 接管队列完成回调
        // ------------------------------------------------------------------
        private static void TryWrapQueueComplete()
        {
            if (completeWrapped)
            {
                return;
            }

            try
            {
                FieldInfo field = typeof(InitializationQueue).GetField(
                    "onComplete", BindingFlags.NonPublic | BindingFlags.Instance);

                if (field == null)
                {
                    Debug.LogWarning(Tag + "找不到 InitializationQueue.onComplete 字段，放弃接管（退回看门狗）");
                    return;
                }

                InitializationQueue iq = InitializationQueue.Instance;
                Action original = field.GetValue(iq) as Action;

                if (original == null)
                {
                    // onComplete 还没被设置，下一轮 pre-init 再试
                    return;
                }

                capturedQueueComplete = original;
                iq.SetOnComplete(OnQueueCompleteWrapped);
                completeWrapped = true;

                Debug.Log(Tag + "已接管队列完成回调。官方收尾 = " + DescribeDelegate(original) +
                          " → 它中途炸掉也会被兜住并撤掉黑屏");
            }
            catch (Exception e)
            {
                Debug.LogWarning(Tag + "接管完成回调失败：" + e.GetType().Name + " : " + e.Message);
            }
        }

        private static string DescribeDelegate(Delegate d)
        {
            if (d == null)
            {
                return "null";
            }

            try
            {
                Delegate[] list = d.GetInvocationList();
                var sb = new System.Text.StringBuilder();

                for (int i = 0; i < list.Length; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(" + ");
                    }

                    object target = list[i].Target;
                    sb.Append(list[i].Method.Name);
                    sb.Append("@");
                    sb.Append(target == null ? "static" : target.GetType().Name);
                }

                return sb.ToString();
            }
            catch (Exception)
            {
                return d.ToString();
            }
        }

        /// <summary>
        /// 队列全部服务完成 → 先走官方收尾（StartApplication），再兜底。
        /// 这里用 static 是因为 onComplete 是 static 事件源，拿不到组件实例引用也无所谓。
        /// </summary>
        private static void OnQueueCompleteWrapped()
        {
            completeTime = Time.realtimeSinceStartup;

            Debug.Log(Tag + "===== 队列全部完成 → 进入官方收尾 StartApplication =====");

            bool officialOk = true;

            if (capturedQueueComplete != null)
            {
                try
                {
                    capturedQueueComplete();
                }
                catch (Exception e)
                {
                    officialOk = false;
                    Exception inner = Unwrap(e);

                    Debug.LogError(Tag + "⚠ 官方收尾中途抛出（这就是黑屏的最后一环）：" +
                                   inner.GetType().Name + " : " + inner.Message);
                }
            }

            Debug.Log(Tag + "官方收尾结束，完整走完=" + officialOk);

            FinishStartup(officialOk);
        }

        /// <summary>
        /// 官方收尾炸了 → 补齐它没走到的步骤，并保证撤掉黑屏。
        /// 每一步都单独 try/catch，谁炸的一眼能看出来。
        /// </summary>
        private static void FinishStartup(bool officialOk)
        {
            if (finishStartupDone)
            {
                return;
            }

            try
            {
                Game game = Object.FindObjectOfType<Game>();

                if (game == null)
                {
                    Debug.LogError(Tag + "兜底失败：场景里找不到 Game 组件");
                    return;
                }

                LoaderScreen loader = Object.FindObjectOfType<LoaderScreen>();

                if (loader == null && officialOk)
                {
                    Debug.Log(Tag + "官方收尾成功且 LoaderScreen 已进入淡出/销毁，无需兜底");
                    return;
                }

                if (officialOk)
                {
                    // Hide() 是最后一句，如果它跑到了这里说明只剩 DOTween 淡出，交给看门狗盯
                    Debug.Log(Tag + "官方收尾成功，LoaderScreen 仍在淡出中，交给看门狗");
                    return;
                }

                finishStartupDone = true;

                Debug.LogWarning(Tag + "===== 开始兜底收尾 =====");

                LogSuspects();

                // ---- 按 StartApplication 的顺序，把后续步骤逐条补跑 ----
                RunStep("IAPs.Initialize", () => IAPs.Initialize());
                RunStep("Notification.Init", () => Notification.Init());
                RunStep("GameAnalytics.Initialize", () => GameAnalytics.Initialize());
                RunStep("Sessions.IncrementSession", () => Sessions.IncrementSession());
                RunStep("SocialController.Initialize", () => SocialController.Initialize());
                RunStep("AudioManager.Initialize", () =>
                {
                    // 用 InstanceIfExist：绝不触发 SingleBehaviour 的自动创建（那会造出一个没接 Mixer 的空音频管理器）
                    AudioManager audio = AudioManager.InstanceIfExist;

                    if (audio == null)
                    {
                        throw new MissingReferenceException("AudioManager 实例不存在");
                    }

                    audio.Initialize();
                });
                RunStep("CloudProgress.Initialize", () => CloudProgress.Initialize());

                // ---- StartGame：只有竞技场还没建出来才需要补 ----
                bool arenaCreated = false;

                try
                {
                    FieldInfo arenaField = typeof(Game).GetField(
                        "sceneArena", BindingFlags.NonPublic | BindingFlags.Instance);

                    arenaCreated = arenaField != null && arenaField.GetValue(game) != null;
                }
                catch (Exception e)
                {
                    Debug.LogWarning(Tag + "读取 Game.sceneArena 失败：" + e.Message);
                }

                if (arenaCreated)
                {
                    Debug.Log(Tag + "sceneArena 已创建，说明 StartGame 已执行过，跳过");
                    LogArenaState();
                }
                else
                {
                    RunStep("Game.StartGame", () =>
                    {
                        MethodInfo m = typeof(Game).GetMethod(
                            "StartGame", BindingFlags.NonPublic | BindingFlags.Instance);

                        if (m == null)
                        {
                            throw new MissingMethodException("Game.StartGame");
                        }

                        m.Invoke(game, null);
                    });
                }

                // ---- 最后一步：撤黑屏，这条无论如何都要执行 ----
                RunStep("LoaderScreen.Hide", () =>
                {
                    LoaderScreen ls = Object.FindObjectOfType<LoaderScreen>();

                    if (ls == null)
                    {
                        Debug.Log(Tag + "LoaderScreen 已不存在，无需 Hide");
                        return;
                    }

                    ls.Hide();
                });

                Debug.Log(Tag + "===== 兜底收尾完成 =====");
            }
            catch (Exception e)
            {
                Debug.LogError(Tag + "兜底收尾整体失败：" + e);
            }
        }

        /// <summary>
        /// 探针：竞技场到底有没有真的搭起来。
        /// 背景是 Arena.backs 里的实例，皮纳塔是 Arena.pinata ——
        /// 这两个为 null 就是「黑屏只剩主角」的直接原因。
        /// </summary>
        private static void LogArenaState()
        {
            try
            {
                SceneArena sceneArena = Object.FindObjectOfType<SceneArena>();

                if (sceneArena == null)
                {
                    Debug.Log(Tag + "竞技场探针：场景里没有 SceneArena");
                    return;
                }

                const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;

                FieldInfo arenaField = typeof(SceneArena).GetField("arena", F);
                Arena arena = arenaField == null ? null : arenaField.GetValue(sceneArena) as Arena;

                if (arena == null)
                {
                    Debug.LogWarning(Tag + "竞技场探针：SceneArena.arena 为空（Arena 组件没取到）");
                    return;
                }

                FieldInfo pinataField = typeof(Arena).GetField("pinata", F);
                object pinata = pinataField == null ? null : pinataField.GetValue(arena);

                FieldInfo backsField = typeof(Arena).GetField("backs", F);
                int backsCount = -1;

                if (backsField != null)
                {
                    System.Collections.IDictionary backs =
                        backsField.GetValue(arena) as System.Collections.IDictionary;

                    if (backs != null)
                    {
                        backsCount = backs.Count;
                    }
                }

                Debug.Log(Tag + "竞技场探针：Arena=ok 皮纳塔=" + (pinata == null ? "null" : "ok") +
                          " 背景数量=" + backsCount +
                          "（背景=0 说明 AssetLink 仍然加载不到资源）");
            }
            catch (Exception e)
            {
                Debug.LogWarning(Tag + "竞技场探针失败：" + Unwrap(e).Message);
            }
        }

        private static void RunStep(string name, Action action)
        {
            try
            {
                action();
                Debug.Log(Tag + "  ✔ " + name);
            }
            catch (Exception e)
            {
                Exception inner = Unwrap(e);

                Debug.LogError(Tag + "  ✘ " + name + " 抛出：" +
                               inner.GetType().Name + " : " + inner.Message);
            }
        }

        /// <summary>
        /// 把关键单例的空值状态一次性打出来，方便下一轮直接定位。
        /// </summary>
        private static void LogSuspects()
        {
            try
            {
                var sb = new System.Text.StringBuilder();

                sb.Append("AudioManager=").Append(AudioManager.InstanceIfExist == null ? "null" : "ok");
                sb.Append(" TutorialManager=").Append(TutorialManager.InstanceIfExist == null ? "null" : "ok");
                sb.Append(" Scheduler=").Append(Modules.General.Scheduler.InstanceIfExist == null ? "null" : "ok");
                sb.Append(" AnalyticsManager=").Append(Modules.General.Services.AnalyticsManager == null ? "null" : "ok");
                sb.Append(" AnalyticsProcessor=").Append(Modules.General.Services.AnalyticsProcessor == null ? "null" : "ok");
                sb.Append(" StoreManager=").Append(IAPs.StoreManager == null ? "null" : "ok");
                sb.Append(" NotificationManager=").Append(Modules.General.Services.NotificationManager == null ? "null" : "ok");
                sb.Append(" AdvertisingManager=").Append(Modules.General.Services.AdvertisingManager == null ? "null" : "ok");

                Debug.Log(Tag + "关键单例：" + sb);
            }
            catch (Exception e)
            {
                Debug.LogWarning(Tag + "探测关键单例失败：" + Unwrap(e).Message);
            }
        }

        // ------------------------------------------------------------------
        // ② 清空分析服务数组（v7 已验证有效，保留）
        // ------------------------------------------------------------------
        private static void NeutralizeAnalyticsSettings()
        {
            try
            {
                IAnalyticsManagerSettings raw = Modules.General.Services.GetService<IAnalyticsManagerSettings>();
                AnalyticsManagerSettings settings = raw as AnalyticsManagerSettings;

                if (settings == null)
                {
                    Debug.LogWarning(Tag + "取不到 AnalyticsManagerSettings（拿到 " +
                                     (raw == null ? "null" : raw.GetType().Name) + "），改走反射按事件兜底");
                    return;
                }

                int before = settings.Services == null ? 0 : settings.Services.Length;
                settings.Services = new IAnalyticsService[0];
                settingsNeutralized = true;

                Debug.Log(Tag + "已把分析服务数组清空（原有 " + before + " 个：" +
                          "WebGL 下 AppsFlyer SDK 没有该平台分支、且 IsAsyncInitializationEnabled=true 会永久挂起）" +
                          " → AnalyticsProcessor 将同步完成");
            }
            catch (Exception e)
            {
                Debug.LogWarning(Tag + "清空分析服务数组失败：" + e.GetType().Name + " : " + e.Message);
            }
        }

        // ------------------------------------------------------------------
        // 组件生命周期 / 看门狗（v7 逻辑保留，作为最后保险）
        // ------------------------------------------------------------------
        private void Start()
        {
            bootTime = Time.realtimeSinceStartup;
            lastTickTime = bootTime;
            lastChangeTime = 0f;

            Debug.Log(Tag + "看门狗启动 接管完成回调=" + completeWrapped +
                      " 蹲点=" + hookInstalled + " 服务已清空=" + settingsNeutralized);

            ResolveReflection();
            LogQueueState("首帧");
        }

        private void OnDestroy()
        {
            Debug.Log(Tag + "看门狗被销毁（t=" + Elapsed().ToString("0.0") +
                      "s）—— 正常收尾时这属于进入游戏后的现象");
        }

        private void OnApplicationPause(bool paused)
        {
            Debug.Log(Tag + "OnApplicationPause=" + paused + " t=" + Elapsed().ToString("0.0") + "s");
        }

        private float Elapsed()
        {
            return Time.realtimeSinceStartup - bootTime;
        }

        private void Update()
        {
            float now = Time.realtimeSinceStartup;

            if (now - lastTickTime < TickInterval)
            {
                return;
            }

            lastTickTime = now;

            try
            {
                float t = Elapsed();

                PollQueue(t);
                EscalateRescue(t);
                CheckStarted();
            }
            catch (Exception e)
            {
                Debug.LogError(Tag + "Update 异常：" + e);
            }
        }

        private void ResolveReflection()
        {
            try
            {
                Type iqType = typeof(InitializationQueue);

                queueField = iqType.GetField("queue", BindingFlags.NonPublic | BindingFlags.Instance);
                onCompleteField = iqType.GetField("onComplete", BindingFlags.NonPublic | BindingFlags.Instance);
                registerServiceMethod = iqType.GetMethod("RegisterService",
                    BindingFlags.NonPublic | BindingFlags.Instance);

                Type itemType = iqType.GetNestedType("InitializableService", BindingFlags.NonPublic);
                if (itemType != null)
                {
                    const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
                    itemServiceTypeField = itemType.GetField("serviceType", F);
                }

                onInitializedField = typeof(ServicesInitializer).GetField(
                    "OnInitialized", BindingFlags.NonPublic | BindingFlags.Instance);

                beforeInitMethod = typeof(ServicesInitializer).GetMethod(
                    "BeforeInitializationCallback", BindingFlags.NonPublic | BindingFlags.Instance);
                afterInitMethod = typeof(ServicesInitializer).GetMethod(
                    "AfterInitializationCallback", BindingFlags.NonPublic | BindingFlags.Instance);

                reflectOk = queueField != null && itemServiceTypeField != null;

                Debug.Log(Tag + "反射就绪：queue=" + (queueField != null) +
                          " onComplete=" + (onCompleteField != null) +
                          " RegisterService=" + (registerServiceMethod != null) +
                          " OnInitialized事件=" + (onInitializedField != null) +
                          " Before/After回调=" + (beforeInitMethod != null) + "/" + (afterInitMethod != null));
            }
            catch (Exception e)
            {
                reflectOk = false;
                Debug.LogError(Tag + "解析反射成员失败：" + e);
            }
        }

        private void PollQueue(float t)
        {
            IList pending = ReadQueue();
            int count = pending == null ? -1 : pending.Count;
            string signature = pending == null ? "<不可读>" : BuildSignature(pending);

            bool changed = count != lastCount || signature != lastSignature;

            if (changed)
            {
                lastCount = count;
                lastSignature = signature;
                lastChangeTime = t;
            }

            if (changed || t < VerboseUntil)
            {
                Debug.Log(Tag + "[t=" + t.ToString("0.0") + "s f=" + Time.frameCount +
                          " 队列=" + count + "] " + signature +
                          "（已接管=" + completeWrapped + " 已清空服务=" + settingsNeutralized + "）");
            }

            if (count == 0)
            {
                if (emptyTime < 0f)
                {
                    emptyTime = t;
                    Debug.Log(Tag + "队列已清空 t=" + t.ToString("0.0") + "s，转入 LoaderScreen 观察");
                }

                WatchAndRescue(t, emptyTime);
                return;
            }

            if (count < 0)
            {
                if (t >= HardDeadline && !rescueDone)
                {
                    Rescue(t, "队列不可读且已到时限");
                }

                return;
            }

            float stalledFor = t - lastChangeTime;

            if (!analyticsKicked && stalledFor >= StallThreshold)
            {
                analyticsKicked = true;
                kickTime = t;

                Debug.LogWarning(Tag + "===== 队列已静止 " + stalledFor.ToString("0.0") +
                                 "s，反射按一次 AnalyticsProcessor.OnInitialized =====");

                bool ok = KickAnalyticsProcessor();

                Debug.Log(ok
                    ? Tag + "已按下 OnInitialized(Success)，等官方逻辑自己收尾"
                    : Tag + "按不动，准备接管队列");

                return;
            }

            if (analyticsKicked && !pumpDone && t - kickTime >= KickWait && stalledFor >= StallThreshold)
            {
                pumpDone = true;
                pumpTime = t;

                Debug.LogWarning(Tag + "===== 事件没让队列动起来，接管队列 =====");
                PumpQueue();
                return;
            }

            if (pumpDone && !forceDone && t - pumpTime >= ForceWait && stalledFor >= StallThreshold)
            {
                forceDone = true;
                forceTime = t;

                Debug.LogWarning(Tag + "===== 接管队列无效，退回老兜底：直接执行 onComplete =====");
                ForceComplete();
                return;
            }

            float anchor = forceDone ? forceTime : (pumpDone ? pumpTime : (analyticsKicked ? kickTime : -1f));
            WatchAndRescue(t, anchor);
        }

        private void WatchAndRescue(float t, float anchor)
        {
            if (anchor < 0f)
            {
                return;
            }

            if (postChecks < 3 && t - anchor >= (postChecks + 1) * 0.8f)
            {
                postChecks++;
                ReportLoaderState(t, "收尾后第 " + postChecks + " 次");
            }

            if (rescueDone || !LoaderStillThere())
            {
                return;
            }

            if (t - anchor >= RescueAfter)
            {
                Rescue(t, "收尾后 " + RescueAfter.ToString("0.0") + "s LoaderScreen 仍在");
                return;
            }

            if (t >= HardDeadline)
            {
                Rescue(t, "已达绝对兜底时间 " + HardDeadline.ToString("0.0") + "s");
            }
        }

        private void EscalateRescue(float t)
        {
            if (!rescueDone || hardHid)
            {
                return;
            }

            if (rescueTime < 0f || t - rescueTime < 1.0f)
            {
                return;
            }

            if (!LoaderStillThere())
            {
                return;
            }

            hardHid = true;

            Debug.LogWarning(Tag + "抢救升级：Hide() 后 1 秒 LoaderScreen 仍在，直接关闭它的 GameObject");

            try
            {
                LoaderScreen loader = Object.FindObjectOfType<LoaderScreen>();

                if (loader == null)
                {
                    return;
                }

                Delegate handlers = typeof(LoaderScreen)
                    .GetField("OnLoaderHide", BindingFlags.NonPublic | BindingFlags.Instance)?
                    .GetValue(loader) as Delegate;

                loader.gameObject.SetActive(false);

                if (handlers != null)
                {
                    foreach (Delegate single in handlers.GetInvocationList())
                    {
                        try
                        {
                            single.Method.Invoke(single.Target, null);
                        }
                        catch (Exception e)
                        {
                            Debug.LogWarning(Tag + "广播 OnLoaderHide 时抛出：" + e.Message);
                        }
                    }
                }

                Debug.Log(Tag + "已强制关闭 LoaderScreen 并通知 OnLoaderHide");
            }
            catch (Exception e)
            {
                Debug.LogError(Tag + "强制关闭 LoaderScreen 失败：" + e);
            }
        }

        private bool LoaderStillThere()
        {
            try
            {
                return Object.FindObjectOfType<LoaderScreen>() != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private IList ReadQueue()
        {
            if (!reflectOk || queueField == null)
            {
                return null;
            }

            try
            {
                return queueField.GetValue(InitializationQueue.Instance) as IList;
            }
            catch (Exception e)
            {
                Debug.LogError(Tag + "读取队列失败：" + e.Message);
                reflectOk = false;
                return null;
            }
        }

        private string BuildSignature(IList pending)
        {
            var sb = new System.Text.StringBuilder();

            for (int i = 0; i < pending.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }

                Type type = itemServiceTypeField.GetValue(pending[i]) as Type;
                sb.Append(type != null ? type.Name : "<未知>");
            }

            return sb.ToString();
        }

        private bool KickAnalyticsProcessor()
        {
            if (onInitializedField == null)
            {
                Debug.LogWarning(Tag + "OnInitialized 事件字段没解析到");
                return false;
            }

            object processor = analyticsInstance;

            if (processor == null)
            {
                try
                {
                    processor = Modules.General.Services.GetService<IAnalyticsProcessor>();
                }
                catch (Exception e)
                {
                    Debug.LogWarning(Tag + "从容器取 IAnalyticsProcessor 失败：" + e.Message);
                }
            }

            if (processor == null)
            {
                Debug.LogWarning(Tag + "拿不到 AnalyticsProcessor 实例（既没蹲到、容器里也没有）");
                return false;
            }

            try
            {
                Delegate handlers = onInitializedField.GetValue(processor) as Delegate;

                if (handlers == null)
                {
                    Debug.LogWarning(Tag + "OnInitialized 上没有订阅者（可能它其实已经完成过了）");
                    return false;
                }

                object statusSuccess = BuildSuccessStatus(handlers);

                Debug.Log(Tag + "OnInitialized 订阅者=" + handlers.GetInvocationList().Length +
                          "，状态=" + (statusSuccess == null ? "null" : statusSuccess.ToString()));

                InvokeIfExists(beforeInitMethod, processor, statusSuccess);

                foreach (Delegate single in handlers.GetInvocationList())
                {
                    try
                    {
                        single.Method.Invoke(single.Target,
                            statusSuccess == null ? null : new[] { statusSuccess });
                    }
                    catch (Exception e)
                    {
                        Exception inner = Unwrap(e);
                        Debug.LogError(Tag + "触发 OnInitialized 时抛出：" +
                                       inner.GetType().Name + " : " + inner.Message);
                    }
                }

                InvokeIfExists(afterInitMethod, processor, statusSuccess);

                return true;
            }
            catch (Exception e)
            {
                Debug.LogError(Tag + "按事件失败：" + e);
                return false;
            }
        }

        private void InvokeIfExists(MethodInfo method, object target, object status)
        {
            if (method == null)
            {
                return;
            }

            try
            {
                method.Invoke(target, status == null ? null : new[] { status });
            }
            catch (Exception e)
            {
                Debug.LogWarning(Tag + method.Name + " 抛出（不致命）：" + Unwrap(e).Message);
            }
        }

        private object BuildSuccessStatus(Delegate handlers)
        {
            try
            {
                Type[] args = handlers.GetType().GetGenericArguments();

                if (args == null || args.Length == 0)
                {
                    return null;
                }

                Type enumType = args[0];

                if (!enumType.IsEnum)
                {
                    return null;
                }

                if (Enum.IsDefined(enumType, "Success"))
                {
                    return Enum.Parse(enumType, "Success");
                }

                Array values = Enum.GetValues(enumType);
                return values.Length > 0 ? values.GetValue(0) : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning(Tag + "解析初始化状态枚举失败：" + e.Message);
                return null;
            }
        }

        private void PumpQueue()
        {
            if (registerServiceMethod == null)
            {
                Debug.LogWarning(Tag + "RegisterService 没解析到，跳过接管");
                return;
            }

            InitializationQueue iq = InitializationQueue.Instance;

            for (int guard = 0; guard < 8; guard++)
            {
                IList before = ReadQueue();

                if (before == null || before.Count == 0)
                {
                    Debug.Log(Tag + "接管：队列已空");
                    return;
                }

                int beforeCount = before.Count;
                string beforeSig = BuildSignature(before);

                Debug.Log(Tag + "接管：调 RegisterService()，当前队列 " + beforeCount + "：" + beforeSig);

                try
                {
                    registerServiceMethod.Invoke(iq, null);
                }
                catch (Exception e)
                {
                    Exception inner = Unwrap(e);
                    Debug.LogError(Tag + "RegisterService 抛出（可能才是真凶）：" +
                                   inner.GetType().Name + " : " + inner.Message + "\n" + inner.StackTrace);
                    return;
                }

                IList after = ReadQueue();

                if (after == null || after.Count == 0)
                {
                    Debug.Log(Tag + "接管成功：队列已空");
                    return;
                }

                if (after.Count == beforeCount)
                {
                    Debug.LogWarning(Tag + "接管停滞：队列仍为 " + after.Count + "：" +
                                     BuildSignature(after) + "（该服务不支持同步完成）");
                    return;
                }
            }
        }

        private void ForceComplete()
        {
            InitializationQueue iq = InitializationQueue.Instance;

            try
            {
                if (onCompleteField == null)
                {
                    Debug.LogWarning(Tag + "onComplete 字段没解析到");
                    Rescue(Elapsed(), "onComplete 字段不可用");
                    return;
                }

                Action callback = onCompleteField.GetValue(iq) as Action;

                Debug.Log(Tag + "队列完成回调 = " + DescribeDelegate(callback));

                if (callback == null)
                {
                    Rescue(Elapsed(), "完成回调为空");
                    return;
                }

                try
                {
                    callback();
                    Debug.Log(Tag + "===== 老兜底回调执行完毕 =====");
                }
                catch (Exception e)
                {
                    Exception inner = Unwrap(e);
                    Debug.LogError(Tag + "老兜底回调抛出（这就是真凶，注意看类型）：" +
                                   inner.GetType().Name + " : " + inner.Message);
                }

                try
                {
                    iq.SetOnComplete(NoopCallback);
                }
                catch (Exception)
                {
                    // 忽略
                }

                ReportLoaderState(Elapsed(), "老兜底后");
            }
            catch (Exception e)
            {
                Debug.LogError(Tag + "老兜底整体失败：" + e);
            }
        }

        private static void NoopCallback()
        {
        }

        private void Rescue(float t, string reason)
        {
            if (rescueDone)
            {
                return;
            }

            rescueDone = true;
            rescueTime = t;

            if (!LoaderStillThere())
            {
                Debug.Log(Tag + "LoaderScreen 已消失，不需要抢救（" + reason + "）");
                return;
            }

            Debug.LogWarning(Tag + "===== 最小抢救 =====" + reason + "（t=" + t.ToString("0.0") + "s）");

            try
            {
                InitializationQueue.Instance.SetOnComplete(NoopCallback);
            }
            catch (Exception e)
            {
                Debug.LogWarning(Tag + "替换队列回调失败（忽略）：" + e.Message);
            }

            FinishStartup(false);

            ReportLoaderState(t, "抢救后");
        }

        private void ReportLoaderState(float t, string tag)
        {
            bool exists;

            try
            {
                exists = Object.FindObjectOfType<LoaderScreen>() != null;
            }
            catch (Exception)
            {
                return;
            }

            Debug.Log(Tag + tag + "：LoaderScreen 存在=" + exists + "（t=" + t.ToString("0.0") + "s）");
        }

        private void CheckStarted()
        {
            if (reportedStarted)
            {
                return;
            }

            try
            {
                if (Object.FindObjectOfType<LoaderScreen>() == null)
                {
                    reportedStarted = true;
                    Debug.Log(Tag + "✅✅✅ 已检测到 LoaderScreen 消失 —— 黑屏解除，游戏主流程已启动");
                    LogArenaState();
                }
            }
            catch (Exception)
            {
                // 忽略：探针失败不影响主流程
            }
        }

        private static Exception Unwrap(Exception e)
        {
            if (e is TargetInvocationException tie && tie.InnerException != null)
            {
                return tie.InnerException;
            }

            return e;
        }

        private void LogQueueState(string tag)
        {
            IList pending = ReadQueue();

            if (pending == null)
            {
                Debug.Log(Tag + tag + "：队列状态未知");
                return;
            }

            lastCount = pending.Count;
            lastSignature = BuildSignature(pending);
            lastChangeTime = 0f;

            Debug.Log(Tag + tag + "：队列剩余 " + lastCount + "：" + lastSignature);
        }
    }
}

#endif
