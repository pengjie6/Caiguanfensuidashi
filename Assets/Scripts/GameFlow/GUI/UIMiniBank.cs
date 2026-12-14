using System;
using UnityEngine;
using UnityEngine.UI;
using Modules.Legacy.Tweens;


namespace PinataMasters
{
    // 变更说明（原版备份：.workbuddy/backup/2026-12-14/UIMiniBank.cs.bak）：
    // 1. 四个格子全部改为"看广告领金币"，移除了内购（IAP）逻辑；
    // 2. 第 1 格常驻可用，奖励沿用原 GetVideoRewardCoins() 公式；
    // 3. 第 2~4 格随进度解锁：下一把武器价格达到门槛才解锁，
    //    奖励 = 下一把武器价格 × 系数，随关卡难度自动变大；
    // 4. 后三个格子缺视频图标，运行时从第 1 格克隆，prefab 无需改动。
    public class UIMiniBank : UIUnit<UnitResult>
    {
        [Serializable]
        private class Slot
        {
            public Text coins = null;
            public TextLocalizator freeCoins = null;
            public Text price = null;
            public Button buttonBuy = null;
            public Image videoImage = null;
        }

        #region Variables

        private const string FREE_KEY = "ui.dialog.free";
        private const string LOCKED_KEY = "ui.dialog.locked";

        public static readonly ResourceGameObject<UIMiniBank> Prefab = new ResourceGameObject<UIMiniBank>("Game/GUI/DialogShop");

        // ─────────────── 解锁时机（明说版） ───────────────
        // 第 1 格：常驻可用。
        // 第 2 格：买下手雷（第 3 把武器）后解锁，此时下一把是乌兹（12,000）。
        // 第 3 格：买下燃烧瓶（第 8 把武器）后解锁，此时下一把是 AK47（248万）。
        // 第 4 格：买下锤子（第 11 把武器）后解锁，此时下一把是回旋镖（1.41亿）。
        // 数值含义：数组里是"需要已买下的武器序号"，-1 表示常驻。
        // 武器价格曲线：1200 / 3200 / 12000 / 27500 / 66800 / 167000 / 828000 /
        //              248万 / 1070万 / 3530万 / 1.41亿 / 4.9亿 / 18.9亿 ...
        private static readonly int[] slotUnlockAfterWeaponBought = { -1, 2, 7, 10 };

        // 解锁后奖励 = 下一把武器价格 × 系数
        private static readonly float[] slotRewardFractions = { 0f, 0.25f, 0.5f, 1.0f };

        private static readonly Color lockedCoinsColor = new Color(1f, 1f, 1f, 0.4f);

        [SerializeField]
        private TweenScale tweenScale = null;
        [SerializeField]
        private TweenImageColor tweenColor = null;
        [SerializeField]
        protected Button closeButton = null;

        [Header("Slots")]
        [SerializeField]
        private Slot[] slots = null;

        private float[] slotRewards = null;
        private bool[] slotUnlocked = null;
        private Color[] slotCoinsOriginalColors = null;

        private string placement;

        #endregion



        #region Unity lifecycle

        protected override void Awake()
        {
            base.Awake();
            closeButton.onClick.AddListener(Close);
            EnsureVideoIconsOnAllSlots();
        }


        private void Start()
        {
            float scale = GetComponent<UIScaler>().Scale;
            tweenScale.EndScale = new Vector3(scale, scale, tweenScale.EndScale.z);
        }

        #endregion


        #region Public methods

        public void Show(float neededCoins, string showedPlacement, Action<UnitResult> onHided = null, Action onShowed = null)
        {
            base.Show(onHided, onShowed);

            placement = showedPlacement;

            float baseVideoReward = GetVideoRewardCoins();
            float nextWeaponPrice = Arsenal.GetNextAvailableWeaponPrice();

            if (slotRewards == null || slotRewards.Length != slots.Length)
            {
                slotRewards = new float[slots.Length];
                slotUnlocked = new bool[slots.Length];
                slotCoinsOriginalColors = new Color[slots.Length];

                for (int i = 0; i < slots.Length; i++)
                {
                    slotCoinsOriginalColors[i] = slots[i].coins.color;
                }
            }

            for (int i = 0; i < slots.Length; i++)
            {
                if (i == 0)
                {
                    // 第一格：常驻可用，奖励走原视频奖励公式（含加成）
                    slotRewards[i] = baseVideoReward;
                    slotUnlocked[i] = true;
                }
                else
                {
                    int requireBought = slotUnlockAfterWeaponBought[Mathf.Min(i, slotUnlockAfterWeaponBought.Length - 1)];
                    float fraction = slotRewardFractions[Mathf.Min(i, slotRewardFractions.Length - 1)];

                    slotUnlocked[i] = Player.IsWeaponBought(requireBought);
                    slotRewards[i] = nextWeaponPrice * fraction;
                }

                InitSlot(i);
            }

            tweenScale.SetBeginStateImmediately();
            tweenScale.SetEndState(0f, (_) => Showed());

            tweenColor.Duration = tweenScale.duration;
            tweenColor.Play();

            GameAnalytics.BankShowEvent(placement);
        }


        public override void Hide(UnitResult result = null)
        {
            base.Hide(result);

            for (int i = 0; i < slots.Length; i++)
            {
                slots[i].buttonBuy.onClick.RemoveAllListeners();
            }

            tweenColor.Play(forward: false);
            tweenScale.SetBeginState(0f, (_) => Hided());
        }

        #endregion


        #region Private methods

        // prefab 里只有第一格绑了视频图标（videoImage），其余格子是空的。
        // 这里运行时把第一格的图标克隆过去，四个格子外观一致，prefab 不用动。
        private void EnsureVideoIconsOnAllSlots()
        {
            if (slots == null || slots.Length == 0 || slots[0].videoImage == null)
            {
                return;
            }

            for (int i = 1; i < slots.Length; i++)
            {
                if (slots[i].videoImage == null)
                {
                    Image clone = Instantiate(slots[0].videoImage, slots[i].buttonBuy.transform);
                    RectTransform cloneRect = clone.rectTransform;

                    cloneRect.localPosition = Vector3.zero;
                    cloneRect.localRotation = Quaternion.identity;
                    cloneRect.localScale = Vector3.one;
                    cloneRect.anchoredPosition = Vector2.zero;
                    cloneRect.sizeDelta = slots[0].videoImage.rectTransform.sizeDelta;

                    slots[i].videoImage = clone;
                }
            }
        }


        private void InitSlot(int i)
        {
            Slot slot = slots[i];
            bool unlocked = slotUnlocked[i];

            slot.price.enabled = false;
            slot.videoImage.enabled = unlocked;
            slot.buttonBuy.onClick.RemoveAllListeners();
            slot.buttonBuy.interactable = unlocked;

            slot.coins.text = slotRewards[i].ToShortFormat(true);
            slot.coins.color = unlocked ? slotCoinsOriginalColors[i] : lockedCoinsColor;

            if (unlocked)
            {
                slot.freeCoins.SetKey(FREE_KEY);
                slot.freeCoins.SetParams(slotRewards[i].ToShortFormat(true));
                slot.buttonBuy.onClick.AddListener(() => TryShowVideo(i));
            }
            else
            {
                slot.freeCoins.SetKey(LOCKED_KEY);
            }
        }


        private void TryShowVideo(int slotIndex)
        {
            float reward = slotRewards[slotIndex];

            AdvertisingHelper.ShowVideo((result) =>
            {
                if (result)
                {
                    Player.AddCoins(reward);
                    Hide();
                }
            }, CustomAdPlacementType.MiniBank, reward.ToString());
        }


        private float GetVideoRewardCoins()
        {
            float subscriptionMultiplier = (IAPs.IsSubscriptionActive || IAPs.IsNoSubscriptionActive) ? (2.0f) : (1.0f);
            return ShooterShadowsConfig.GetAllSkinsWeaponsPower() * subscriptionMultiplier * CoinsBooster.asset.Value.CoinsMultiplier *
                Player.GetBonusCoinsSkill() * ABTest.InGameAbTestData.videoShopItemRewardMultiplier;
        }


        private void Close()
        {
            GameAnalytics.BankSkipEvent();
            Hide();
        }

        #endregion
    }
}
