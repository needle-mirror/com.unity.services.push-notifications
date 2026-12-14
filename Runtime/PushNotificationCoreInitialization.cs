using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Services.Authentication.Internal;
using Unity.Services.Core.Analytics.Internal;
using Unity.Services.Core.Configuration.Internal;
using Unity.Services.Core.Device.Internal;
using Unity.Services.Core.Internal;
using UnityEngine;

namespace Unity.Services.PushNotifications
{
    class PushNotificationCoreInitialization : IInitializablePackage
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            CoreRegistry.Instance.RegisterPackage(new PushNotificationCoreInitialization())
                .DependsOn<IInstallationId>()
                .OptionallyDependsOn<IAnalyticsStandardEventComponent>()
                .OptionallyDependsOn<ICloudProjectId>()
                .OptionallyDependsOn<IEnvironmentId>()
                .OptionallyDependsOn<IPlayerId>()
                .OptionallyDependsOn<IAccessToken>()
                .OptionallyDependsOn<IAccessTokenObserver>()
                .OptionallyDependsOn<IProjectConfiguration>()
                .OptionallyDependsOn<IExternalUserId>();
        }

        // GetServiceComponent throws for an optional dependency whose package is not installed. TryGetServiceComponent
        // would do, but is newer than the minimum Core version this package supports.
        static T GetOptionalComponent<T>(CoreRegistry registry) where T : IServiceComponent
        {
            try
            {
                return registry.GetServiceComponent<T>();
            }
            catch (KeyNotFoundException)
            {
                return default;
            }
        }

        public Task Initialize(CoreRegistry registry)
        {
            // Analytics is optional - only needed for deprecated RegisterForPushNotificationsAsync
            var analyticsSdk = GetOptionalComponent<IAnalyticsStandardEventComponent>(registry);
            var platformWrapper = new SystemWrapper();

            var containerObject = PushNotificationsContainer.CreateContainer();
            var mainThreadHelper = new MainThreadHelper();

            // Only create analytics wrapper if the Analytics package is installed
            IPushAnalytics analytics = analyticsSdk != null
                ? new PushAnalytics(analyticsSdk, platformWrapper)
                : null;

            IPushPlatform platformLogic;
#if UNITY_IOS && !UNITY_EDITOR
            platformLogic = new IOSPushNotifications(containerObject, IOSPushNotifications.ReadApnsEnvironment(Debug.isDebugBuild));
#elif UNITY_ANDROID && !UNITY_EDITOR
            platformLogic = new AndroidPushNotifications(containerObject);
#else
            platformLogic = new UnsupportedPlatformLogic();
#endif

            var serviceInstance = new PushNotificationsServiceInstance(
                analytics,
                platformLogic,
                platformWrapper,
                mainThreadHelper,
                containerObject);

            // Set up the API client with lazy getters for components that may not be available yet
            var apiClient = new PushNotificationsApiClient(
                () => GetOptionalComponent<ICloudProjectId>(registry)?.GetCloudProjectId(),
                () => GetOptionalComponent<IEnvironmentId>(registry)?.EnvironmentId,
                () => GetOptionalComponent<IPlayerId>(registry)?.PlayerId,
                () => GetOptionalComponent<IAccessToken>(registry)?.AccessToken,
                () => registry.GetServiceComponent<IInstallationId>().GetOrCreateIdentifier(),
                GetOptionalComponent<IProjectConfiguration>(registry)
            );

            serviceInstance.SetApiClient(apiClient);

            var externalUserId = GetOptionalComponent<IExternalUserId>(registry);
            if (externalUserId != null)
            {
                externalUserId.UserIdChanged += _ => serviceInstance.OnAnalyticsIdentityChanged();
            }

            // Backend writes need a signed-in player, so whenever a player signs in the backend is synced for them.
            // Posted to the next frame rather than run inside the event: Authentication sets the new access token
            // before the new player ID, so a sync run from AccessTokenChanged would see the previous player.
            void SyncAfterSignIn() => mainThreadHelper.RunOnMainThread(() => { _ = serviceInstance.SyncWithBackendAfterSignInAsync(); });

            var playerIdComponent = GetOptionalComponent<IPlayerId>(registry);
            if (playerIdComponent != null)
            {
                playerIdComponent.PlayerIdChanged += playerId =>
                {
                    if (!String.IsNullOrEmpty(playerId))
                    {
                        SyncAfterSignIn();
                    }
                };

                // A returning player signs in with the player ID already cached (on launch, or loaded earlier by
                // SwitchProfile while signed out), so PlayerIdChanged does not fire. Sync when an access token first
                // becomes available as well; token refreshes are skipped, since the player has not changed.
                var accessTokenObserver = GetOptionalComponent<IAccessTokenObserver>(registry);
                if (accessTokenObserver != null)
                {
                    bool hadAccessToken = !String.IsNullOrEmpty(GetOptionalComponent<IAccessToken>(registry)?.AccessToken);
                    accessTokenObserver.AccessTokenChanged += accessToken =>
                    {
                        bool hasAccessToken = !String.IsNullOrEmpty(accessToken);
                        if (hasAccessToken && !hadAccessToken)
                        {
                            SyncAfterSignIn();
                        }

                        hadAccessToken = hasAccessToken;
                    };
                }
            }

            PushNotificationsService.internalInstance = serviceInstance;

            platformLogic.Initialize(PushNotificationsService.internalInstance);
            containerObject.Initialize(PushNotificationsService.internalInstance);

            // Held for the first subscriber, so a cold-start deep link does not depend on the caller registering.
            serviceInstance.DeliverLaunchNotification();

            // Fire-and-forget: attempt to get token if already authorized
            _ = serviceInstance.TryAutoRegisterAsync();

            return Task.CompletedTask;
        }
    }
}
