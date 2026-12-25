# Changelog

All notable changes to this package will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [2.1.4] - 2026-12-25

**Fixed**:
- Native alert callbacks and dismissal affect only the alert that originated them. Replacing an alert cancels its pending wait.
- Dismissing an Android alert without choosing a button cancels its pending wait.

## [2.1.3] - 2026-12-25

**Fixed**:
- Sample headers and bottom tabs stay inside the device safe area on all four screens.
- Dragging with the mouse scrolls sample content continuously and leaves the tabs clickable after release.

## [2.1.2] - 2026-12-24

**Fixed**:
- Native alert simulations display in the Unity Editor Device Simulator on first open and after dismissal. Game input works again when the alert closes.

**Docs**:
- Clarified how to enable the Input System and restart the Editor before trying the quick start.

## [2.1.1] - 2026-12-24

**Fixed**:
- Notifications scheduled by an opened-notification listener survive foreground restoration and can be delivered when the app next backgrounds.
- Pending notifications retain their delivery times, payloads, and badge values after a save-and-restore cycle.
- iOS builds link AppTrackingTransparency for the native tracking authorization bridge.

**Docs**:
- Updated the first example with a visible Editor alert, service disposal, and haptics upgrade guidance.

## [2.1.0] - 2026-11-30

**New**:
- **Haptics**: Added `HapticPreset.QuickImpactHeavy`, a full-strength 80 ms impact for punchy one-shots that should end sooner than `ImpactHeavy`. iOS plays the heavy UIKit impact, which has no length.
- **Haptics**: Added `HapticPreset.Explosion`, a 240 ms blast that decays quadratically from full strength to 16%. iOS plays it through Core Haptics and falls back to the heavy impact on hardware without it.
- **Haptics**: Added `IHapticsService.PlayPreset(preset, intensityScale)` to play a one-shot at a fraction of its strength, such as attenuating feedback by distance. A zero scale plays nothing and keeps the active haptic.
- **Haptics**: Added optional `IContinuousHapticsService.SetContinuousIntensity(intensity01)` for sustained vibration whose amplitude can be adjusted in place (`0` stops playback; supported on iOS Core Haptics and Android vibrators with amplitude control).

**Changed**:
- **Breaking**: `IHapticsService` gained `PlayPreset(HapticPreset, float)`. Custom implementations and mocks must add it.
- iOS builds link `CoreHaptics.framework` for the haptics bridge.

**Fixed**:
- iOS builds enable Objective-C exceptions for the native haptics cancellation guard, preventing Xcode archive compilation failures.
- iOS haptic cancellation no longer crashes when the system has stopped the Core Haptics engine after backgrounding or idle shutdown.

## [2.0.0] - 2026-10-22

**New**:
- **Game Platform**: Added opt-in `GamePlatformServices` (`IGamePlatformServices`) for Game Center and Google Play Games Services v2: sign-in, leaderboards, achievements and their native UIs, with `PlatformId` to keep per-platform ids in one value. Enable it with the `Game Center` toggle and the `Play Games Project Id` in the Mobile Services Config; the build then adds the entitlement, or the SDK and manifest entries.
- **Cloud Save**: Added `IGamePlatformServices.CloudSave` (`ICloudSaveService`) for slot-based saves on Game Center saved games and Google Play Games saved games, with `MostRecent` or `Manual` conflict resolution and typed `CloudSaveException` failures. The `Cloud Save` config toggle adds the iCloud Documents capability on iOS.
- **Permissions**: Added `PermissionStatus.Limited` for partial access (selected photos, provisional notifications, approximate location, foreground-only location) and `DeviceService.OpenAppSettings()` to send the player to the OS Settings page after a denial.
- **Media**: Added `NativeMediaService.SaveToGalleryAsync` to save an image or video to the device gallery and `PickImageAsync` to pick an image with the system picker, both without asking for the Photos permission. Android uses the new `Include Media Picker` and `Write External Storage Legacy` config toggles; iOS gallery saving needs a `PhotoLibraryAddOnly` usage description.
- **Native UI**: Added `NativeUiService.OpenInAppBrowser` for web pages in `SFSafariViewController` or Chrome Custom Tabs (the build adds `androidx.browser` unless `Include Custom Tabs Dependency` is turned off), and `ShareScreenshotAsync` to share the current frame.
- **Notifications**: Added `IGameNotification.Data` and `NotificationBuilder.Data` for a payload such as a deep-link URI, `INotificationService.OnNotificationOpened` for taps while the app runs, and `TryGetLaunchNotification` for the notification that started the app.
- **App Shortcuts**: Added `DeviceService.SetShortcuts` and `ClearShortcuts` for home-screen quick actions whose taps arrive through `IDeepLinkService`, including as the cold-start link.
- **Background Tasks**: Added `IDeviceService.BackgroundTasks` (`IBackgroundTaskService`) to finish short work when the app moves to the background on iOS; it is a pass-through on Android.
- **Store Links**: Added `DeviceService.OpenStorePage` to open the App Store or Google Play page, optionally the iOS write-review sheet.
- **Deep Links**: Android intent-filter registrations can set `AutoVerify` so https links open as verified App Links.
- **Mobile Services Config**: The Inspector is grouped by feature and each section lists the native build entries it adds. New Android manifest toggles cover coarse and background location, legacy storage access, the share FileProvider and the media picker.
- **Haptics**: Added an `Enable Haptics Debug Logs` config toggle; Editor haptics logs are disabled by default.

**Changed**:
- **Breaking**: `IGameNotification`, `INotificationService`, `INativeUiService` and `IDeviceService` gained members, and the `DeviceService` injection constructor takes an `IBackgroundTaskService`. Custom implementations and mocks must add them.
- iOS builds compile only the permission code whose usage description is declared, so a game that never requests location, camera, microphone or photos no longer references those APIs. `Manage Native Build Manually` compiles every permission group.
- The package depends on the built-in `com.unity.modules.screencapture` and `com.unity.modules.imageconversion` modules.

**Fixed**:
- Android permissions now request precise and approximate location together, request background location separately, report `Denied` after a refusal, use the correct permissions below API 33, and no longer prompt for storage just to save to the gallery.
- Android image sharing works on Android 7+ through a package FileProvider (enable `Include Share FileProvider`); previously it used a `file://` URI the OS rejects.
- iOS notification status checks no longer block the main thread, and location permission delegates are released after delivery.
- Declared the iOS framework dependencies of the native bridges so a generated Xcode project links.
- Retained the Android activity and review manager Java references until the async `requestReviewFlow` callback completes, preventing a `NullReferenceException` in `launchReviewFlow`.

**Removed**:
- Removed `ISafeAreaService`, `SafeAreaService`, and the `SafeAreaContainer` UI Toolkit element; `IDeviceService` no longer exposes a `SafeArea` child and `EditorPlatformSimulator` no longer exposes safe-area overrides. For safe-area UI padding, use `com.gamelovers.uiservice` (`SafeAreaPanelView`/`SafeAreaContainer`).

**Docs**:
- The root README is now the documentation index and lists common issues. `docs/build-pipeline.md` is now `docs/build-configuration.md`, `docs/explorer.md` is now `docs/device-simulator.md`, and `docs/README.md` is removed.

**Migration**:
- Replace `IDeviceService.SafeArea` and `SafeAreaContainer` with `com.gamelovers.uiservice` `SafeAreaPanelView`/`SafeAreaContainer`.
- Add `Data`, `OnNotificationOpened`, `TryGetLaunchNotification`, `BackgroundTasks` and the new `INativeUiService` methods to custom implementations and mocks, and pass an `IBackgroundTaskService` to the `DeviceService` constructor.
- Treat `PermissionStatus.Limited` as usable access in code that switches on `PermissionStatus`.
- On iOS, declare a usage description in the Mobile Services Config for every permission the game requests; undeclared groups are no longer compiled in.
- `AccessFineLocation` now also declares `ACCESS_COARSE_LOCATION`, which Android 12+ requires; add `AccessBackgroundLocation` for `AppPermission.LocationAlways`.

## [1.2.0] - 2026-08-14

**New**:
- Added `ShowAlertPopUpAsync`, which returns the selected button index through Unity's `Awaitable` API.

**Fixed**:
- Alert button callbacks now return through `Awaitable.MainThreadAsync` before invoking consumer code.

## [1.1.0] - 2026-08-13

**New**:
- Added non-dismissible alerts for blocking application flows and programmatic alert dismissal without invoking a button callback.
- Runtime alert calls now render an interactive platform-shaped mock in the Editor Game view without requiring the Device Simulator window.

**Changed**:
- Declared Unity 6000.0 as the package minimum and documented 6000.0.x, 6000.3.x, and 6000.5.x as compatibility reference streams.
- Moved the keep-awake convenience API to the static `DeviceService.KeepAwake` property and removed the redundant `IScreenWakeService` / `ScreenWakeService` child service.
- Alerts now require one to three buttons with unique labels and styles so iOS and Android resolve the same action.

**Fixed**:
- Android alerts are created and shown on the Android UI thread, retain callback proxies until dismissal, and tolerate buttons with no callback.

## [1.0.1] - 2026-08-12

**Fixed**:
- Starting a new preset or custom haptic now stops any active output before playback begins.

## [1.0.0] - 2026-08-10

**New**:
- Initial release of the consolidated **Mobile Services** package.
- **Native UI**: Alerts, action sheets, and toasts for iOS and Android, plus OS review requests and share sheets for text, URLs, and images.
- **Notifications**: Local notification scheduling and management with channels, queueing, and the fluent `Schedule().In(...).Title(...).Body(...).Channel(...).Send()` builder.
- **Gestures**: Enhanced Touch swipe and tap detection with velocity and consistency tracking.
- **iOS Audio Session**: Override the iOS silent switch so audio can keep playing.
- **Haptics**: Zero-dependency cross-platform haptic feedback with nine presets, custom intensity, and time-bounded looping.
- **Device**: The `Device` umbrella service exposes safe area, screen wake, battery and low-power mode, iOS audio session, permissions, App Tracking Transparency, and deep links.
- **Permissions**: Unified iOS and Android runtime permissions for Camera, Microphone, Location, Photo Library, Notifications, and multi-permission async requests.
- **App Tracking Transparency**: An iOS 14.5+ `ATTrackingManager` bridge with no dependency on `com.unity.ads.ios-support`.
- **Deep Links**: An `Application.deepLinkActivated` wrapper with cold-start link queueing for the first subscriber. Added typed deep-link configuration with semantic deduplication, explicit persisted/effective-config resolution, fail-fast malformed enabled settings, warning-only scanner mismatches, and no-op behavior when no persisted config or temporary context exists.
- **Deep Link Router**: Route patterns over `IDeepLinkService` with captured parameters such as `/promo/:id`.
- **Mobile Service umbrella**: `IMobileService` provides one DI registration for Native UI, Notifications, Haptics, and Device services.
- **Native UI instance interface**: `INativeUiService` and `NativeUiServiceInstance` support mockable consumer code.
- **Device Simulator Plugin**: An embedded Unity Device Simulator panel provides platform-shaped native UI mocks, live diagnostics, and a per-preset haptic envelope graph.
- **Mobile Services Config asset**: Configure localized permission descriptions, capability toggles, Android manifest opt-ins, and Play In-App Review Gradle setup from `Tools > GameLovers > Mobile Services > Select Mobile Services Config`.
- **Build Postprocessor**: Automatically inject iOS usage descriptions and entitlements, Android manifest entries, and the Play In-App Review Gradle dependency, with validation for missing configuration.
- **Samples**: Added one importable **Mobile Services Samples** bundle containing independently playable Playground, Haptics Palette, Notifications Scheduler, and Deep Link Router scenes.
- **Documentation**: Added subsystem references and editor-tooling guides for the Device Simulator and build pipeline.

**Changed**:
- Consolidated the package under the `com.gamelovers.mobileservices` package name, `GameLovers.MobileServices.*` namespaces, and `GameLovers.MobileServices` assembly.
- Updated the package baseline to Unity 6 and documented the supported 6000.5.7f1, 6000.3.21f1, and 6000.0.81f1 validation editors.

**Fixed**:
- Fixed persisted notifications so nullable IDs, badge numbers, and delivery times survive background/foreground rescheduling.
- Fixed local notification delivered and expired events so subscribers added after service construction receive callbacks.
- Fixed editor notification scheduling so generated notifications appear in the pending collection.

**Removed**:
- Removed legacy tap detection; use the Unity Input System's `TapInteraction` instead.
- Removed gamepad input management; configure gamepad input through the Unity Input System.

**Migration**:
This package consolidates three previously separate packages:
- `com.gamelovers.nativeui` (v0.2.5) → `GameLovers.MobileServices.NativeUi`
- `com.gamelovers.notificationservice` (v0.1.7) → `GameLovers.MobileServices.Notifications`
- `com.gamelovers.inputextensions` (v0.1.0-preview.4, swipe detection only) → `GameLovers.MobileServices.Gestures`
- `AlertButtonStyle.Positive` → `AlertButtonStyle.Destructive`; `AlertButtonStyle.Negative` → `AlertButtonStyle.Cancel`.

## [0.2.5] - 2021-01-15

**Fixed**:
- Fixed crash when showing Alert buttons on the editor

## [0.2.4] - 2020-09-24

**Fixed**:
- Fixed compiler warning for not using native code

## [0.2.3] - 2020-08-12

**Fixed**:
- Fixed build errors

## [0.2.2] - 2020-08-12

**Fixed**:
- Fixed UI working on the editor

## [0.2.1] - 2020-08-03

**Fixed**:
- Fixed build error

## [0.2.0] - 2020-08-02

**Changed**:
- Removed the show rate the game pop up. From now one use the Unity direct message or Google Play package

## [0.1.4] - 2020-08-02

**Fixed**:
- Package now working properly on Android

## [0.1.3] - 2020-08-02

**Fixed**:
- Package now working properly on Android

## [0.1.2] - 2020-08-02

**Fixed**:
- Package now working properly on Android

## [0.1.1] - 2020-07-31

**Fixed**:
- Package now working properly on iOS

## [0.1.0] - 2020-07-30

- Initial submission for package distribution
