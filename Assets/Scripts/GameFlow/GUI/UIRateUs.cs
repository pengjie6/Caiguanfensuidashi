using System;
using UnityEngine;
using UnityEngine.UI;


namespace PinataMasters
{
    public class UIRateUs : UITweensUnit<UnitResult>
    {
        #region Variables

        public static readonly ResourceGameObject<UIRateUs> Prefab = new ResourceGameObject<UIRateUs>("Game/GUI/DialogRateUs");

        [SerializeField]
        private TweenImageColor tweenColor = null;

        [Header("Content")]
        [SerializeField]
        private Button buttonRate = null;
        [SerializeField]
        private Button buttonClose = null;

        #endregion



        #region Unity lifecycle

        protected override void Awake()
        {
            base.Awake();

            buttonRate.onClick.AddListener(Rate);
            buttonClose.onClick.AddListener(Close);
        }

        #endregion



        #region Public methods

        public override void Show(Action<UnitResult> onHided = null, Action onShowed = null)
        {
            base.Show(onHided, onShowed);
            tweenColor.Duration = durationShow;
            tweenColor.Play();

            RateUs.SetAsShowed();
        }


        public override void Hide(UnitResult result = null)
        {
            base.Hide(result);

            tweenColor.Duration = durationHide;
            tweenColor.Play(forward: false);
        }

        #endregion



        #region Private methods

        private void Rate()
        {
            // 评分跳转已移除：不再打开应用商店/任何外部链接。
            // 评分弹窗本身也已永久关闭（RateUs.CanShowFirstPopUp 恒为 false），
            // 这里只做关闭处理，保证任何情况下都不会跳出平台。
            RateUs.SetAsRated();
            Hide();
        }


        private void Close()
        {
            Hide();
        }

        #endregion
    }
}
