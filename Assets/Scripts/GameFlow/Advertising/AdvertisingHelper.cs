using Modules.Analytics;
using System;
using UnityEngine;


namespace PinataMasters
{
    public static class AdvertisingHelper
    {
        #region Fields
        
        private static CustomAdvertisingManager cachedAdvertisingManager = null;

        #endregion



        #region Properties

        static CustomAdvertisingManager CachedAdvertisingManager
        {
            get
            {
                if (cachedAdvertisingManager == null)
                {
                    cachedAdvertisingManager = CustomAdvertisingManager.Instance;
                }

                return cachedAdvertisingManager;
            }
        }
        
        #endregion



        #region Methods
        
        public static void ShowVideo(Action<bool> callback, string placement, string reward = null)
        {
            // 所有激励视频入口（结算翻倍、金币银行、广告礼包、离线奖励等）
            // 统一先进 AdConfirm 确认面板：玩家在面板里点确认后才会拉起抖音激励视频，
            // 看完广告 callback(true) 发货；中途关闭或播放失败 callback(false) 不发货。
            Debug.Log($"[广告] 激励视频入口，先进 AdConfirm 确认面板，placement={placement}, reward={reward}");

            AdConfirm.Show((bool result) =>
            {
                callback?.Invoke(result);
            });
        }


        public static void ShowInterstitial(string placement, Action callback = null)
        {
            CachedAdvertisingManager.ShowInterstitial(placement, callback);
        }


        public static void ShowBanner()
        {
            CachedAdvertisingManager.ShowBanner();
        }


        public static void HideBanner()
        {
            if (CachedAdvertisingManager != null)
            {
                CachedAdvertisingManager.HideBanner();
            }
        }

        #endregion
    }
}
