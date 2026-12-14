#if UNITY_IOS || UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Unity.Notifications.iOS;
using UnityEngine;

namespace Unity.Services.PushNotifications
{
    class IOSPushNotifications : IPushPlatform
    {
        // The APNs envelope key in UserInfo, holding the aps dictionary as JSON.
        const string k_ApsKey = "aps";

        internal const string k_ApnsSandbox = "sandbox";
        internal const string k_ApnsProduction = "production";

        const string k_ProvisioningProfileFileName = "embedded.mobileprovision";
        static readonly Regex k_ApsEnvironmentEntitlement =
            new Regex(@"<key>aps-environment</key>\s*<string>([^<]*)</string>");

        TaskCompletionSource<string> s_RegisterTcSource;

        IPushPlatformCallbacks m_PushNotificationsHandler;
        readonly ICoroutineRunner m_Container;
        readonly string m_ApnsEnvironment;

        /// <param name="container">Runs the authorization coroutine.</param>
        /// <param name="apnsEnvironment">The backend's APNs environment value, from <see cref="ReadApnsEnvironment"/>.</param>
        public IOSPushNotifications(ICoroutineRunner container, string apnsEnvironment)
        {
            m_Container = container;
            m_ApnsEnvironment = apnsEnvironment;
        }

        public DeviceRegistration DescribeRegistration()
        {
            return new DeviceRegistration(PushNotificationsApiClient.k_PlatformIos, m_ApnsEnvironment);
        }

        /// <summary>
        /// Reads the APNs environment the app was signed for. The token APNs issues follows the
        /// aps-environment entitlement in the signing profile, not the Development Build flag: exporting
        /// a Development Build with an ad-hoc or App Store profile re-signs it for production.
        /// </summary>
        internal static string ReadApnsEnvironment(bool isDebugBuild)
        {
            try
            {
                // Application.dataPath is <bundle>/Data on iOS.
                string profilePath = Path.Combine(Path.GetDirectoryName(Application.dataPath), k_ProvisioningProfileFileName);
                string profile = File.Exists(profilePath)
                    ? Encoding.ASCII.GetString(File.ReadAllBytes(profilePath))
                    : null;
                return ResolveApnsEnvironment(profile, isDebugBuild);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Push Notifications: could not read the provisioning profile, falling back to the Development Build flag: {e.Message}");
                return isDebugBuild ? k_ApnsSandbox : k_ApnsProduction;
            }
        }

        /// <param name="provisioningProfile">
        /// The embedded.mobileprovision contents: a signed envelope around a plain-text plist, or null when
        /// the bundle has none.
        /// </param>
        /// <param name="isDebugBuild">Fallback for a profile without an aps-environment entitlement.</param>
        internal static string ResolveApnsEnvironment(string provisioningProfile, bool isDebugBuild)
        {
            // App Store and TestFlight builds ship without an embedded profile and always use production APNs.
            if (provisioningProfile == null)
            {
                return k_ApnsProduction;
            }

            Match entitlement = k_ApsEnvironmentEntitlement.Match(provisioningProfile);
            if (entitlement.Success)
            {
                switch (entitlement.Groups[1].Value.Trim())
                {
                    case "development":
                        return k_ApnsSandbox;
                    case "production":
                        return k_ApnsProduction;
                }
            }

            return isDebugBuild ? k_ApnsSandbox : k_ApnsProduction;
        }

        public void Initialize(IPushPlatformCallbacks callbacks)
        {
            m_PushNotificationsHandler = callbacks;

            // This one fires for a notification that lands while the app is already running, which
            // the player has not acted on. A tap is the OnApplicationPause path below.
            iOSNotificationCenter.OnRemoteNotificationReceived +=
                notification => OnRemoteNotificationReceived(notification, false);
        }

        /// <summary>
        /// Registers for push notifications on iOS. Returns the device token for the registered device.
        /// This method checks if the user grants the notification permission, it will register for push notification and get the device token.
        /// </summary>
        /// <returns>The push notification token for this device</returns>
        public Task<string> RegisterForPushNotifications(PushNotificationSettings settings)
        {
            // Check if a Task exists before re instantiating a new TaskCompletionSource
            if (s_RegisterTcSource != null)
            {
                return s_RegisterTcSource.Task;
            }
            s_RegisterTcSource = new TaskCompletionSource<string>();

            // NOTE: Settings is only required by Android, but is taken to ensure a consistent interface
            m_Container.StartCoroutine(RequestAuthorization(AuthorizationOption.Alert | AuthorizationOption.Badge | AuthorizationOption.Sound));
            return s_RegisterTcSource.Task;
        }

        IEnumerator RequestAuthorization(AuthorizationOption options)
        {
            using (AuthorizationRequest request = new AuthorizationRequest(options, true))
            {
                while (!request.IsFinished)
                {
                    yield return null;
                }

                if (s_RegisterTcSource == null)
                {
                    yield return null;
                }

                if (!request.Granted)
                {
                    s_RegisterTcSource.TrySetException(new Exception("Authorization request was denied"));
                    s_RegisterTcSource = null;
                }
                else if (String.IsNullOrEmpty(request.DeviceToken))
                {
                    // The user granted permission but APNs did not issue a token. This is usually an
                    // entitlement or provisioning problem: the aps-environment written into the build does
                    // not match the provisioning profile, or the App ID has no Push Notifications
                    // capability. Surface what APNs reported rather than an empty token, which callers
                    // further up can only report as a generic registration failure.
                    s_RegisterTcSource.TrySetException(new Exception(
                        "Push notification permission was granted, but APNs did not return a device token. " +
                        $"APNs reported: {(String.IsNullOrEmpty(request.Error) ? "no error" : request.Error)}"));
                    s_RegisterTcSource = null;
                }
                else
                {
                    s_RegisterTcSource.TrySetResult(request.DeviceToken);
                    s_RegisterTcSource = null;
                }
            }
        }

        // GetLastRespondedNotification does not clear itself after being read; the native layer only clears it
        // when the app enters the background. Until then the call sites below can read the same tap repeatedly:
        // at initialization, on the resume after Awake, on registration, and on the resume after anything that
        // only made the app inactive, such as the permission prompt. Not reset on pause for that last reason,
        // since OnApplicationPause(true) also fires for inactive, not only for background.
        string m_LastDeliveredNotificationId;

        /// <summary>
        /// Dedup guard shared by the two GetLastRespondedNotification call sites. Returns false when
        /// <paramref name="notificationId"/> equals the last delivered id (duplicate); otherwise records
        /// it as the new last-delivered id and returns true. Only the most-recent id is tracked, so a
        /// previously-seen id is eligible for re-delivery once a different notification has been delivered.
        /// </summary>
        internal bool TryMarkDelivered(string notificationId)
        {
            if (notificationId == m_LastDeliveredNotificationId)
            {
                return false;
            }
            m_LastDeliveredNotificationId = notificationId;
            return true;
        }

        public Dictionary<string, object> CheckForAppLaunchByNotification()
        {
            // in case a killed app was launched by clicking a notification
            // Newer Mobile Notifications versions mark this obsolete, but the replacement isn't in 2.2.0, our minimum.
#pragma warning disable CS0618
            var op = iOSNotificationCenter.GetLastRespondedNotification();
#pragma warning restore CS0618
            iOSNotification notification = op;
            if (notification != null &&
                notification.Trigger.Type == iOSNotificationTriggerType.Push &&
                TryMarkDelivered(notification.Identifier))
            {
                return ParseNotification(notification);
            }
            else
            {
                return null;
            }
        }

        public void OnApplicationPause(bool isPaused)
        {
            if (isPaused == false)
            {
#pragma warning disable CS0618
                var op = iOSNotificationCenter.GetLastRespondedNotification();
#pragma warning restore CS0618
                iOSNotification notification = op;
                if (notification != null &&
                    notification.Trigger.Type == iOSNotificationTriggerType.Push &&
                    TryMarkDelivered(notification.Identifier))
                {
                    // GetLastRespondedNotification only returns a notification the player responded
                    // to, so reaching here means this resume is a tap on one.
                    OnRemoteNotificationReceived(notification, true);
                }
            }
        }

        void OnRemoteNotificationReceived(iOSNotification notification, bool wasOpenedByUser)
        {
            Dictionary<string, object> notificationData = ParseNotification(notification);
            m_PushNotificationsHandler.RemoteNotificationReceived(notificationData, wasOpenedByUser);
        }

        /// <summary>
        /// Builds the payload handed to OnRemoteNotificationReceived.
        ///
        /// Every custom key at the payload root is forwarded. Previously only
        /// _ddCampaign and _ddCohort were, which silently dropped any other
        /// sender-supplied data — deep link URLs and the like — and also cost
        /// the analytics layer the _ddCommunicationSender, _ddId and _ddName
        /// keys it reads by name. Android already forwards everything, so this
        /// is also what makes the two platforms agree.
        ///
        /// Values arrive as strings: UserInfo is a string map, unlike Android
        /// where the payload is deserialized from JSON and keeps its types.
        /// </summary>
        // internal so the editor tests can cover the payload shape without a
        // device; the class compiles under UNITY_EDITOR for exactly this reason.
        internal Dictionary<string, object> ParseNotification(iOSNotification notification)
        {
            Dictionary<string, object> notificationData = new Dictionary<string, object>();

            // Custom keys go in first so the fields surfaced explicitly below
            // win any name collision. cloud-sender rejects data keys that would
            // collide, but nothing stops another sender to the same app.
            foreach (KeyValuePair<string, string> entry in notification.UserInfo)
            {
                // aps is the APNs envelope, not sender data. The one field of it
                // this SDK exposes is lifted out below; forwarding the raw JSON
                // blob next to it would only be confusing.
                if (entry.Key != k_ApsKey)
                {
                    notificationData[entry.Key] = entry.Value;
                }
            }

            notificationData["title"] = notification.Title;
            notificationData["alert"] = notification.Body;

            // Absent aps would previously throw, inside a platform callback,
            // which loses the notification entirely.
            if (notification.UserInfo.TryGetValue(k_ApsKey, out string apsJson))
            {
                Dictionary<string, object> aps =
                    JsonConvert.DeserializeObject<Dictionary<string, object>>(apsJson);
                if (aps != null && aps.ContainsKey("imageUrl"))
                {
                    notificationData["imageUrl"] = aps["imageUrl"];
                }
            }

            return notificationData;
        }

        public bool IsNotificationPermissionGranted()
        {
            var settings = iOSNotificationCenter.GetNotificationSettings();
            return settings.AuthorizationStatus == AuthorizationStatus.Authorized;
        }

        public Task<string> TryGetTokenIfAuthorizedAsync(PushNotificationSettings settings)
        {
            if (!IsNotificationPermissionGranted())
            {
                return Task.FromResult<string>(null);
            }

            // If already authorized, we can register without prompting
            // This will get the device token from APNs
            return RegisterForPushNotifications(settings);
        }
    }
}
#endif
