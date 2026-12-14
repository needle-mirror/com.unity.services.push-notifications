using System.Collections.Generic;

namespace Unity.Services.PushNotifications
{
    /// <summary>
    /// Describes a remote notification raised by <see cref="IPushNotificationsService.OnRemoteNotification"/>.
    /// </summary>
    public readonly struct RemoteNotificationEventArgs
    {
        /// <summary>
        /// The custom data the notification carried, for example a <c>deepLinkUrl</c> key set when the notification was sent.
        /// Values are strings or JSON-parsed values, as for <see cref="IPushNotificationsService.OnRemoteNotificationReceived"/>.
        /// </summary>
        public Dictionary<string, object> Data { get; }

        /// <summary>
        /// True when the player opened the notification, by tapping it to launch or resume the app. False when the
        /// notification was delivered while the app was running.
        /// </summary>
        public bool WasOpenedByUser { get; }

        /// <summary>
        /// Creates the arguments for a remote notification.
        /// </summary>
        /// <param name="data">The custom data the notification carried.</param>
        /// <param name="wasOpenedByUser">Whether the player opened the notification.</param>
        public RemoteNotificationEventArgs(Dictionary<string, object> data, bool wasOpenedByUser)
        {
            Data = data;
            WasOpenedByUser = wasOpenedByUser;
        }
    }
}
