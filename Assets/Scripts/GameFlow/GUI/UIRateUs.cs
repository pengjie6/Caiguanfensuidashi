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
            // 已按需求移除对外跳转（原先会 Application.OpenURL 到 Google Play / App Store 商店页）：
            // 点击评分只关闭弹窗，不离开抖音环境。
            Debug.Log("[评分] 外部商店跳转已移除，仅关闭弹窗");
            Hide();
        }


        private void Close()
        {
            Hide();
        }

        #endregion
    }
}
