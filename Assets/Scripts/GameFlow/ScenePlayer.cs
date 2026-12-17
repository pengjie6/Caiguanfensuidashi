using Modules.InAppPurchase;
using System;
using UnityEngine;


namespace PinataMasters
{
    public class ScenePlayer : MonoBehaviour
    {

        #region Unity lifecycle

        private void Awake()
        {
            UIPlayerMenu.OnSubscriptionClick += OnSubscriptionClick;
            UIPlayerMenu.OnMiniBankClick += ShowMiniBank;
            ViewGun.OnNeedShowMiniBank += ShowMiniBank;
            ViewSkin.OnNeedShowMiniBank += ShowMiniBank;
            OfflinerewardPanel.OnNeedShowMiniBank += ShowMiniBank;
            BonusCoinsPanel.OnNeedShowMiniBank += ShowMiniBank;
            SpeedPanel.OnNeedShowMiniBank += ShowMiniBank;
        }


        private void OnDestroy()
        {
            UIPlayerMenu.OnSubscriptionClick -= OnSubscriptionClick;

            UIPlayerMenu.OnMiniBankClick -= ShowMiniBank;
            ViewGun.OnNeedShowMiniBank -= ShowMiniBank;
            ViewSkin.OnNeedShowMiniBank -= ShowMiniBank;
            OfflinerewardPanel.OnNeedShowMiniBank -= ShowMiniBank;
            BonusCoinsPanel.OnNeedShowMiniBank -= ShowMiniBank;
            SpeedPanel.OnNeedShowMiniBank -= ShowMiniBank;
        }

        #endregion



        #region Public methods

        public void Show(Action OnHidedCallback)
        {
            UIPlayerMenu.Prefab.Instance.Show((_) => OnHidedCallback(), OnMenuShowed);
        }

        #endregion



        #region  Event handlers

        private void OnMenuShowed()
        {
            if (TutorialManager.Instance.IsPrestigeTutorialCanStart)
            {
                return;
            }

            // 评分弹窗（RateUs）与社交推广弹窗（UISocialPopUp，点击会跳到 Instagram/Facebook 等外部平台）
            // 已按需求全部移除：主菜单弹出时不再触发任何弹窗，也不会跳转抖音以外的任何平台。
        }


        private void OnSubscriptionClick()
        {
            // 订阅弹窗（DialogSubscriptionSmart）已移除：内购/订阅功能已下线，
            // 点击 Premeium 入口不再弹出订阅界面。
            Debug.Log("[订阅] 订阅弹窗已移除，忽略主菜单的订阅入口点击");
        }


        private void ShowMiniBank(float neededCoins, string placement)
        {
            UIMiniBank.Prefab.Instance.Show(neededCoins, placement);
        }

        #endregion
    }
}
