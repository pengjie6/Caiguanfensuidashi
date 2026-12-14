using Modules.Analytics;
using Modules.AppsFlyer;
//using Modules.Firebase;
using Modules.General;
using Modules.General.Abstraction;
using Modules.General.Abstraction.InAppPurchase;
using Modules.General.InitializationQueue;
using Modules.General.ServicesInitialization;
using Modules.InAppPurchase;
using System;


public class ServiceInitialization
{
    #region Fields

    public event Action OnServicesInitialized;

    private readonly InGameAbTestData inGameAbTestData = new InGameAbTestData();
    private readonly RemoteAvailabilityAbTestData remoteAvailabilityAbTestData = new RemoteAvailabilityAbTestData();

    #endregion



    #region Methods

    public void Initialize()
    {
        AnalyticsManagerSettings analyticsSettings = new AnalyticsManagerSettings
        {
            Services = new IAnalyticsService[]
            {
                new AppsFlyerAnalyticsServiceImplementor(LLAppsFlyerSettings.GetAppsFlyerSettings()),
//                new FirebaseAnalyticsServiceImplementor(LLFirebaseSettings.Instance)
            }
        };

        Services.CreateServiceSingleton<IAnalyticsManagerSettings, AnalyticsManagerSettings>(analyticsSettings);

        // Unity IAP / Google Play Billing removed: register a local no-op store implementation
        // so that IStoreManager consumers keep working (purchases simply report "unavailable").
        Services.CreateServiceSingleton<IStoreManager, DummyStoreManager>(new DummyStoreManager());

        IPurchaseAnalyticsParameters purchaseAnalyticsParameters = new PurchaseAnalyticsParametersImplementor();
        purchaseAnalyticsParameters.SetParameter(
            "placement",
            () => DataStateService.Instance.Get("placement", SubscriptionPurchasePlacement.Default));
        Services.CreateServiceSingleton<IPurchaseAnalyticsParameters, PurchaseAnalyticsParametersImplementor>(purchaseAnalyticsParameters);

        if (InitializationQueueConfiguration.DoesInstanceExist)
        {
            InitializationQueue.Instance
                               .SetOnComplete(OnInitQueueComplete)
                               .SetOnError(Initialization_OnError)
                               .Apply(InitializationQueueConfiguration.Instance);
        }
    }

    #endregion



    #region Events handlers

    private void OnInitQueueComplete()
    {
        OnServicesInitialized?.Invoke();
    }


    private static void Initialization_OnError(object registerable, InitializationStatus initializationStatus)
    {
        CustomDebug.LogError($"Error has occured while initialization: {initializationStatus}");
    }

    #endregion
}
