# Push Notifications SDK documentation
Please consult the full manual on https://docs.unity.com/push-notifications/

## Open a deep link from a notification

A deep link sent with a notification arrives as the `deepLinkUrl` key in the notification data. The SDK doesn't open it. Your game reads the value and decides what to do with it.

Subscribe to `OnRemoteNotification` (SDK 5.0.0 or later). It's raised alongside `OnRemoteNotificationReceived` with the same data, plus `WasOpenedByUser`. That flag is `true` when the player opened the notification, and `false` when it arrived while the app was running. Act on the link only when the player opened the notification.

Subscribe before you call `RegisterForPushNotificationsAsync()`. A notification the player opened to launch the app is held and delivered once to the first subscriber.

The SDK doesn't isolate handlers. If an `OnRemoteNotificationReceived` handler throws, `OnRemoteNotification` isn't raised for that notification, so keep that handler from throwing.

```csharp
PushNotificationsService.Instance.OnRemoteNotification += notification =>
{
    if (!notification.WasOpenedByUser)
    {
        return;
    }

    if (notification.Data.TryGetValue("deepLinkUrl", out var deepLinkUrl))
    {
        // Validate the link, then route to the matching screen in your game.
        Debug.Log($"Open deep link: {deepLinkUrl}");
    }
};
```
