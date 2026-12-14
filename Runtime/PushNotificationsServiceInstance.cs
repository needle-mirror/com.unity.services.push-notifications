using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Unity.Services.PushNotifications
{
    internal interface IPushPlatformCallbacks
    {
        /// <summary>
        /// Hands a notification up from the platform layer.
        /// </summary>
        /// <param name="notificationData">The parsed notification payload.</param>
        /// <param name="wasOpenedByUser">
        /// Whether this notification is one the player acted on, rather than one that merely
        /// arrived while the app was running. Only the platform layer can tell the two apart, so
        /// it is stated here rather than inferred further up: by the time this reaches the
        /// analytics layer the app has been focused for at least a frame either way.
        /// </param>
        void RemoteNotificationReceived(Dictionary<string, object> notificationData, bool wasOpenedByUser);
    }

    /// <remarks>
    /// Backend state is reconciled rather than driven by individual requests: each entry point updates what this
    /// device should look like (the token, revoked permission, players who opted out) and queues a sync pass.
    /// The pass decides what to send when it runs, for whoever is signed in at that moment, so a request queued
    /// behind a slow one can never act on a player or intent that has since changed.
    ///
    /// State is only touched on the Unity main thread: every entry point is called there, and awaits resume
    /// there through the Unity synchronization context.
    /// </remarks>
    internal class PushNotificationsServiceInstance : IPushNotificationsService, IPushPlatformCallbacks
    {
        const float k_AnalyticsRetryIntervalSeconds = 1f;

        string m_DeviceToken;

        bool m_RegistrationRequested;

        // Whether a caller's registration has succeeded and delivered held notifications. Tracked separately from
        // m_DeviceToken because initialization can acquire a token on its own, and that must not close the
        // subscription window below. A pending or failed registration keeps it open, as in 4.x.
        bool m_RegistrationCompleted;

        // Set at launch when notification permission was revoked in the device settings after this install
        // registered. While set, the device is deleted for each player that signs in. Cleared once a token is
        // acquired again, which means permission was granted again.
        bool m_PermissionRevoked;

        // Whether a revoke cleanup DELETE has queued the removal report this session, so cleaning up for several
        // players reports it once.
        bool m_RemovalReportedAfterCleanup;

        // Players who called DeregisterDeviceTokenAsync. Not persisted, so the next launch registers again.
        // Cleared by RegisterForPushNotificationsAsync.
        readonly HashSet<string> m_OptedOutPlayers = new HashSet<string>();

        // Bumped by RegisterForPushNotificationsAsync, so a deregistration queued before it can tell it was
        // superseded rather than mistake an opt-out removed by another failed deregistration for that.
        int m_RegisterCallCount;

        // Players whose device record this instance has deleted, so a later sign-in does not repeat the DELETE.
        readonly HashSet<string> m_DeletedPlayers = new HashSet<string>();

        // Whether Collect was last told this device has a token, so each change is reported once.
        bool m_TokenReportedToAnalytics;
        bool m_TokenRemovalPending;
        bool m_AnalyticsRetryRunning;

        // Notifications the player opened before anything could receive them: before the caller subscribed, and
        // before it registered. Delivered to the first subscriber, or when the caller registers.
        readonly List<Dictionary<string, object>> m_UndeliveredOpenedNotifications = new List<Dictionary<string, object>>();

        // The same notifications held for OnRemoteNotification, tracked separately so each event gets each
        // notification exactly once, whichever of the two is subscribed to first.
        readonly List<Dictionary<string, object>> m_UndeliveredOpenedForDetailedEvent = new List<Dictionary<string, object>>();

        // Notification opens waiting for Analytics collection to start.
        readonly List<Dictionary<string, object>> m_UnrecordedOpenedNotifications = new List<Dictionary<string, object>>();

        // Backend writes run one at a time, so a deregistration can never land before or race a registration.
        readonly object m_BackendQueueLock = new object();
        Task m_BackendQueue = Task.CompletedTask;

        readonly IPushAnalytics m_Analytics;
        readonly IPushPlatform m_PlatformLogic;
        readonly ISystemWrapper m_PlatformWrapper;
        readonly IMainThreadHelper m_MainThreadHelper;
        readonly ICoroutineRunner m_CoroutineRunner;

        IPushNotificationsApiClient m_ApiClient;

        public bool HasDeviceToken => !String.IsNullOrEmpty(m_DeviceToken);

        internal PushNotificationsServiceInstance(
            IPushAnalytics analytics,
            IPushPlatform platformSpecificLogic,
            ISystemWrapper platformWrapper,
            IMainThreadHelper mainThreadHelper,
            ICoroutineRunner coroutineRunner)
        {
            m_Analytics = analytics;
            m_PlatformLogic = platformSpecificLogic;
            m_PlatformWrapper = platformWrapper;
            m_MainThreadHelper = mainThreadHelper;
            m_CoroutineRunner = coroutineRunner;
        }

        internal void SetApiClient(IPushNotificationsApiClient apiClient)
        {
            m_ApiClient = apiClient;
        }

        /// <summary>
        /// Runs on initialization. Registers when the caller registered on an earlier run and permission is
        /// still granted, and deregisters when it has since been revoked in the device settings.
        /// </summary>
        internal async Task TryAutoRegisterAsync()
        {
            if (HasDeviceToken)
            {
                return;
            }

            if (!m_PlatformLogic.IsNotificationPermissionGranted())
            {
                if (m_PlatformWrapper.GetHasRegisteredDevice())
                {
                    m_PermissionRevoked = true;

                    // The token reported to Collect would otherwise keep this player in Analytics-based campaigns.
                    ReportTokenRemovedToAnalytics();
                    await RequestBackendSync();
                }

                return;
            }

            // Permission alone is not consent: it is granted by default before Android 13, and an app may have
            // asked for it for local notifications. Only resume a registration the caller has made before.
            if (!m_PlatformWrapper.GetHasRequestedRegistration())
            {
                return;
            }

            try
            {
                string token = await m_PlatformLogic.TryGetTokenIfAuthorizedAsync(m_PlatformWrapper.GetSettings());
                if (!String.IsNullOrEmpty(token))
                {
                    m_DeviceToken = token;
                    m_PermissionRevoked = false;
                    Debug.Log($"Push Notifications: Auto-registered device token");

                    // This token has not been reported to Collect or the backend yet, and this may be the only
                    // chance to do so if the caller never calls RegisterForPushNotificationsAsync this session.
                    ReportTokenToAnalyticsIfWanted();
                    m_MainThreadHelper.RunOnMainThread(DeliverLaunchNotification);
                    await RequestBackendSync();
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Push Notifications: Auto-registration failed: {e.Message}");
            }
        }

        /// <summary>
        /// Runs after a player signs in. Backend writes need a signed-in player, so this is where a token
        /// cached before sign-in gets registered, or a pending cleanup runs.
        /// </summary>
        internal Task SyncWithBackendAfterSignInAsync()
        {
            ReportTokenToAnalyticsIfWanted();
            return RequestBackendSync();
        }

        public async Task<string> RegisterForPushNotificationsAsync()
        {
            if (!m_RegistrationRequested)
            {
                // A recorder without observable collection state may have discarded the launch report.
                if (m_Analytics?.CanObserveCollectionState == false)
                {
                    m_TokenReportedToAnalytics = false;
                }

                // Retry the launch removal before the permission prompt, since the player may deny permission again.
                if (m_PermissionRevoked)
                {
                    ReportTokenRemovedToAnalytics();
                }
            }

            m_RegistrationRequested = true;

            // An explicit registration overrides earlier deregistrations on this device.
            m_OptedOutPlayers.Clear();
            m_RegisterCallCount++;

            if (!HasDeviceToken)
            {
                PushNotificationSettings settings = m_PlatformWrapper.GetSettings();

                string token = await m_PlatformLogic.RegisterForPushNotifications(settings);
                if (String.IsNullOrEmpty(token))
                {
                    throw new Exception("Failed to register the device for remote notifications.");
                }

                m_DeviceToken = token;
                m_PermissionRevoked = false;
                Debug.Log($"DeviceToken = {m_DeviceToken}");
            }

            m_MainThreadHelper.RunOnMainThread(m_PlatformWrapper.SetHasRequestedRegistration);

            ReportTokenToAnalyticsIfWanted();

            // Runs on every call, not just the first: the backend write is an idempotent upsert, so calling
            // this method again is how a caller retries a sync that previously failed. Not awaited: the queue
            // keeps writes in order and logs failures, and the caller only needs the platform token.
            _ = RequestBackendSync();

            // The underlying platform logic includes interop callbacks, so there's no guarantee we're back where we started.
            // Therefore: force this bit onto the main thread so that we can use Unity APIs again.
            m_MainThreadHelper.RunOnMainThread(CompleteRegistration);

            return m_DeviceToken;
        }

        void CompleteRegistration()
        {
            m_RegistrationCompleted = true;

            // Normally already delivered to the first subscriber. Nobody can subscribe from here on, so anything
            // still held has no one to go to.
            DeliverUndeliveredNotifications();
            m_UndeliveredOpenedNotifications.Clear();
            m_UndeliveredOpenedForDetailedEvent.Clear();

            FlushNotificationOpens();
            DeliverLaunchNotification();
        }

        public Task DeregisterDeviceTokenAsync()
        {
            if (m_PlatformLogic.DescribeRegistration() == null)
            {
                return Task.CompletedTask;
            }

            if (m_ApiClient == null)
            {
                throw new InvalidOperationException(
                    "Push Notifications API client is not configured. Ensure Unity Services are initialized and the player is authenticated.");
            }

            string playerId = m_ApiClient.SignedInPlayerId;
            if (String.IsNullOrEmpty(playerId))
            {
                throw new InvalidOperationException(
                    "No player is signed in. Call DeregisterDeviceTokenAsync before signing the player out.");
            }

            // Recorded now rather than when the DELETE succeeds, so a sync pass queued behind it, or a token that
            // arrives while it is in flight, already treats this player as opted out.
            bool optedOutHere = m_OptedOutPlayers.Add(playerId);
            int registerCallCount = m_RegisterCallCount;
            return EnqueueBackendOperation(() => DeleteForOptedOutPlayerAsync(playerId, optedOutHere, registerCallCount));
        }

        async Task DeleteForOptedOutPlayerAsync(string playerId, bool optedOutHere, int registerCallCount)
        {
            // RegisterForPushNotificationsAsync was called after this was queued, and the newer request wins.
            if (registerCallCount != m_RegisterCallCount)
            {
                return;
            }

            try
            {
                // The API client sends for whoever is signed in when the request goes out, so after a player
                // change this would delete the wrong player's device.
                if (m_ApiClient.SignedInPlayerId != playerId)
                {
                    throw new InvalidOperationException(
                        "The signed-in player changed before the device could be deregistered. Call DeregisterDeviceTokenAsync before signing the player out.");
                }

                await m_ApiClient.DeleteDeviceTokenAsync();
            }
            catch (Exception)
            {
                // Nothing changed on the backend, so neither should the opt-out, unless a later registration
                // already cleared it and another deregistration recorded it again. Exceptions reach the caller
                // through the returned task.
                if (optedOutHere && registerCallCount == m_RegisterCallCount)
                {
                    m_OptedOutPlayers.Remove(playerId);
                    ReportTokenToAnalyticsIfWanted();
                }

                throw;
            }

            m_DeletedPlayers.Add(playerId);

            // Registration was re-enabled while the DELETE was in flight; its PUT is queued right behind this.
            if (registerCallCount != m_RegisterCallCount)
            {
                return;
            }

            // Recorded again in case an earlier deregistration for this player failed and rolled it back.
            m_OptedOutPlayers.Add(playerId);

            // The persisted registered flag is left set: other players may still have records for this device,
            // from this session or earlier ones, and revoke cleanup on a later launch needs it to find them.
            // Removed was already reported at launch if permission was revoked.
            m_TokenReportedToAnalytics = false;
            if (!m_PermissionRevoked)
            {
                ReportTokenRemovedToAnalytics();
            }
        }

        Task RequestBackendSync()
        {
            // A platform without push support has nothing for the backend to deliver to.
            if (m_PlatformLogic.DescribeRegistration() == null)
            {
                return Task.CompletedTask;
            }

            if (m_ApiClient == null)
            {
                Debug.LogWarning(
                    "Push Notifications: API client is not configured, the device was not synced with the backend.");
                return Task.CompletedTask;
            }

            return EnqueueBackendOperation(SyncWithBackendAsync);
        }

        /// <summary>
        /// Brings the backend in line with what the signed-in player should have. Failures are logged rather than
        /// surfaced: the next sign-in or <see cref="RegisterForPushNotificationsAsync"/> call syncs again.
        /// </summary>
        async Task SyncWithBackendAsync()
        {
            string playerId = m_ApiClient.SignedInPlayerId;
            if (String.IsNullOrEmpty(playerId))
            {
                return;
            }

            try
            {
                if (IsRegistrationWantedFor(playerId))
                {
                    // Reported here too, not only by the triggers: a deregistration that completed after this was
                    // queued has reported the token removed since then.
                    ReportTokenToAnalyticsIfWanted();
                    await m_ApiClient.RegisterDeviceTokenAsync(m_DeviceToken, m_PlatformLogic.DescribeRegistration());
                    m_DeletedPlayers.Remove(playerId);
                }
                else if (m_PermissionRevoked && !m_DeletedPlayers.Contains(playerId))
                {
                    await m_ApiClient.DeleteDeviceTokenAsync();
                    m_DeletedPlayers.Add(playerId);

                    // Keep the persisted flag because other players may still have device records on the next launch.
                    if (m_PermissionRevoked && !m_RemovalReportedAfterCleanup)
                    {
                        m_RemovalReportedAfterCleanup = true;
                        ReportTokenRemovedToAnalytics();
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Push Notifications: failed to sync the device with the backend: {e.Message}");
            }
        }

        bool IsRegistrationWantedFor(string playerId)
        {
            return HasDeviceToken && !m_PermissionRevoked && !m_OptedOutPlayers.Contains(playerId);
        }

        /// <summary>
        /// The Collect half of the dual write. Reports the token once when it becomes wanted, so repeated
        /// registrations and sign-ins do not report it twice, and a player who opted out is not reported at all.
        /// </summary>
        void ReportTokenToAnalyticsIfWanted()
        {
            if (m_TokenReportedToAnalytics || !IsRegistrationWantedFor(m_ApiClient?.SignedInPlayerId))
            {
                return;
            }

            m_MainThreadHelper.RunOnMainThread(() =>
            {
                // Backend registration can succeed while Analytics is inactive, so persist cleanup independently.
                if (!m_PlatformWrapper.GetHasRegisteredDevice())
                {
                    m_PlatformWrapper.SetHasRegisteredDevice(true);
                }

                if (ReportAnalyticsTokenAndNeedsRetry())
                {
                    StartAnalyticsRetry();
                }
            });
        }

        bool ReportAnalyticsTokenAndNeedsRetry()
        {
            if (m_Analytics == null || m_TokenReportedToAnalytics || !IsRegistrationWantedFor(m_ApiClient?.SignedInPlayerId))
            {
                return false;
            }

            m_TokenReportedToAnalytics = m_Analytics.TryRecordPushTokenUpdated(m_DeviceToken);
            if (m_TokenReportedToAnalytics)
            {
                m_TokenRemovalPending = false;
            }

            return !m_TokenReportedToAnalytics;
        }

        /// <summary>
        /// Reports the token removed, retrying until Analytics collects it, since Analytics drops events before then.
        /// </summary>
        void ReportTokenRemovedToAnalytics()
        {
            m_MainThreadHelper.RunOnMainThread(() =>
            {
                m_TokenRemovalPending = true;
                if (ReportAnalyticsRemovalAndNeedsRetry())
                {
                    StartAnalyticsRetry();
                }
            });
        }

        bool ReportAnalyticsRemovalAndNeedsRetry()
        {
            if (m_Analytics == null || !m_TokenRemovalPending)
            {
                return false;
            }

            // A token reported since then supersedes the removal.
            if (m_TokenReportedToAnalytics)
            {
                m_TokenRemovalPending = false;
                return false;
            }

            m_TokenRemovalPending = !m_Analytics.TryRecordPushTokenRemoved();
            return m_TokenRemovalPending;
        }

        /// <summary>
        /// Runs when the external user ID changes. Analytics records later events under the new identity, so the
        /// token reported under the previous one is reported again.
        /// </summary>
        internal void OnAnalyticsIdentityChanged()
        {
            m_MainThreadHelper.RunOnMainThread(() =>
            {
                if (m_TokenReportedToAnalytics)
                {
                    m_TokenReportedToAnalytics = false;
                    ReportTokenToAnalyticsIfWanted();
                }
            });
        }

        void StartAnalyticsRetry()
        {
            if (!m_AnalyticsRetryRunning)
            {
                m_AnalyticsRetryRunning = true;
                m_CoroutineRunner.StartCoroutine(RetryAnalyticsReports());
            }
        }

        IEnumerator RetryAnalyticsReports()
        {
            // A consent prompt may pause game time while Analytics is waiting for a decision.
            var interval = new WaitForSecondsRealtime(k_AnalyticsRetryIntervalSeconds);
            try
            {
                do
                {
                    yield return interval;
                }
                while (RetryPendingAnalyticsReports());
            }
            finally
            {
                m_AnalyticsRetryRunning = false;
            }
        }

        bool RetryPendingAnalyticsReports()
        {
            var removalNeedsRetry = ReportAnalyticsRemovalAndNeedsRetry();
            var tokenNeedsRetry = ReportAnalyticsTokenAndNeedsRetry();
            FlushNotificationOpens();
            return removalNeedsRetry || tokenNeedsRetry || m_UnrecordedOpenedNotifications.Count > 0;
        }

        Task EnqueueBackendOperation(Func<Task> operation)
        {
            lock (m_BackendQueueLock)
            {
                m_BackendQueue = RunAfterAsync(m_BackendQueue, operation);
                return m_BackendQueue;
            }
        }

        static async Task RunAfterAsync(Task previous, Func<Task> operation)
        {
            try
            {
                await previous;
            }
            catch (Exception)
            {
                // Operations log their own failures; one must not block the rest of the queue.
            }

            await operation();
        }

        event Action<Dictionary<string, object>> m_NotificationReceivedEvent;
        public event Action<Dictionary<string, object>> OnRemoteNotificationReceived
        {
            add
            {
                // The window closes when the caller's registration completes, because that delivers held
                // notifications to this event and a later subscriber would miss them. Automatic registration
                // during initialization does not deliver anything, so it must not close the window.
                if (m_RegistrationCompleted)
                {
                    throw new InvalidOperationException("You may not subscribe to OnRemoteNotificationReceived after calling RegisterForPushNotificationsAsync.");
                }

                m_NotificationReceivedEvent += value;

                // Posted rather than invoked here, so the subscriber is not called back before += returns.
                if (m_UndeliveredOpenedNotifications.Count > 0)
                {
                    m_MainThreadHelper.RunOnMainThread(DeliverUndeliveredNotifications);
                }
            }
            remove => m_NotificationReceivedEvent -= value;
        }

        event Action<RemoteNotificationEventArgs> m_RemoteNotificationEvent;
        public event Action<RemoteNotificationEventArgs> OnRemoteNotification
        {
            add
            {
                // Closes with OnRemoteNotificationReceived: both are fed held notifications by the same registration.
                if (m_RegistrationCompleted)
                {
                    throw new InvalidOperationException("You may not subscribe to OnRemoteNotification after calling RegisterForPushNotificationsAsync.");
                }

                m_RemoteNotificationEvent += value;

                if (m_UndeliveredOpenedForDetailedEvent.Count > 0)
                {
                    m_MainThreadHelper.RunOnMainThread(DeliverUndeliveredNotifications);
                }
            }
            remove => m_RemoteNotificationEvent -= value;
        }

        /// <summary>
        /// Checks whether a notification launched the app, so it can be delivered to the first subscriber
        /// without waiting for the caller to register.
        /// </summary>
        internal void DeliverLaunchNotification()
        {
            // iOS may expose the launch notification only after initialization, and both platforms deduplicate repeat reads.
            Dictionary<string, object> launchNotification = m_PlatformLogic.CheckForAppLaunchByNotification();
            if (launchNotification != null)
            {
                ProcessRemoteNotification(launchNotification, true);
            }
        }

        internal void OnApplicationPause(bool isPaused)
        {
            m_PlatformLogic.OnApplicationPause(isPaused);
        }

        public void RemoteNotificationReceived(Dictionary<string, object> notificationData, bool wasOpenedByUser)
        {
            // Once again, this is invoked by underlying platform logic so there's no guarantee it's on the main thread.
            // Therefore: enforce it.
            m_MainThreadHelper.RunOnMainThread(() =>
            {
                ProcessRemoteNotification(notificationData, wasOpenedByUser);
            });
        }

        void ProcessRemoteNotification(Dictionary<string, object> notificationData, bool wasOpenedByUser)
        {
            // Keep taps for each event's first subscriber because the platform will not report them again.
            bool holdingForReceivedEvent = wasOpenedByUser && m_NotificationReceivedEvent == null && !m_RegistrationCompleted;
            bool holdingForDetailedEvent = wasOpenedByUser && m_RemoteNotificationEvent == null && !m_RegistrationCompleted;
            if (holdingForReceivedEvent)
            {
                m_UndeliveredOpenedNotifications.Add(notificationData);
            }

            if (holdingForDetailedEvent)
            {
                m_UndeliveredOpenedForDetailedEvent.Add(notificationData);
            }

            RecordNotificationOpened(notificationData, wasOpenedByUser, holdingForReceivedEvent);

            if (!holdingForReceivedEvent)
            {
                m_NotificationReceivedEvent?.Invoke(notificationData);
            }

            if (!holdingForDetailedEvent)
            {
                m_RemoteNotificationEvent?.Invoke(new RemoteNotificationEventArgs(notificationData, wasOpenedByUser));
            }
        }

        void RecordNotificationOpened(Dictionary<string, object> notificationData, bool wasOpenedByUser, bool holdingForReceivedEvent)
        {
            if (notificationData == null || m_Analytics == null)
            {
                return;
            }

            if (!m_Analytics.CanObserveCollectionState)
            {
                // Keep the explicit-registration fallback for recorders that cannot tell us when collection starts.
                if (holdingForReceivedEvent)
                {
                    m_UnrecordedOpenedNotifications.Add(notificationData);
                    return;
                }
            }
            else if (!m_Analytics.IsCollectionActive)
            {
                if (wasOpenedByUser)
                {
                    m_UnrecordedOpenedNotifications.Add(notificationData);
                    StartAnalyticsRetry();
                }

                return;
            }
            else
            {
                FlushNotificationOpens();
            }

            m_Analytics.RecordNotificationOpened(notificationData, wasOpenedByUser);
        }

        void FlushNotificationOpens()
        {
            if (m_UnrecordedOpenedNotifications.Count == 0 || !m_Analytics.IsCollectionActive)
            {
                return;
            }

            var notifications = m_UnrecordedOpenedNotifications.ToArray();
            m_UnrecordedOpenedNotifications.Clear();
            foreach (var notification in notifications)
            {
                m_Analytics.RecordNotificationOpened(notification, true);
            }
        }

        void DeliverUndeliveredNotifications()
        {
            if (m_UndeliveredOpenedNotifications.Count > 0 && m_NotificationReceivedEvent != null)
            {
                var notifications = m_UndeliveredOpenedNotifications.ToArray();
                m_UndeliveredOpenedNotifications.Clear();
                foreach (Dictionary<string, object> notification in notifications)
                {
                    m_NotificationReceivedEvent?.Invoke(notification);
                }
            }

            if (m_UndeliveredOpenedForDetailedEvent.Count > 0 && m_RemoteNotificationEvent != null)
            {
                var notifications = m_UndeliveredOpenedForDetailedEvent.ToArray();
                m_UndeliveredOpenedForDetailedEvent.Clear();
                foreach (Dictionary<string, object> notification in notifications)
                {
                    m_RemoteNotificationEvent?.Invoke(new RemoteNotificationEventArgs(notification, true));
                }
            }
        }
    }
}
