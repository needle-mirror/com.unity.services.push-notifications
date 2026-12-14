#if UNITY_IOS
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS;
using UnityEditor.iOS.Xcode;
using UnityEngine;

namespace Unity.Services.PushNotifications.Editor
{
    internal class IOSBasicPushNotificationPostProcess : MonoBehaviour
    {
        [PostProcessBuild(0)]
        public static void OnPostProcessBuild(BuildTarget buildTarget, String path)
        {
            if (buildTarget != BuildTarget.iOS)
            {
                return;
            }

            string projectPath = PBXProject.GetPBXProjectPath(path);
            PBXProject project = new PBXProject();
            project.ReadFromFile(projectPath);

            string mainTargetGuid = project.GetUnityMainTargetGuid();
            string unityFrameworkGuid = project.GetUnityFrameworkTargetGuid();
            project.AddFrameworkToProject(unityFrameworkGuid, "UserNotifications.framework", true);

            AddCapabilities(project, projectPath, mainTargetGuid, path);
            UpdateInfoPlist(path);
            UpdatePreprocessorFile(path);

            project.WriteToFile(projectPath);
        }

        // Mobile Notifications only registers with APNs when this key is true, and its own post process
        // (order 1) writes it from a project setting that defaults to false, so this has to run after it.
        [PostProcessBuild(10)]
        public static void EnableRemoteNotificationRegistration(BuildTarget buildTarget, String path)
        {
            if (buildTarget != BuildTarget.iOS)
            {
                return;
            }

            string plistPath = path + "/Info.plist";
            PlistDocument plist = new PlistDocument();
            plist.ReadFromFile(plistPath);
            plist.root.SetBoolean(k_AddRemoteNotificationCapabilityKey, true);
            plist.WriteToFile(plistPath);
        }

        internal const string k_AddRemoteNotificationCapabilityKey = "UnityAddRemoteNotificationCapability";

        static void AddCapabilities(PBXProject project, string projectPath, string mainTargetGuid, string buildPath)
        {
            var entitlementsFileName = project.GetBuildPropertyForConfig(mainTargetGuid, "CODE_SIGN_ENTITLEMENTS");
            if (entitlementsFileName == null)
            {
                string bundleIdentifier = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.iOS);
                entitlementsFileName = $"{bundleIdentifier.Substring(bundleIdentifier.LastIndexOf(".") + 1)}.entitlements";

                // Add the entitlements file to the build
                project.AddFile(Path.Combine(buildPath, entitlementsFileName), entitlementsFileName);
                project.AddBuildProperty(mainTargetGuid, "CODE_SIGN_ENTITLEMENTS", entitlementsFileName);
            }

            var capManager = new ProjectCapabilityManager(projectPath, entitlementsFileName, "Unity-iPhone");

            // Only the default for a build signed with this project's settings: exporting with an ad-hoc or
            // App Store profile re-signs it for production. The runtime reads the signed entitlement back from
            // embedded.mobileprovision, so the environment it registers the token under follows either way.
            capManager.AddPushNotifications(UseDevelopmentApnsEnvironment());

            capManager.WriteToFile();
        }

        /*
         * A manual provisioning profile fixes the environment: an entitlement that doesn't match it fails code
         * signing, e.g. a Development Build signed with an ad-hoc or distribution profile.
         */
        static bool UseDevelopmentApnsEnvironment()
        {
            if (!PlayerSettings.iOS.appleEnableAutomaticSigning)
            {
                switch (PlayerSettings.iOS.iOSManualProvisioningProfileType)
                {
                    case ProvisioningProfileType.Development:
                        return true;
                    case ProvisioningProfileType.Distribution:
                        return false;
                }
            }

            return EditorUserBuildSettings.development;
        }

        /*
         * Add the remote notification background mode to the Xcode Info.plist file. Without this, we won't
         * get access to the correct background modes and iOS won't successfully register for remote notifications.
         */
        static void UpdateInfoPlist(string projectPath)
        {
            string plistPath = projectPath + "/Info.plist";
            PlistDocument plist = new PlistDocument();
            plist.ReadFromFile(plistPath);

            PlistElementArray existingBackgroundModes = (PlistElementArray)plist.root["UIBackgroundModes"] ?? plist.root.CreateArray("UIBackgroundModes");
            existingBackgroundModes.AddString("remote-notification");

            plist.WriteToFile(plistPath);
        }

        /*
         * Update the preprocessor file to ensure Unity sends us registration callbacks when we register for remote notifications.
         * If we don't do this, we are able to register, but we can't get access to the token in the native plugin to pass back
         * to Unity.
         */
        static void UpdatePreprocessorFile(string projectPath)
        {
            string preprocessorPath = projectPath + "/Classes/Preprocessor.h";
            var preprocessor = File.ReadAllText(preprocessorPath);
            preprocessor = preprocessor.Replace("UNITY_USES_REMOTE_NOTIFICATIONS 0", "UNITY_USES_REMOTE_NOTIFICATIONS 1");
            File.WriteAllText(preprocessorPath, preprocessor);
        }
    }
}
#endif
