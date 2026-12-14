// Dummy store layer.
// Google Play Billing / Unity IAP have been removed from this project (Douyin mini-game only).
// This file keeps the Modules.InAppPurchase namespace and the IStoreManager contract alive
// so that existing gameplay code compiles without any changes. All operations are no-ops
// and purchases report a failure result, so no real store flow can be triggered.

using Modules.General.Abstraction.InAppPurchase;
using System;
using System.Collections.Generic;


namespace Modules.InAppPurchase
{
    /// <summary>
    /// Placements used by the subscription UI. Values kept identical to the original ones
    /// so existing analytics payloads and serialized data stay valid.
    /// </summary>
    public sealed class SubscriptionPurchasePlacement
    {
        public const string ApplicationStart = "application_first_launch";
        public const string ApplicationEnteredBackground = "application_entered_background";
        public const string ApplicationSettings = "application_settings";
        public const string ApplicationMainMenu = "application_main_menu";
        public const string ConditionalPurposeAfterLevel = "conditional_purpose_after_level";
        public const string ConditionalPurposeDaily = "conditional_purpose_daily";
        public const string Default = "no_placement_specified";
    }


    /// <summary>
    /// Store item that never resolves real store data.
    /// </summary>
    public class DummyStoreItem : IStoreItem
    {
        public event Action DataReceived;
        public event Func<IPurchaseItemResult, bool> PurchaseComplete;
        public event Action<IPurchaseItemResult> PurchaseRestored;

        public string Identifier { get; set; } = string.Empty;
        public string ProductId { get; set; } = string.Empty;
        public string ParentProductId => string.Empty;
        public bool HasParentProduct => false;
        public int Tier => 0;
        public float TierPrice => 0f;
        public StoreItemStatus Status => StoreItemStatus.None;
        public string LocalizedPrice => string.Empty;
        public string RealPrice => string.Empty;
        public string CurrencyCode => string.Empty;
        public string Title => string.Empty;
        public string Description => string.Empty;
        public bool IsConsumable => false;
        public bool IsNonConsumable => false;
        public bool IsSubscription => false;
        public bool IsPriceActual => false;
        public bool IsPurchased => false;
        public ISubscriptionInfo SubscriptionInfo => null;
        public SubscriptionType SubscriptionType => Modules.General.Abstraction.InAppPurchase.SubscriptionType.None;

        public bool IsIdentifierEqualsTo(string identifier) =>
            !string.IsNullOrEmpty(Identifier) && Identifier.Equals(identifier);

        public bool IsProductIdEqualsTo(string productId) =>
            !string.IsNullOrEmpty(ProductId) && ProductId.Equals(productId);

        public void Purchase(Func<IPurchaseItemResult, bool> callback = null)
        {
            // Store is unavailable: report a failed transaction instead of doing nothing silently.
            IPurchaseItemResult result = new DummyPurchaseItemResult(this);
            PurchaseComplete?.Invoke(result);
            callback?.Invoke(result);
        }

        internal void RaiseDataReceived() => DataReceived?.Invoke();
    }


    public class DummyPurchaseItemResult : IPurchaseItemResult
    {
        public DummyPurchaseItemResult(IStoreItem storeItem)
        {
            StoreItem = storeItem;
        }

        public PurchaseItemResultCode ResultCode => PurchaseItemResultCode.InvalidState;
        public string Message => "Store is not available in this build.";
        public IStoreItem StoreItem { get; }
        public string TransactionId => string.Empty;
        public PurchaseTransactionState TransactionState => PurchaseTransactionState.Failed;
        public PurchaseValidationState ValidationState => PurchaseValidationState.Undefined;
        public bool IsSucceeded => false;
        public bool IsValidated => false;
    }


    public class DummyRestorePurchasesResult : IRestorePurchasesResult
    {
        public RestorePurchasesResultCode ResultCode => RestorePurchasesResultCode.InvalidState;
        public string Message => "Store is not available in this build.";
        public HashSet<IStoreItem> StoreItems => new HashSet<IStoreItem>();
        public bool IsSucceeded => false;
    }


    public class DummySubscriptionRewardManager : ISubscriptionRewardManager
    {
        public bool IsRewardPopupAvailable => false;
        public int SubscriptionDaysForReward => 0;
        public void ClaimReward() { }
    }


    /// <summary>
    /// Minimal IStoreManager implementation used when no third-party billing SDK is present.
    /// </summary>
    public class DummyStoreManager : IStoreManager
    {
        public event Action<IStoreItem> ItemDataReceived;
        public event Func<IPurchaseItemResult, bool> PurchaseComplete;
        public event Action<IRestorePurchasesResult> RestorePurchasesComplete;

        private readonly Dictionary<string, IStoreItem> items = new Dictionary<string, IStoreItem>();
        private readonly ISubscriptionRewardManager subscriptionRewardManager = new DummySubscriptionRewardManager();

        public bool IsInitialized { get; private set; } = true;
        public bool IsRestorePurchasesImplemented => false;
        public bool IsSandboxEnvironment => true;
        public bool IsFakeSubscriptionEnabled { get; set; }
        public bool HasAnyActiveSubscription => false;
        public List<IStoreItem> StoreItems => new List<IStoreItem>(items.Values);
        public ISubscriptionRewardManager SubscriptionRewardManager => subscriptionRewardManager;

        /// <summary>
        /// Optional way for existing code to seed known product ids so lookups never return null.
        /// </summary>
        public void RegisterProductId(string productId)
        {
            if (string.IsNullOrEmpty(productId) || items.ContainsKey(productId))
            {
                return;
            }

            DummyStoreItem item = new DummyStoreItem
            {
                Identifier = productId,
                ProductId = productId
            };

            items[productId] = item;
            ItemDataReceived?.Invoke(item);
            item.RaiseDataReceived();
        }

        public IStoreItem GetStoreItem(string identifier)
        {
            if (string.IsNullOrEmpty(identifier))
            {
                return null;
            }

            if (items.TryGetValue(identifier, out IStoreItem cached))
            {
                return cached;
            }

            DummyStoreItem item = new DummyStoreItem
            {
                Identifier = identifier,
                ProductId = identifier
            };

            items[identifier] = item;
            return item;
        }

        public bool IsStoreItemPurchased(IStoreItem storeItem) => false;
        public bool IsStoreItemPurchased(string identifier) => false;
        public List<IStoreItem> GetActiveSubscriptions() => new List<IStoreItem>();
        public bool IsSubscriptionTrialAvailable(IStoreItem item) => false;
        public bool IsSubscriptionTrialAvailable(string identifier) => false;

        public void PurchaseItem(IStoreItem item, Func<IPurchaseItemResult, bool> callback = null)
        {
            IPurchaseItemResult result = new DummyPurchaseItemResult(item);
            PurchaseComplete?.Invoke(result);
            callback?.Invoke(result);
        }

        public void PurchaseItem(string identifier, Func<IPurchaseItemResult, bool> callback = null) =>
            PurchaseItem(GetStoreItem(identifier), callback);

        public void RestorePurchases(Action<IRestorePurchasesResult> callback = null)
        {
            IRestorePurchasesResult result = new DummyRestorePurchasesResult();
            RestorePurchasesComplete?.Invoke(result);
            callback?.Invoke(result);
        }

        public void ConfirmPendingPurchase(IPurchaseItemResult result) { }
    }


    /// <summary>
    /// Replacement for the extension methods that used to live in the removed IAP plugin.
    /// </summary>
    public static class SubscriptionUtilities
    {
        public static List<ISubscriptionInfo> GetSubscriptionsForDate(
            this IStoreManager storeManager,
            DateTime dateTime)
        {
            return new List<ISubscriptionInfo>();
        }

        public static ISubscriptionInfo GetLastSubscription(this IStoreManager storeManager)
        {
            return null;
        }
    }
}
