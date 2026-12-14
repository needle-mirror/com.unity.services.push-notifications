using System;
using System.IO;
using System.Security;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.UnityLinker;

namespace Unity.Services.PushNotifications.Editor
{
    class PushAnalyticsLinkFileGenerator : IUnityLinkerProcessor
    {
        int IOrderedCallback.callbackOrder => 0;

        string IUnityLinkerProcessor.GenerateAdditionalLinkXmlFile(BuildReport report, UnityLinkerBuildPipelineData data)
        {
            const string analyticsAssembly = "Unity.Services.Analytics";
            var component = Type.GetType($"Unity.Services.Analytics.Internal.StandardEventServiceComponent, {analyticsAssembly}");
            var recorder = Type.GetType($"Unity.Services.Analytics.AnalyticsServiceInstance, {analyticsAssembly}");
            var recorderField = PushAnalytics.GetRecorderField(component);
            var activityField = PushAnalytics.GetActivityField(recorder);
            if (recorderField == null || activityField == null)
            {
                return null;
            }

            var directory = Path.Combine("Library", "com.unity.services.push-notifications");
            Directory.CreateDirectory(directory);
            var path = Path.GetFullPath(Path.Combine(directory, "link.xml"));

            // Unity ignores link.xml files shipped inside packages, so contribute this file during the build.
            File.WriteAllText(path, $@"<linker>
  <assembly fullname=""{analyticsAssembly}"" ignoreIfMissing=""1"">
    <type fullname=""{component.FullName}"" preserve=""nothing"">
      <field name=""{recorderField.Name}"" />
    </type>
    <type fullname=""{recorder.FullName}"" preserve=""nothing"">
      <field name=""{SecurityElement.Escape(activityField.Name)}"" />
    </type>
  </assembly>
</linker>");
            return path;
        }
    }
}
