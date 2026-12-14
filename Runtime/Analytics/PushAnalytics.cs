using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Unity.Services.Core.Analytics.Internal;
using UnityEngine;

namespace Unity.Services.PushNotifications
{
    interface IPushAnalytics
    {
        bool CanObserveCollectionState { get; }
        bool IsCollectionActive { get; }
        bool TryRecordPushTokenUpdated(string pushToken);
        bool TryRecordPushTokenRemoved();
        void RecordNotificationOpened(Dictionary<string, object> payload, bool didLaunch);
    }

    internal class PushAnalytics : IPushAnalytics
    {
        const string k_PackageName = "com.unity.services.push-notifications";

        // The marker the push campaign senders write when APNs or FCM reports a token as dead. Analytics-based
        // campaigns target the player's last reported token and skip players whose last token is this value.
        const string k_RemovedTokenMarker = "REMOVED";

        readonly IAnalyticsStandardEventComponent m_Analytics;
        readonly ISystemWrapper m_Platform;
        readonly Func<bool> m_IsCollecting;

        public bool CanObserveCollectionState => m_IsCollecting != null;
        public bool IsCollectionActive => m_IsCollecting?.Invoke() ?? true;

        internal PushAnalytics(IAnalyticsStandardEventComponent analytics, ISystemWrapper platform)
        {
            m_Analytics = analytics;
            m_Platform = platform;
            m_IsCollecting = GetCollectionStateReader(analytics);
        }

        static Func<bool> GetCollectionStateReader(IAnalyticsStandardEventComponent analytics)
        {
            // The optional Analytics component exposes no collection state, so read the fields its own recorder uses.
            var recorder = GetRecorderField(analytics.GetType())?.GetValue(analytics);
            var activityField = GetActivityField(recorder?.GetType());
            return activityField != null ? new Func<bool>(() => (bool)activityField.GetValue(recorder)) : null;
        }

        internal static FieldInfo GetRecorderField(Type componentType)
        {
            return componentType?.GetField("m_AnalyticsService", BindingFlags.Instance | BindingFlags.NonPublic);
        }

        internal static FieldInfo GetActivityField(Type recorderType)
        {
            const BindingFlags instanceFields = BindingFlags.Instance | BindingFlags.NonPublic;
            var field = recorderType?.GetField("m_IsActive", instanceFields)
                ?? recorderType?.GetField("<ServiceEnabled>k__BackingField", instanceFields);
            return field?.FieldType == typeof(bool) ? field : null;
        }

        public bool TryRecordPushTokenUpdated(string pushToken)
        {
            if (!IsCollectionActive)
            {
                return false;
            }

            m_Analytics.Record("notificationServices", GetTokenParameters(pushToken), 1, k_PackageName);
            return true;
        }

        Dictionary<string, object> GetTokenParameters(string pushToken)
        {
            var eventParams = new Dictionary<string, object>();

            switch (m_Platform.RuntimePlatform())
            {
                case RuntimePlatform.Android:
                    eventParams.Add("androidRegistrationID", pushToken);
                    break;
                case RuntimePlatform.IPhonePlayer:
                case RuntimePlatform.tvOS:
                    eventParams.Add("pushNotificationToken", pushToken);
                    break;
            }

            return eventParams;
        }

        public bool TryRecordPushTokenRemoved()
        {
            if (!IsCollectionActive)
            {
                return false;
            }

            m_Analytics.Record("notificationServices", GetTokenParameters(k_RemovedTokenMarker), 1, k_PackageName);
            return true;
        }

        public void RecordNotificationOpened(Dictionary<string, object> payload, bool didLaunch)
        {
            var eventParams = new Dictionary<string, object>();

            bool insertCommunicationAttrs = false;

            if (payload.ContainsKey("_ddCampaign"))
            {
                eventParams.Add("campaignId", Convert.ToInt64(payload["_ddCampaign"]));
                insertCommunicationAttrs = true;
            }

            if (payload.ContainsKey("_ddCohort"))
            {
                eventParams.Add("cohortId", Convert.ToInt64(payload["_ddCohort"]));
                insertCommunicationAttrs = true;
            }

            if (insertCommunicationAttrs &&
                payload.ContainsKey("_ddCommunicationSender"))
            {
                eventParams.Add("communicationSender", payload["_ddCommunicationSender"]);
            }

            if (didLaunch)
            {
                eventParams.Add("notificationLaunch", true);
            }

            if (payload.ContainsKey("_ddId"))
            {
                // iOS forwards every payload key, so a custom payload may set this to something that isn't a
                // number. Throwing here would stop the notification reaching OnRemoteNotificationReceived.
                try
                {
                    eventParams.Add("notificationId", Convert.ToInt64(payload["_ddId"], CultureInfo.InvariantCulture));
                }
                catch (Exception e) when (e is FormatException || e is InvalidCastException || e is OverflowException)
                {
                    Debug.LogWarning($"Push Notifications: ignoring non-numeric _ddId in notification payload: {e.Message}");
                }
            }

            if (payload.ContainsKey("_ddName"))
            {
                eventParams.Add("notificationName", payload["_ddName"]);
            }

            eventParams.Add("communicationState", "OPEN");

            m_Analytics.Record("notificationOpened", eventParams, 1, k_PackageName);
        }
    }
}
