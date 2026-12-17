using Modules.General.HelperClasses;
using System;
using UnityEngine;


namespace PinataMasters
{
    public static class RateUs
    {
        #region Variables

        private const string WAS_RATED = "was_rated";

        private const uint levelSpanForShowing = 5;

        private static bool allowShowing;

        private const string LAST_DATE_SHOWED = "last_showed_rate_date";
        private const string WAS_FIRST_POPUP_SHOWED = "was_first_rate_popup_showed";

        #endregion



        #region Properties

        // 已按需求移除所有外部商店链接（Google Play / App Store），不再保留任何外跳地址
        public static string RateUsURL { get { return string.Empty; } }


        public static bool WasRated
        {
            get
            {
                return CustomPlayerPrefs.GetBool(WAS_RATED, false);
            }
            private set
            {
                CustomPlayerPrefs.SetBool(WAS_RATED, value);
            }
        }


        private static DateTime LastDateShow
        {
            get
            {
                return CustomPlayerPrefs.GetDateTime(LAST_DATE_SHOWED, DateTime.Now.AddDays(-1f));
            }

            set
            {
                CustomPlayerPrefs.SetDateTime(LAST_DATE_SHOWED, value);
            }
        }

        private static bool WasFirstPopUpShowed
        {
            get
            {
                return CustomPlayerPrefs.GetBool(WAS_FIRST_POPUP_SHOWED);
            }

            set
            {
                CustomPlayerPrefs.SetBool(WAS_FIRST_POPUP_SHOWED, value);
            }
        }

        #endregion



        #region Public methods

        public static void ShowNativeOrPinataPopUp()
        {
            // 评分弹窗（含 iOS 原生评分弹窗与 UIRateUs）已按需求全部移除：任何入口都不再展示
            UnityEngine.Debug.Log("[评分] 弹窗已移除，忽略 ShowNativeOrPinataPopUp");
        }


        public static void ShowNativePopUp()
        {
            // 评分弹窗已按需求全部移除：任何入口都不再展示
            UnityEngine.Debug.Log("[评分] 弹窗已移除，忽略 ShowNativePopUp");
        }


        public static void AllowToShow()
        {
            allowShowing = true;
        }


        public static bool CanShowFirstPopUp(uint level)
        {
            // 评分弹窗已按需求永久关闭，任何情况下不再自动弹出
            return false;
        }


        public static bool CanShowFollowingPopUp(uint level)
        {
            // 评分弹窗已按需求永久关闭，任何情况下不再自动弹出
            return false;
        }


        public static void SetAsRated()
        {
            WasRated = true;
        }


        public static void SetAsShowed()
        {
            LastDateShow = DateTime.Now;
            WasFirstPopUpShowed = true;
        }

        #endregion
    }
}
