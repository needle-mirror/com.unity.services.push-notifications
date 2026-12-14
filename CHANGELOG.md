# Changelog
All notable changes to this package will be documented in this file.

The format is based on [Keep a Changelog](http://keepachangelog.com/en/1.0.0/)
and this project adheres to [Semantic Versioning](http://semver.org/spec/v2.0.0.html).

## [5.0.0] - 2026-12-14

### Added
- Added Unity services CLI commands for Push Notifications, available when com.unity.pipeline is installed.
- `OnRemoteNotification` event, which provides the notification `Data` and `WasOpenedByUser`, so you can act on a deep link only when the player opened the notification. The SDK doesn't open the link itself. A notification the player opened before you subscribed is delivered to the first subscriber.
- `RegisterForPushNotificationsAsync()` now also registers the device for the signed-in player, enabling player notifications and campaigns that don't depend on Unity Analytics. A player must be signed in: a token acquired before sign-in is registered once a player signs in, and the device is registered for each player who signs in on it. No call site changes are needed.
- `DeregisterDeviceTokenAsync()`, which stops the signed-in player receiving notifications on this device, for example when they log out. Call it before signing the player out. The player stays deregistered, including after signing back in, until `RegisterForPushNotificationsAsync()` is called or the app is relaunched. Other players who sign in on the device are still registered.
- `HasDeviceToken`, which reports whether a device token is already available, so you can tell whether to prompt for permission.
- Automatic registration on launch: if `RegisterForPushNotificationsAsync()` succeeded on an earlier run and notification permission is still granted, the device token is retrieved and registered without prompting the player. Nothing is registered on launch until the game has called it once, so push stays opt-in. On Android this requires the Firebase settings to be configured.
- Automatic deregistration when the player turns notifications off in the device settings. On the next launch the device is deregistered and, when the Analytics package is installed, removed from Analytics-based push campaigns. Granting permission again registers the device again.

### Changed
- The Analytics package is now optional. When it's installed, push tokens and notification opens are still recorded to Unity Analytics for Analytics-based campaigns.
- Failing to register the device with the backend is logged as a warning instead of thrown, because the device is still registered with the platform. `RegisterForPushNotificationsAsync()` completes once the platform token is available and doesn't wait for the backend. Calling it again retries.
- A notification that launched or reopened the app is now delivered to the first `OnRemoteNotificationReceived` subscriber, or when `RegisterForPushNotificationsAsync()` completes, so it isn't lost if it arrives before you subscribe.
- `OnRemoteNotificationReceived` can be subscribed to until `RegisterForPushNotificationsAsync()` completes successfully, including after the token was retrieved automatically on launch.
- On iOS, `OnRemoteNotificationReceived` now receives every custom key in the notification payload, matching Android. Values arrive as strings.
- On iOS, the `aps-environment` entitlement now matches the manual provisioning profile type when manual signing is used, and otherwise is `development` for Development Builds, instead of always `production`.
- On Android, notifications now use a new default channel with high importance and the default sound, vibration and lights. Upgraded installs keep the previous channel alongside it in the system notification settings.
- On Android, notifications are now handled when the app isn't running.
- The minimum `com.unity.services.core` version is now 1.11.0.

### Fixed
- On iOS, registering for push notifications no longer fails with no device token unless Enable Push Notifications was turned on in the Mobile Notifications settings.
- On Android, tapping a notification while the app is in the background now reaches `OnRemoteNotificationReceived`.
- Opening a notification that brought the app back from the background is now recorded to Analytics as an open instead of a receive.
- On iOS, a notification without an `aps` dictionary no longer throws.
- A non-numeric `_ddId` in a notification payload no longer stops the notification reaching `OnRemoteNotificationReceived`.
- On iOS, when permission is granted but no device token is issued, the error reported by APNs is now surfaced instead of a generic failure.
- On Android, `RegisterForPushNotificationsAsync()` no longer hangs after failing because the Firebase settings are missing.
- On Android, calling `RegisterForPushNotificationsAsync()` again in the same session no longer fails.

### Removed
- `com.unity.services.analytics` is no longer a dependency. Add it to your project to keep recording push events to Unity Analytics. The Push Notification Example sample requires it.
- `IPushNotificationsService.Analytics` and the `IPushNotificationsAnalytics` interface. They have had no effect since 3.0.0; remove any references to them.

## [4.0.1] - 2024-10-16

### Changed
- Bug fix associated with the `registerForPushNotificationsAsync` method hanging for Android devices in some cases.

## [4.0.0] - 2024-09-27

### Changed

- Bumps the unity version to 2021.3
- Updated `com.unity.services.analytics` dependency to 6.0.1

## [4.0.0-pre.1] - 2023-09-05

### Changed

- You can now only subscribe to OnNotificationReceived before calling RegisterForPushNotificationsAsync
  - Once RegisterForPushNotificationsAsync completes, OnNotificationReceived will be invoked if the app was launched from a remote notification
- Updated `com.unity.services.analytics` dependency to 5.0.0
- Updated `com.unity.services.core` dependency to 1.10.1
- Added `com.unity.mobile.notifications` version `2.2.0` as a dependency.

### Fixed

- Behaviour when the app is launched from a push notification is now consistent between iOS and Android (incoming push notification data is broadcast after RegisterForPushNotificationsAsync flow is complete)

## [3.0.1-pre.2] - 2023-08-15

### Fixed

- Bug fix for PushNotificationsService's OnNotificationReceived not being called on IOS
- Bug fix where RegisterForPushNotificationsAsync is stuck when the user disables notification settings.

## [3.0.1-pre.1] - 2023-03-20

### Fixed

- Android SDK Level 33 (Tiramisu) support now available.
  - Added necessary post notification permission to manifest.
  - Package will now ask for permission during initialization if required.
- External Dependency Manager for Unity (EDM4U) and Mobile Dependency Resolver (MDR) support now available. When either is installed:
  - A new `PushSDKDependencies.xml` file is generated for them to use.
  - `InsertPushNotificationDependenciesIntoGradleScript` will not run to prevent duplication from gradle.
- Fixed errors appearing in the Editor Play Mode due to platform specific classes instantiating.

## [3.0.0-pre.1] - 2022-12-16

### Fixed
Fixed a bug preventing the `notificationOpened` event from being sent after opening a notification while the app was fully closed

### Changes

- The following classes have been changed to `internal`:
  - `InsertPushNotificationDependenciesIntoGradleScript`
  - `IOSRichPushNotificationPostProcess`
  - `IOSBasicPushNotificationPostProcess`
  - `PushSettingsProvider`
  - `PushNotificationEditorGameService`
  - `PushNotificationAnalytics`
- Moved `IPushNotificationsAnalytics` to it's own file.
- Change `PushNotificationsService` to use the `IPushNotificationsAnalytics` interface instead of 
directly using the `PushNotificationsAnalytics` class.
- Bumped the Analytics SDK version from `4.0.0-pre.2` to `4.3.0`
- Bumped the Core Package SDK version from `1.2.0` to `1.4.0`
- Dashboard project link now available in settings panel
- Renamed the following fields in `PushNotificationSettings` (Values will be retained):
  - `androidApiKey` -> `firebaseWebApiKey`
  - `androidSenderId` -> `firebaseProjectNumber`
  - `androidApplicationId` -> `firebaseAppID`
  - `androidProjectId` -> `firebaseProjectID`

### Removed
- Removed the deprecated `PushNotifications` class.
- Removed obsolete `PushNotificationSettings` properties.

### Known Issues
- Notifications received while the app is opened will automatically trigger the `notificationOpened` event even before they are opened
- `didLaunch` property sent with `notificationOpened` event not fully accurate
- Devices running Android 13 will not receive notifications until the player grants permission. Permission won’t be requested until the device receives a notification for the first time.

## [2.0.0-pre.2] - 2022-05-09

### Fixed

* Fixed a documentation bug
* Fixed a compile issue that could occur if custom Editor classes were added to a Unity project

## [2.0.0-pre.1] - 2022-05-06

### New Features 

* The default API of the SDK has changed to align with our other UGS packages, and is now available via `PushNotificationsService.Instance` rather than `PushNotifications` as before. The previous API has been kept for backwards compatability, but will be removed in a future release.

### Fixed

* Notifications will be shown as expected when an Android app is completely closed

### Removed

* The deprecated in-code settings API has been removed - the SDK should be configured via the Project Settings UI added in 1.1.0-pre.1

## [1.1.0-pre.2] - 2022-03-16

### Fixed

* Android plugin now uses a named Firebase instance to avoid clashing with any default instances already in the project.

## [1.1.0-pre.1] - 2022-01-21

### New Features

* The package is now configurable in the Project Settings UI. This is the recommended way of configuring the SDK moving forwards. The previous method of providing a configuration to the `RegisterForPushNotificationsAsync` method is now deprecated, although will continue to function for the moment. (Note that if both code and UI settings are provided, the code settings will override the UI settings).
* The dependency on Unity Analytics has been updated to support version 3.0.0 with the new privacy flow. You will need to implement this as described in the Analytics documentation before push notification events will be sent.

### Fixed

* Android plugin now supports Android API versions 16+

## [1.0.0-pre.4] - 2021-08-26

### Fixed

* notificationOpened analytics events will work correctly on Android
* The host Android app will not forceably reboot if opened from background from a notification
* Updated analytics integration so that the userCountry is correctly reported for push events
* Documentation improvements

## [1.0.0-pre.3] - 2021-08-19

### Fixed

* Updated 3rd party code notices

## [1.0.0-pre.2] - 2021-08-17

### New Features

* The package now uses the Core initialisation flow.

### Fixed

* Subsequent updates of the Android token will no longer cause a null pointer exception

## [1.0.0-pre.1] - 2021-08-05

### New Features

* Support for Android devices, including rich push notifications
* A simplified, unified external interface that allows one registration for both platforms

### Fixed

* Notifications now show when app is in the foreground on iOS

## [0.1.0-preview] - 2021-07-27

### New Features

* Support for iOS platform, including rich push notifications
* Push notification analytics - notificationOpened and notificationServices events

### Known Issues

* Android is not currently supported
* Analytics platform is hard coded to "IOS" as this integration is changing in the next release and currently this is the only platform we support
* Analytics country is hard coded to "GB" as this integration is changing in the next release and the currently released Analytics package doesn't provide this API
