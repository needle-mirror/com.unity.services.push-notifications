using System.Linq;
using NUnit.Framework;
using Unity.Pipeline.Commands;

namespace Unity.Services.PushNotifications.Cli.Tests
{
    class PushNotificationsCliRegistrationTests
    {
        const string k_CliAssembly = "Unity.Services.PushNotifications.Cli";
        const string k_Group = "services.pushnotifications";

        [Test]
        public void DiscoverCommands_ListsEveryPushNotificationsCommand()
        {
            var actual = CommandRegistry.DiscoverCommands()
                .Where(command => command.Package == k_CliAssembly)
                .Select(command => (command.Group, command.Name))
                .ToArray();

            CollectionAssert.AreEquivalent(
                new[]
                {
                    (k_Group, "get_firebase_settings"),
                    (k_Group, "set_firebase_settings"),
                },
                actual);
        }
    }
}
