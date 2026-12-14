using System;
using System.IO;
using NUnit.Framework;
using Unity.Services.PushNotifications.Editor;
using UnityEditor;

namespace Unity.Services.PushNotifications.Cli.Tests
{
    class PushNotificationsEditorCliCommandsTests
    {
        const string k_ResourcesFolder = "Assets/Resources";
        const string k_AssetPath = k_ResourcesFolder + "/pushNotificationsSettings.asset";
        const string k_MetaPath = k_AssetPath + ".meta";

        bool m_ResourcesExisted;
        string m_BackupAsset;
        string m_BackupMeta;

        [SetUp]
        public void SetUp()
        {
            m_ResourcesExisted = AssetDatabase.IsValidFolder(k_ResourcesFolder);
            if (File.Exists(k_AssetPath))
            {
                m_BackupAsset = File.ReadAllText(k_AssetPath);
                m_BackupMeta = File.ReadAllText(k_MetaPath);
            }

            AssetDatabase.DeleteAsset(k_AssetPath);
        }

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(k_AssetPath);
            if (!m_ResourcesExisted)
            {
                AssetDatabase.DeleteAsset(k_ResourcesFolder);
            }

            if (m_BackupAsset != null)
            {
                File.WriteAllText(k_AssetPath, m_BackupAsset);
                File.WriteAllText(k_MetaPath, m_BackupMeta);
                AssetDatabase.ImportAsset(k_AssetPath, ImportAssetOptions.ForceUpdate);
            }

            m_BackupAsset = null;
            m_BackupMeta = null;
        }

        static PushNotificationsEditorCliCommands.FirebaseSettingsDto SetAll()
        {
            return PushNotificationsEditorCliCommands.SetFirebaseSettings(
                webApiKey: "cli-test-key",
                projectNumber: "cli-test-number",
                appId: "cli-test-app",
                projectId: "cli-test-project");
        }

        static void AssertFields(
            PushNotificationsEditorCliCommands.FirebaseSettingsDto dto,
            string webApiKey, string projectNumber, string appId, string projectId)
        {
            Assert.That(dto.AssetPath, Is.EqualTo(k_AssetPath));
            Assert.That(dto.WebApiKey, Is.EqualTo(webApiKey));
            Assert.That(dto.ProjectNumber, Is.EqualTo(projectNumber));
            Assert.That(dto.AppId, Is.EqualTo(appId));
            Assert.That(dto.ProjectId, Is.EqualTo(projectId));
        }

        [Test]
        public void GetFirebaseSettings_NoAsset_ReturnsEmptyFields_AndCreatesNothing()
        {
            var dto = PushNotificationsEditorCliCommands.GetFirebaseSettings();

            AssertFields(dto, "", "", "", "");
            Assert.That(File.Exists(k_AssetPath), Is.False);
        }

        [Test]
        public void SetFirebaseSettings_NoArgs_Throws_AndCreatesNothing()
        {
            Assert.Throws<ArgumentException>(() => PushNotificationsEditorCliCommands.SetFirebaseSettings());
            Assert.That(File.Exists(k_AssetPath), Is.False);
        }

        [Test]
        public void SetFirebaseSettings_NoAsset_CreatesAssetWithGivenFields()
        {
            var dto = SetAll();

            AssertFields(dto, "cli-test-key", "cli-test-number", "cli-test-app", "cli-test-project");
            var asset = AssetDatabase.LoadAssetAtPath<PushNotificationSettings>(k_AssetPath);
            Assert.That(asset, Is.Not.Null);
            Assert.That(asset.firebaseWebApiKey, Is.EqualTo("cli-test-key"));
            Assert.That(asset.firebaseProjectNumber, Is.EqualTo("cli-test-number"));
            Assert.That(asset.firebaseAppID, Is.EqualTo("cli-test-app"));
            Assert.That(asset.firebaseProjectID, Is.EqualTo("cli-test-project"));
        }

        [Test]
        public void SetFirebaseSettings_OmittedFields_LeftUnchanged()
        {
            SetAll();

            var dto = PushNotificationsEditorCliCommands.SetFirebaseSettings(appId: "cli-test-new-app");

            AssertFields(dto, "cli-test-key", "cli-test-number", "cli-test-new-app", "cli-test-project");
            var asset = AssetDatabase.LoadAssetAtPath<PushNotificationSettings>(k_AssetPath);
            Assert.That(asset.firebaseAppID, Is.EqualTo("cli-test-new-app"));
            Assert.That(asset.firebaseWebApiKey, Is.EqualTo("cli-test-key"));
        }

        [Test]
        public void SetFirebaseSettings_EmptyString_ClearsField()
        {
            SetAll();

            var dto = PushNotificationsEditorCliCommands.SetFirebaseSettings(projectId: "");

            AssertFields(dto, "cli-test-key", "cli-test-number", "cli-test-app", "");
            var asset = AssetDatabase.LoadAssetAtPath<PushNotificationSettings>(k_AssetPath);
            Assert.That(asset.firebaseProjectID, Is.Empty);
        }

        [Test]
        public void SetThenGet_RoundTrips_AndPersistsToDisk()
        {
            SetAll();

            var dto = PushNotificationsEditorCliCommands.GetFirebaseSettings();

            AssertFields(dto, "cli-test-key", "cli-test-number", "cli-test-app", "cli-test-project");
            var onDisk = File.ReadAllText(k_AssetPath);
            StringAssert.Contains("cli-test-key", onDisk);
            StringAssert.Contains("cli-test-number", onDisk);
            StringAssert.Contains("cli-test-app", onDisk);
            StringAssert.Contains("cli-test-project", onDisk);
        }
    }
}
