using Modules.General.Abstraction;
using Modules.General.InitializationQueue;
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 抖音小游戏广告管理器（唯一广告出口）。
///
/// 说明：
/// 1. 原版这里继承 AppLovin MAX 广告框架的 AdvertisingManager，
///    而那个基类是纯 C# 类（ServicesInitializer），不是 MonoBehaviour，
///    由初始化队列（InitializationQueueConfiguration）通过反射创建。
/// 2. 移除 MAX 后本类不再继承任何基类，但必须满足初始化队列的两点要求：
///    - 带 [InitQueueService] 特性（否则 GetIQServiceAttribute 会抛 ArgumentException，导致游戏卡在黑屏）；
///    - 保持纯 C# 类（不是 MonoBehaviour），否则 Activator.CreateInstance 无法正常创建。
/// 3. 所有广告请求直接转给 AdManager（内部走 TikTokPlatform，即抖音小游戏 TTSDK）。
///
/// 对外暴露的方法名与事件名保持与旧版本一致，
/// 因此 UILevel / UIPlayerMenu / UIOfferDialog / UISettings / AdvertisingHelper
/// 等调用方的写法不需要改动。
/// </summary>
[InitQueueService(4)]
public class CustomAdvertisingManager
{
    #region Fields

    public static event Action<AdModule> OnFullScreenAdStarted;
    public static event Action<AdModule> OnFullScreenAdFinished;
    public static event Action<bool> OnBannerVisibilityChanged;

    private static CustomAdvertisingManager instance;

    private readonly List<string> lockedReasons = new List<string>();

    private bool isFullScreenAdShowing;
    private bool isBannerShowing;

    #endregion


    #region Properties

    /// <summary>
    /// 全局唯一实例。初始化队列会先创建一份；若在初始化之前被访问，则按需创建。
    /// </summary>
    public static CustomAdvertisingManager Instance
    {
        get
        {
            if (instance == null)
            {
                instance = new CustomAdvertisingManager();
            }

            return instance;
        }
    }

    /// <summary>
    /// 全屏广告（激励视频 / 插屏）是否正在展示。
    /// </summary>
    public bool IsFullScreenAdShowing => isFullScreenAdShowing;

    /// <summary>
    /// Banner 是否正在展示。抖音小游戏目前不提供 Banner，因此恒为 false。
    /// </summary>
    public bool IsBannerShowing => isBannerShowing;

    /// <summary>
    /// 插屏广告是否被业务逻辑锁住（例如设置面板、订阅弹窗打开期间）。
    /// </summary>
    public bool IsInterstitialLocked
    {
        get
        {
            for (int i = 0; i < lockedReasons.Count; i++)
            {
                if (!string.IsNullOrEmpty(lockedReasons[i]))
                {
                    return true;
                }
            }

            return false;
        }
    }

    #endregion


    #region Public methods

    /// <summary>
    /// 播放激励视频。
    /// </summary>
    /// <param name="callback">true = 完整看完，false = 未看完/失败</param>
    /// <param name="placement">广告位名称，仅用于日志区分</param>
    public void ShowVideo(Action<bool> callback = null, string placement = AdPlacementType.DefaultPlacement)
    {
        AdManager adManager = AdManager.Instance;

        if (adManager == null)
        {
            Debug.LogError("[广告] 场景里找不到 AdManager，无法播放激励视频");
            callback?.Invoke(false);
            return;
        }

        if (isFullScreenAdShowing)
        {
            Debug.LogWarning("[广告] 已有全屏广告正在展示，本次激励视频请求被忽略");
            callback?.Invoke(false);
            return;
        }

        isFullScreenAdShowing = true;
        OnFullScreenAdStarted?.Invoke(AdModule.RewardedVideo);

        Debug.Log($"[广告] 请求激励视频，广告位={placement}");

        adManager.ShowRewardedVideoAd(
            () =>
            {
                FinishFullScreenAd(AdModule.RewardedVideo);
                callback?.Invoke(true);
            },
            (error) =>
            {
                FinishFullScreenAd(AdModule.RewardedVideo);
                Debug.LogWarning($"[广告] 激励视频播放失败：{error}");
                callback?.Invoke(false);
            });
    }


    /// <summary>
    /// 播放插屏广告。插屏失败不做弹窗提示，只记录日志。
    /// </summary>
    public void ShowInterstitial(string placement, Action callback = null)
    {
        AdManager adManager = AdManager.Instance;

        if (adManager == null)
        {
            Debug.LogError("[广告] 场景里找不到 AdManager，无法播放插屏");
            callback?.Invoke();
            return;
        }

        if (IsInterstitialLocked)
        {
            Debug.Log("[广告] 插屏当前被业务锁定，跳过本次展示");
            callback?.Invoke();
            return;
        }

        if (isFullScreenAdShowing)
        {
            Debug.Log("[广告] 已有全屏广告正在展示，跳过本次插屏");
            callback?.Invoke();
            return;
        }

        isFullScreenAdShowing = true;
        OnFullScreenAdStarted?.Invoke(AdModule.Interstitial);

        Debug.Log($"[广告] 请求插屏，广告位={placement}");

        // 抖音插屏没有可靠的“关闭”回调，这里在请求后立即视为展示结束，
        // 避免 IsFullScreenAdShowing 一直卡在 true 导致后续广告全部被拦截。
        adManager.ShowInterstitialAd();
        FinishFullScreenAd(AdModule.Interstitial);
        callback?.Invoke();
    }


    /// <summary>
    /// 抖音小游戏不支持 Banner 广告，这里保持空实现，只同步状态事件。
    /// </summary>
    public void ShowBanner()
    {
        Debug.Log("[广告] 抖音小游戏不支持 Banner，已忽略 ShowBanner");
        SetBannerShowing(false);
    }


    /// <summary>
    /// 同上，抖音小游戏没有 Banner，直接忽略。
    /// </summary>
    public void HideBanner()
    {
        SetBannerShowing(false);
    }


    /// <summary>
    /// 锁定插屏广告（例如订阅弹窗打开时）。
    /// </summary>
    public void LockAd(AdModule adModule, string reason)
    {
        if (adModule != AdModule.Interstitial)
        {
            return;
        }

        if (!lockedReasons.Contains(reason))
        {
            lockedReasons.Add(reason);
        }

        Debug.Log($"[广告] 插屏已锁定，原因：{reason}");
    }


    /// <summary>
    /// 解除插屏广告锁定。
    /// </summary>
    public void UnlockAd(AdModule adModule, string reason)
    {
        if (adModule != AdModule.Interstitial)
        {
            return;
        }

        lockedReasons.Remove(reason);
        Debug.Log($"[广告] 插屏已解锁，原因：{reason}");
    }


    /// <summary>
    /// 旧框架里的“长时间无操作后自动插屏”计时器。
    /// 抖音小游戏对广告展示频率校验较严，这里保留接口但不再自动触发，
    /// 避免被平台判定为干扰性广告。
    /// </summary>
    public void CreateInactivityTimer(Func<bool> checkCondition = null)
    {
        Debug.Log("[广告] 自动触发插屏已停用（抖音平台策略），保留接口以兼容旧调用");
    }

    #endregion


    #region Private methods

    private void FinishFullScreenAd(AdModule adModule)
    {
        isFullScreenAdShowing = false;
        OnFullScreenAdFinished?.Invoke(adModule);
    }


    private void SetBannerShowing(bool isVisible)
    {
        if (isBannerShowing == isVisible)
        {
            return;
        }

        isBannerShowing = isVisible;
        OnBannerVisibilityChanged?.Invoke(isVisible);
    }

    #endregion
}
