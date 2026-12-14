using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Unity.Services.PushNotifications
{
    /// <summary>
    /// Interface representing a collection of methods to interact with the Push Notifications service.
    /// </summary>
    public interface IPushNotificationsService
    {
        /// <summary>
        /// Subscribe to this event to be notified when a remote notification is used to launch or reopen the app.
        ///
        /// You must set up event subscriptions before calling RegisterForPushNotificationsAsync.
        ///
        /// A notification that launched or reopened the application before anything subscribed is held, and
        /// delivered on the frame after the first subscription, or once RegisterForPushNotificationsAsync has
        /// completed.
        /// </summary>
        public event Action<Dictionary<string, object>> OnRemoteNotificationReceived;

        /// <summary>
        /// Subscribe to this event to be notified of every remote notification, together with whether the player
        /// opened it. It is raised alongside <see cref="OnRemoteNotificationReceived"/>, with the same data.
        ///
        /// Check <see cref="RemoteNotificationEventArgs.WasOpenedByUser"/> before acting on the data, for example
        /// before opening a <c>deepLinkUrl</c>: it is false for a notification that arrived while the app was
        /// running, and true when the player tapped it to launch or resume the app.
        ///
        /// The same subscription rules as <see cref="OnRemoteNotificationReceived"/> apply. A notification the player
        /// opened before anything subscribed to this event is held, and delivered once on the frame after the first
        /// subscription, or once RegisterForPushNotificationsAsync has completed.
        /// </summary>
        public event Action<RemoteNotificationEventArgs> OnRemoteNotification;

        /// <summary>
        /// Registers for push notifications with the appropriate mechanism for the current platform.
        ///
        /// This method handles the platform specific intricacies of getting a push notification token, registers that
        /// token with the Push Notifications backend so the device can be sent notifications, and records the
        /// appropriate analytics events to Unity Analytics 2 when the Analytics package is installed.
        ///
        /// The Analytics package is optional. If registering the token with the backend fails, a warning is logged and
        /// the exception is not surfaced, because the device is still registered with the platform. Call this method
        /// again to retry the backend registration; the cached token is reused rather than requested again.
        /// </summary>
        /// <returns>(Asynchronously via a Task) The device token as a string.</returns>
        public Task<string> RegisterForPushNotificationsAsync();

        /// <summary>
        /// Removes this device's registration for the currently signed-in player from the Push Notifications
        /// backend so that player stops receiving notifications here.
        ///
        /// Does not sign the player out. When using this method for logout, call it <b>before</b> signing out,
        /// because the backend needs the signed-in player to identify the device record.
        ///
        /// The device token is kept. The device is still registered automatically for any other player who
        /// signs in. For this player it stays deregistered, including after signing out and back in, until
        /// <see cref="RegisterForPushNotificationsAsync"/> is called or the app is launched again.
        ///
        /// Throws if the backend request fails, no player is signed in, or a different player has signed in
        /// by the time the request is sent. The device is left registered in each case.
        /// </summary>
        /// <returns>A Task that completes when the backend request has finished.</returns>
        public Task DeregisterDeviceTokenAsync();

        /// <summary>
        /// Gets a value indicating whether a device token is available.
        ///
        /// This is true if the device has already granted push notification permissions and the token
        /// was automatically retrieved during initialization, or if RegisterForPushNotificationsAsync has been called.
        ///
        /// Use this property to check if you need to prompt the user for push notification permissions.
        /// </summary>
        public bool HasDeviceToken { get; }
    }
}
