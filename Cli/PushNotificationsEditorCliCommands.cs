#if UNITY_PIPELINE_AVAILABLE && UNITY_EDITOR
using System;
using Unity.Pipeline.Commands;
using Unity.Services.PushNotifications.Cli;
using UnityEditor;

namespace Unity.Services.PushNotifications.Editor
{
    /// <summary>
    /// Pipeline CLI commands for the Android (Firebase) settings in
    /// Project Settings > Services > Push Notifications.
    /// Only compiled when the <c>com.unity.pipeline</c> package is present
    /// (gated by the <c>UNITY_PIPELINE_AVAILABLE</c> version define on the asmdef).
    /// </summary>
    static class PushNotificationsEditorCliCommands
    {
        [CliGroupCommand(PushNotificationsCliConstants.Group, "Get the Android (Firebase) settings from Project Settings > Services > Push Notifications", Tags = new[] { PushNotificationsCliConstants.Service, PushNotificationsCliConstants.PushNotifications })]
        public static FirebaseSettingsDto GetFirebaseSettings()
        {
            return FirebaseSettingsDto.From(AssetDatabase.LoadAssetAtPath<PushNotificationSettings>(PushNotificationSettings.fullAssetPath));
        }

        [CliGroupCommand(PushNotificationsCliConstants.Group, "Set the Android (Firebase) settings shown in Project Settings > Services > Push Notifications. Omitted fields are left unchanged; the settings asset is created if missing", Tags = new[] { PushNotificationsCliConstants.Service, PushNotificationsCliConstants.PushNotifications })]
        public static FirebaseSettingsDto SetFirebaseSettings(
            [CliArg("web-api-key", "The Firebase web API key")] string webApiKey = null,
            [CliArg("project-number", "The Firebase project number")] string projectNumber = null,
            [CliArg("app-id", "The Firebase app id")] string appId = null,
            [CliArg("project-id", "The Firebase project id")] string projectId = null)
        {
            if (webApiKey == null && projectNumber == null && appId == null && projectId == null)
            {
                throw new ArgumentException("Provide at least one of web-api-key, project-number, app-id or project-id.");
            }

            var settings = PushSettingsProvider.GetSerializedSettings();
            SetIfProvided(settings, nameof(PushNotificationSettings.firebaseWebApiKey), webApiKey);
            SetIfProvided(settings, nameof(PushNotificationSettings.firebaseProjectNumber), projectNumber);
            SetIfProvided(settings, nameof(PushNotificationSettings.firebaseAppID), appId);
            SetIfProvided(settings, nameof(PushNotificationSettings.firebaseProjectID), projectId);
            if (settings.ApplyModifiedProperties())
            {
                AssetDatabase.SaveAssets();
            }

            return FirebaseSettingsDto.From((PushNotificationSettings)settings.targetObject);
        }

        static void SetIfProvided(SerializedObject settings, string fieldName, string value)
        {
            if (value != null)
            {
                settings.FindProperty(fieldName).stringValue = value;
            }
        }

        public class FirebaseSettingsDto
        {
            public string AssetPath { get; set; }
            public string WebApiKey { get; set; }
            public string ProjectNumber { get; set; }
            public string AppId { get; set; }
            public string ProjectId { get; set; }

            public static FirebaseSettingsDto From(PushNotificationSettings settings)
            {
                return new FirebaseSettingsDto
                {
                    AssetPath = PushNotificationSettings.fullAssetPath,
                    WebApiKey = settings == null ? string.Empty : settings.firebaseWebApiKey ?? string.Empty,
                    ProjectNumber = settings == null ? string.Empty : settings.firebaseProjectNumber ?? string.Empty,
                    AppId = settings == null ? string.Empty : settings.firebaseAppID ?? string.Empty,
                    ProjectId = settings == null ? string.Empty : settings.firebaseProjectID ?? string.Empty
                };
            }
        }
    }
}
#endif
