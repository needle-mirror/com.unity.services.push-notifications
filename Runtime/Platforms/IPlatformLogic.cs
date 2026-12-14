using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Unity.Services.PushNotifications
{
    /// <summary>
    /// What the backend needs to know about this device's platform. Built by the platform layer and
    /// passed through to the API client unchanged.
    /// </summary>
    internal sealed class DeviceRegistration
    {
        /// <summary>"ios" or "android".</summary>
        public string Platform { get; }

        /// <summary>"sandbox" or "production". Only set on iOS; the backend rejects the field on other platforms.</summary>
        public string ApnsEnvironment { get; }

        public DeviceRegistration(string platform, string apnsEnvironment = null)
        {
            Platform = platform;
            ApnsEnvironment = apnsEnvironment;
        }
    }

    internal interface IPushPlatform
    {
        /// <summary>
        /// Describes this device for backend registration, or null where the platform does not
        /// support push notifications.
        /// </summary>
        DeviceRegistration DescribeRegistration();

        void Initialize(IPushPlatformCallbacks callbacks);

        Task<string> RegisterForPushNotifications(PushNotificationSettings settings);

        Dictionary<string, object> CheckForAppLaunchByNotification();

        void OnApplicationPause(bool isPaused);

        /// <summary>
        /// Checks if push notifications are already authorized on this device.
        /// Does NOT prompt the user for permission.
        /// </summary>
        bool IsNotificationPermissionGranted();

        /// <summary>
        /// Attempts to get the device token if notifications are already authorized.
        /// If not authorized, returns null without prompting.
        /// </summary>
        Task<string> TryGetTokenIfAuthorizedAsync(PushNotificationSettings settings);
    }

    internal class UnsupportedPlatformLogic : IPushPlatform
    {
        public DeviceRegistration DescribeRegistration()
        {
            return null;
        }

        public void Initialize(IPushPlatformCallbacks callbacks)
        {
        }

        public Dictionary<string, object> CheckForAppLaunchByNotification()
        {
            return null;
        }

        public Task<string> RegisterForPushNotifications(PushNotificationSettings settings)
        {
#if UNITY_EDITOR
            Debug.Log("Push notifications are not available in the Unity Editor.");
#else
            Debug.Log("Push notifications are not available on this platform.");
#endif
            return Task.FromResult("");
        }

        public void OnApplicationPause(bool isPaused)
        {
        }

        public bool IsNotificationPermissionGranted()
        {
            return false;
        }

        public Task<string> TryGetTokenIfAuthorizedAsync(PushNotificationSettings settings)
        {
            return Task.FromResult<string>(null);
        }
    }
}
