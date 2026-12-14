using UnityEngine;

namespace Unity.Services.PushNotifications
{
    interface ISystemWrapper
    {
        RuntimePlatform RuntimePlatform();
        bool IsApplicationFocused();

        PushNotificationSettings GetSettings();

        /// <summary>
        /// Whether this install has previously reported a device token and may still have player device records.
        /// </summary>
        bool GetHasRegisteredDevice();
        void SetHasRegisteredDevice(bool value);

        /// <summary>
        /// Whether the caller has registered on this install. Unlike <see cref="GetHasRegisteredDevice"/> it is
        /// never cleared, so registration on launch resumes when permission is granted again.
        /// </summary>
        bool GetHasRequestedRegistration();
        void SetHasRequestedRegistration();
    }

    class SystemWrapper : ISystemWrapper
    {
        const string k_HasRegisteredDeviceKey = "com.unity.services.push-notifications.has-registered-device";
        const string k_HasRequestedRegistrationKey = "com.unity.services.push-notifications.has-requested-registration";

        public RuntimePlatform RuntimePlatform()
        {
            return Application.platform;
        }

        public bool IsApplicationFocused()
        {
            return Application.isFocused;
        }

        public PushNotificationSettings GetSettings()
        {
            return PushNotificationSettings.GetAssetInstance();
        }

        public bool GetHasRegisteredDevice()
        {
            return PlayerPrefs.GetInt(k_HasRegisteredDeviceKey, 0) != 0;
        }

        public void SetHasRegisteredDevice(bool value)
        {
            SaveFlag(k_HasRegisteredDeviceKey, value);
        }

        public bool GetHasRequestedRegistration()
        {
            return PlayerPrefs.GetInt(k_HasRequestedRegistrationKey, 0) != 0;
        }

        public void SetHasRequestedRegistration()
        {
            SaveFlag(k_HasRequestedRegistrationKey, true);
        }

        // Saved right away: PlayerPrefs are otherwise only written on quit, which Android does not run when it
        // kills a backgrounded app, and the next launch reads these flags.
        static void SaveFlag(string key, bool value)
        {
            var stored = value ? 1 : 0;
            if (PlayerPrefs.HasKey(key) && PlayerPrefs.GetInt(key) == stored)
            {
                return;
            }

            PlayerPrefs.SetInt(key, stored);
            PlayerPrefs.Save();
        }
    }
}
