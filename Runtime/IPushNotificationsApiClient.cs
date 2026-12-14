using System.Threading.Tasks;

namespace Unity.Services.PushNotifications
{
    /// <summary>
    /// Abstraction over the Push Notifications backend API client.
    /// Extracted so the service instance can be unit-tested with a mocked client.
    /// </summary>
    internal interface IPushNotificationsApiClient
    {
        /// <summary>
        /// The player the next request will be sent for, or null when no player is signed in. A player ID cached
        /// from an earlier session does not count until it has an access token.
        /// </summary>
        string SignedInPlayerId { get; }

        /// <summary>
        /// Creates or updates the device token for the current player.
        /// </summary>
        /// <param name="deviceToken">The platform push token (1-512 bytes).</param>
        /// <param name="registration">The platform's description of this device.</param>
        Task RegisterDeviceTokenAsync(string deviceToken, DeviceRegistration registration);

        /// <summary>
        /// Deletes the device token for the current player, disabling push notifications for this device.
        /// </summary>
        Task DeleteDeviceTokenAsync();
    }
}
