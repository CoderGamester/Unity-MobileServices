using System;
#if UNITY_ANDROID
using System.Collections.Generic;
#endif
using System.IO;
using UnityEngine;

// ReSharper disable once CheckNamespace

namespace GameLovers.MobileServices.NativeUi
{
	/// <summary>
	/// The OS button styles an alert can use, in iOS's vocabulary.
	/// </summary>
	public enum AlertButtonStyle
	{
		Default,
		Destructive,
		Cancel
	}

	/// <summary>
	/// One alert button: its label, its OS style, and the callback fired when the user picks it.
	/// </summary>
	public struct AlertButton
	{
		public string Text;
		public AlertButtonStyle Style;
		public Action Callback;
	}

	/// <summary>
	/// This service provides the functionality to call native UI screens
	/// </summary>
	public static class NativeUiService
	{
		/// <summary>Authority suffix of the package FileProvider the Android build postprocessor declares.</summary>
		internal const string AndroidShareProviderAuthoritySuffix = ".gamelovers.fileprovider";

		private const string ScreenshotFileName = "gamelovers-share-screenshot.png";
#if UNITY_IOS
		private const int DismissedButtonIndex = -1;
#endif

		private static readonly object _alertLock = new object();
		private static long _lastAlertId;
		private static AlertRequest _currentAlert;

#if UNITY_IOS
		private static readonly AlertButtonDelegate _alertButtonCallback = AlertButtonCallback;
#elif UNITY_ANDROID
		private static AndroidAlertPresentation _androidAlert;
#endif

#if UNITY_EDITOR
		internal static Action<bool, bool, string, string, AlertButton[]> EditorShowAlertOverride;
		internal static Action EditorDismissAlertOverride;
		internal static System.Action EditorRequestReviewOverride;
#endif

		/// <summary>
		/// Shows an alert native OS message popup with the given <paramref name="title"/>, <paramref name="message"/>
		/// and the <paramref name="buttons"/> ordered from left to right.
		/// If on iOS device, it can be set the pop up to be visible as an alert sheet depending on the
		/// given <paramref name="isAlertSheet"/>
		/// </summary>
		/// <exception cref="SystemException">
		/// Thrown if the current platform is not iOS nor Android
		/// </exception>
		public static void ShowAlertPopUp(bool isAlertSheet, string title, string message, params AlertButton[] buttons)
			=> ShowAlertPopUp(isAlertSheet, true, title, message, buttons);

		/// <summary>
		/// Shows an alert native OS message popup and controls whether it can be dismissed without
		/// choosing a button.
		/// </summary>
		/// <remarks>
		/// A non-dismissible alert must use alert style, not action-sheet style. Alerts support one
		/// to three buttons with unique labels and styles so the same descriptors map safely on iOS
		/// and Android. Call this API from Unity's main thread; button callbacks return there before
		/// invocation.
		/// </remarks>
		public static void ShowAlertPopUp(
			bool isAlertSheet,
			bool isDismissible,
			string title,
			string message,
			params AlertButton[] buttons)
		{
			ValidateAlert(isAlertSheet, isDismissible, buttons);
			ObserveLegacyAlert(BeginAlert(isAlertSheet, isDismissible, title, message, buttons));
		}

		/// <summary>
		/// Shows an alert and completes with the selected button index on Unity's main thread.
		/// </summary>
		/// <remarks>
		/// Call from Unity's main thread and await the returned value once. Existing button callbacks
		/// still run before the result is returned. Dismissing or replacing the alert cancels the await.
		/// </remarks>
		/// <param name="isAlertSheet">Whether iOS presents an action sheet instead of an alert.</param>
		/// <param name="isDismissible">Whether the alert can close without selecting a button.</param>
		/// <param name="title">Alert title.</param>
		/// <param name="message">Alert message.</param>
		/// <param name="buttons">Ordered alert actions.</param>
		/// <returns>An awaitable containing the selected zero-based button index.</returns>
		public static Awaitable<int> ShowAlertPopUpAsync(
			bool isAlertSheet,
			bool isDismissible,
			string title,
			string message,
			params AlertButton[] buttons)
		{
			ValidateAlert(isAlertSheet, isDismissible, buttons);
			return BeginAlert(isAlertSheet, isDismissible, title, message, buttons);
		}

		/// <summary>
		/// Shows a toast native OS message popup with the given <paramref name="message"/>.
		/// This toast will be available on the screen for 3.5sec or 2sec depending
		/// on the given <paramref name="isLongDuration"/> information
		/// </summary>
		/// <exception cref="SystemException">
		/// Thrown if the current platform is not iOS nor Android
		/// </exception>
		public static void ShowToastMessage(string message, bool isLongDuration)
		{
#if UNITY_EDITOR
			Debug.Log($"Show Toast message is not available in the editor and was triggered with: {message}");
#elif UNITY_IOS
			ToastMessage(message, isLongDuration);
#elif UNITY_ANDROID
			using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
			using (var unityActivity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
			using (var toastClass = new AndroidJavaClass("android.widget.Toast"))
			{
				var duration = isLongDuration ? toastClass.GetStatic<int>("LENGTH_LONG") : toastClass.GetStatic<int>("LENGTH_SHORT");
				var toast = toastClass.CallStatic<AndroidJavaObject>("makeText", unityActivity, message, duration);

				toast.Call("show");

				toast.Dispose();
			}
#else
			throw new SystemException("Show a Toast message is only available for iOS and Android platforms");
#endif
		}

		/// <summary>
		/// Dismisses the currently presented alert without invoking a button callback.
		/// </summary>
		public static void DismissAlertPopUp()
		{
#if UNITY_EDITOR
			var dismissed = CancelCurrentAlert();
			if (dismissed == null || IsLatestAlert(dismissed.Id))
			{
				EditorDismissAlertOverride?.Invoke();
			}
#elif UNITY_IOS || UNITY_ANDROID
			var dismissed = CancelCurrentAlert();
			if (dismissed == null)
			{
				return;
			}

#if UNITY_IOS
			DismissAlert(dismissed.Id);
#else
			DismissAlertAndroid(dismissed.Id);
#endif
#else
			CancelCurrentAlert();
#endif
		}

		/// <summary>
		/// Requests an OS-mediated app rating prompt. iOS uses <c>SKStoreReviewController</c>; Android uses
		/// the Play In-App Review API. Both platforms throttle requests internally, so calling this
		/// frequently does NOT spam the user — the OS decides whether to actually show the prompt.
		/// On Editor / unsupported platforms this is a safe no-op.
		/// </summary>
		/// <remarks>
		/// Fire-and-forget: neither platform exposes a "was actually shown" signal (the OS may silently
		/// suppress the prompt under its own throttling quota — that is normal and is NOT an error).
		/// Because there is no success callback, this logs when the prompt is requested. When the
		/// platform DOES surface an error (Android's Play flow cannot run — Play Core library missing,
		/// the request flow failed, or launch threw), it is logged as a warning / error.
		/// On Android the Play In-App Review library is auto-injected at build time by
		/// <c>MobileServicesBuildPostprocessor</c> (Tools &gt; GameLovers &gt; Mobile Services &gt; Select Mobile Services Config).
		/// If you opt out of that injection you must add it yourself to <c>mainTemplate.gradle</c>:
		/// <c>implementation 'com.google.android.play:review:2.0.2'</c> (or newer). This never throws.
		/// </remarks>
		public static void RequestReview()
		{
#if UNITY_EDITOR
			if (EditorRequestReviewOverride != null)
			{
				EditorRequestReviewOverride.Invoke();
			}
			else
			{
				Debug.Log("[GameLovers.MobileServices] RequestReview() is a no-op in the editor unless the Mobile Services Device Simulator is enabled.");
			}
#elif UNITY_IOS
			// SKStoreReviewController gives no success/error callback — log that we requested it.
			Debug.Log("[GameLovers.MobileServices] Requested App Store review prompt (SKStoreReviewController). The OS decides whether to actually show it; there is no callback.");
			RequestReviewNative();
#elif UNITY_ANDROID
			RequestReviewAndroid();
#endif
		}

		/// <summary>
		/// Opens the OS share sheet with the given content. Any combination of <paramref name="text"/>,
		/// <paramref name="url"/>, and <paramref name="imagePath"/> may be supplied; nulls are skipped.
		/// <paramref name="imagePath"/> must be an absolute filesystem path. <paramref name="title"/> is
		/// used as the chooser title (Android) and is ignored on iOS.
		/// On Android, sharing an image needs the package FileProvider that the Mobile Services Config's
		/// <c>Include Share FileProvider</c> toggle declares; without it only the text is shared.
		/// On Editor / unsupported platforms this is a safe no-op.
		/// </summary>
		public static void Share(string text, string url = null, string imagePath = null, string title = null)
		{
#if UNITY_EDITOR
			Debug.Log($"Share is not available in the editor (text='{text}', url='{url}', imagePath='{imagePath}').");
#elif UNITY_IOS
			ShareNative(text ?? string.Empty, url ?? string.Empty, imagePath ?? string.Empty);
#elif UNITY_ANDROID
			ShareAndroid(text, url, imagePath, title);
#endif
		}

		/// <summary>
		/// Opens a web page in an in-app browser sheet over the game: <c>SFSafariViewController</c> on iOS and Chrome Custom
		/// Tabs on Android. Use it for terms of service, patch notes or a survey, where the player should return to the game
		/// with one tap.
		/// </summary>
		/// <remarks>
		/// Only http and https addresses are accepted; anything else is logged and ignored. On Android the sheet needs the
		/// <c>androidx.browser</c> library, which the build adds unless <c>Include Custom Tabs Dependency</c> is turned off;
		/// without it, and on other platforms, the page opens in the external browser instead.
		/// </remarks>
		public static void OpenInAppBrowser(string url)
		{
			if (!IsWebUrl(url))
			{
				Debug.LogWarning($"[GameLovers.MobileServices] OpenInAppBrowser needs an absolute http or https URL, got '{url}'.");
				return;
			}

#if UNITY_IOS && !UNITY_EDITOR
			OpenInAppBrowserNative(url);
#elif UNITY_ANDROID && !UNITY_EDITOR
			OpenInAppBrowserAndroid(url);
#else
			Application.OpenURL(url);
#endif
		}

		/// <summary>
		/// Captures the current frame and opens the OS share sheet with it. Any of <paramref name="text"/>,
		/// <paramref name="url"/> and <paramref name="title"/> may be null. The capture happens at the end of the
		/// frame, so it includes everything the player currently sees.
		/// </summary>
		public static async Awaitable ShareScreenshotAsync(string text = null, string url = null, string title = null)
		{
			await Awaitable.EndOfFrameAsync();
			var texture = ScreenCapture.CaptureScreenshotAsTexture();
			string path;
			try
			{
				path = Path.Combine(Application.temporaryCachePath, ScreenshotFileName);
				File.WriteAllBytes(path, texture.EncodeToPNG());
			}
			finally
			{
				UnityEngine.Object.Destroy(texture);
			}

			Share(text, url, path, title);
		}

		/// <summary>True for an absolute http or https URL, the only kind an in-app browser can show.</summary>
		internal static bool IsWebUrl(string url) =>
			Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

		/// <summary>The MIME type for a shared image file, falling back to any image type.</summary>
		internal static string GetImageMimeType(string imagePath)
		{
			var extension = Path.GetExtension(imagePath ?? string.Empty).ToLowerInvariant();
			switch (extension)
			{
				case ".png": return "image/png";
				case ".jpg":
				case ".jpeg": return "image/jpeg";
				case ".gif": return "image/gif";
				case ".webp": return "image/webp";
				default: return "image/*";
			}
		}

#if UNITY_EDITOR
		private static AlertButton[] BuildSelectionButtons(AlertRequest request)
		{
			var selectionButtons = new AlertButton[request.Buttons.Length];
			for (var i = 0; i < selectionButtons.Length; i++)
			{
				var buttonIndex = i;
				selectionButtons[i] = request.Buttons[i];
				selectionButtons[i].Callback = () => CompleteAlert(request.Id, buttonIndex);
			}

			return selectionButtons;
		}
#endif

		private static Awaitable<int> BeginAlert(
			bool isAlertSheet,
			bool isDismissible,
			string title,
			string message,
			AlertButton[] buttons)
		{
			var request = ReplaceCurrentAlert(buttons);

			try
			{
				if (IsCurrentAlert(request.Id))
				{
					ShowAlertPopUpCore(isAlertSheet, isDismissible, title, message, request);
				}
			}
			catch
			{
				TakeCurrentAlert(request.Id);
				throw;
			}

			return CompleteAlertAsync(request);
		}

		private static async Awaitable<int> CompleteAlertAsync(AlertRequest request)
		{
			int selectedIndex;
			try
			{
				selectedIndex = await request.Completion.Awaitable;
			}
			finally
			{
				await Awaitable.MainThreadAsync();
			}

			request.Buttons[selectedIndex].Callback?.Invoke();
			return selectedIndex;
		}

		private static void ShowAlertPopUpCore(
			bool isAlertSheet,
			bool isDismissible,
			string title,
			string message,
			AlertRequest request)
		{
#if UNITY_EDITOR
			if (EditorShowAlertOverride != null)
			{
				EditorShowAlertOverride.Invoke(isAlertSheet, isDismissible, title, message, BuildSelectionButtons(request));
			}
			else
			{
				Debug.Log($"Show Alert Pop Up is not available in the editor and was triggered with: {title} - {message}");
			}
#elif UNITY_IOS
			var buttons = request.Buttons;
			var buttonsText = new string[buttons.Length];
			var buttonsStyle = new int[buttons.Length];

			for (var i = 0; i < buttons.Length; i++)
			{
				buttonsText[i] = buttons[i].Text;
				buttonsStyle[i] = (int)buttons[i].Style;
			}

			AlertMessage(request.Id, isAlertSheet, title, message, buttonsText, buttonsStyle, buttons.Length, _alertButtonCallback);
#elif UNITY_ANDROID
			ShowAlertAndroid(isDismissible, title, message, request);
#else
			throw new SystemException("Show an alert Pop Up is only available for iOS and Android platforms");
#endif
		}

		private static async void ObserveLegacyAlert(Awaitable<int> alert)
		{
			try
			{
				await alert;
			}
			catch (OperationCanceledException)
			{
			}
		}

		private static AlertRequest ReplaceCurrentAlert(AlertButton[] buttons)
		{
			AlertRequest request;
			AlertRequest previous;
			lock (_alertLock)
			{
				request = new AlertRequest(checked(++_lastAlertId), buttons);
				previous = _currentAlert;
				_currentAlert = request;
			}

			previous?.Completion.TrySetCanceled();
			return request;
		}

		private static bool IsCurrentAlert(long requestId)
		{
			lock (_alertLock)
			{
				return _currentAlert?.Id == requestId;
			}
		}

#if UNITY_EDITOR
		private static bool IsLatestAlert(long requestId)
		{
			lock (_alertLock)
			{
				return _lastAlertId == requestId;
			}
		}
#endif

		private static void CompleteAlert(long requestId, int buttonIndex, Action dismiss = null)
		{
			var selected = TakeCurrentAlert(requestId, buttonIndex);
			if (selected == null)
			{
				return;
			}

			try
			{
				dismiss?.Invoke();
			}
			finally
			{
				selected.Completion.TrySetResult(buttonIndex);
			}
		}

		private static AlertRequest TakeCurrentAlert(long? requestId = null, int? selectedIndex = null)
		{
			lock (_alertLock)
			{
				var request = _currentAlert;
				if (request == null || (requestId.HasValue && request.Id != requestId.Value))
				{
					return null;
				}

				if (selectedIndex.HasValue && (uint)selectedIndex.Value >= (uint)request.Buttons.Length)
				{
					return null;
				}

				_currentAlert = null;
				return request;
			}
		}

		private static AlertRequest CancelCurrentAlert()
		{
			var request = TakeCurrentAlert();
			request?.Completion.TrySetCanceled();
			return request;
		}

		private static void ValidateAlert(bool isAlertSheet, bool isDismissible, AlertButton[] buttons)
		{
			if (!isDismissible && isAlertSheet)
			{
				throw new ArgumentException("A non-dismissible alert cannot use action-sheet style.", nameof(isAlertSheet));
			}
			if (buttons == null || buttons.Length == 0 || buttons.Length > 3)
			{
				throw new ArgumentException("Alerts require between one and three buttons.", nameof(buttons));
			}

			for (var i = 0; i < buttons.Length; i++)
			{
				if (string.IsNullOrWhiteSpace(buttons[i].Text))
				{
					throw new ArgumentException("Alert button text cannot be empty.", nameof(buttons));
				}

				for (var j = i + 1; j < buttons.Length; j++)
				{
					if (buttons[i].Text == buttons[j].Text)
					{
						throw new ArgumentException("Alert button text must be unique.", nameof(buttons));
					}
					if (buttons[i].Style == buttons[j].Style)
					{
						throw new ArgumentException("Alert button styles must be unique.", nameof(buttons));
					}
				}
			}
		}

#if UNITY_ANDROID
		private static void DismissAlertAndroid(long requestId)
		{
			RunOnAndroidUiThread(activity =>
			{
				var presentation = _androidAlert;
				if (presentation != null && presentation.RequestId <= requestId)
				{
					DismissAndroidAlert(presentation);
				}
			});
		}

		private static void ShowAlertAndroid(
			bool isDismissible,
			string title,
			string message,
			AlertRequest request)
		{
			RunOnAndroidUiThread(activity =>
			{
				if (!IsCurrentAlert(request.Id))
				{
					return;
				}

				AndroidAlertPresentation presentation = null;
				try
				{
					if (_androidAlert != null)
					{
						DismissAndroidAlert(_androidAlert);
					}

					using var builder = new AndroidJavaObject("android.app.AlertDialog$Builder", activity);
					var dialog = builder.Call<AndroidJavaObject>("create");
					presentation = new AndroidAlertPresentation(request.Id, dialog);
					_androidAlert = presentation;
					dialog.Call("setTitle", title);
					dialog.Call("setMessage", message);
					dialog.Call("setCancelable", isDismissible);
					dialog.Call("setCanceledOnTouchOutside", isDismissible);

					for (var i = 0; i < request.Buttons.Length; i++)
					{
						var button = request.Buttons[i];
						var callback = new AndroidButtonCallback(request.Id, i);
						presentation.Callbacks.Add(callback);
						dialog.Call("setButton", ConvertToAndroidStyle(button.Style), button.Text, callback);
					}

					var dismissCallback = new AndroidDismissCallback(presentation);
					presentation.Callbacks.Add(dismissCallback);
					dialog.Call("setOnDismissListener", dismissCallback);
					if (IsCurrentAlert(request.Id))
					{
						dialog.Call("show");
					}
					else
					{
						ReleaseAndroidAlert(presentation);
					}
				}
				catch (Exception exception)
				{
					if (presentation != null)
					{
						ReleaseAndroidAlert(presentation);
					}

					TakeCurrentAlert(request.Id)?.Completion.TrySetException(exception);
				}
			});
		}

		private static void RunOnAndroidUiThread(Action<AndroidJavaObject> action)
		{
			using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
			var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
			try
			{
				activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
				{
					using (activity)
					{
						action(activity);
					}
				}));
			}
			catch
			{
				activity.Dispose();
				throw;
			}
		}

		private static void DismissAndroidAlert(AndroidAlertPresentation presentation)
		{
			try
			{
				presentation.Dialog.Call("dismiss");
			}
			finally
			{
				ReleaseAndroidAlert(presentation);
			}
		}

		private static void ReleaseAndroidAlert(AndroidAlertPresentation presentation)
		{
			if (_androidAlert == presentation)
			{
				_androidAlert = null;
			}

			presentation.Dispose();
		}

		private static void RequestReviewAndroid()
		{
			AndroidJavaObject activity = null;
			AndroidJavaObject manager = null;
			try
			{
				using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
				activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
				using var managerFactory = new AndroidJavaClass("com.google.android.play.core.review.ReviewManagerFactory");
				manager = managerFactory.CallStatic<AndroidJavaObject>("create", activity);
				using var requestTask = manager.Call<AndroidJavaObject>("requestReviewFlow");
				requestTask.Call<AndroidJavaObject>("addOnCompleteListener", new ReviewFlowListener(activity, manager));
			}
			catch (Exception e)
			{
				manager?.Dispose();
				activity?.Dispose();
				Debug.LogError($"[GameLovers.MobileServices] RequestReview failed: {e.Message}. " +
					"Ensure 'com.google.android.play:review' is on the gradle classpath.");
			}
		}

		private static void ShareAndroid(string text, string url, string imagePath, string title)
		{
			try
			{
				using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
				using var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
				using var intentClass = new AndroidJavaClass("android.content.Intent");
				using var intent = new AndroidJavaObject("android.content.Intent");

				intent.Call<AndroidJavaObject>("setAction", intentClass.GetStatic<string>("ACTION_SEND"));

				var hasImage = !string.IsNullOrEmpty(imagePath) && TryAttachShareImage(activity, intent, intentClass, imagePath);
				intent.Call<AndroidJavaObject>("setType", hasImage ? GetImageMimeType(imagePath) : "text/plain");

				var combinedText = string.IsNullOrEmpty(url) ? text : (string.IsNullOrEmpty(text) ? url : text + " " + url);
				if (!string.IsNullOrEmpty(combinedText))
				{
					intent.Call<AndroidJavaObject>("putExtra", intentClass.GetStatic<string>("EXTRA_TEXT"), combinedText);
				}

				using var chooser = intentClass.CallStatic<AndroidJavaObject>("createChooser", intent, title ?? string.Empty);
				activity.Call("startActivity", chooser);
			}
			catch (Exception e)
			{
				Debug.LogError($"[GameLovers.MobileServices] Share failed: {e.Message}");
			}
		}

		private static void OpenInAppBrowserAndroid(string url)
		{
			try
			{
				using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
				using var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
				using var builder = new AndroidJavaObject("androidx.browser.customtabs.CustomTabsIntent$Builder");
				using var tab = builder.Call<AndroidJavaObject>("build");
				using var uriClass = new AndroidJavaClass("android.net.Uri");
				using var uri = uriClass.CallStatic<AndroidJavaObject>("parse", url);
				tab.Call("launchUrl", activity, uri);
			}
			catch (Exception e)
			{
				Debug.LogWarning($"[GameLovers.MobileServices] The in-app browser is unavailable ({e.Message}); opening the external browser.");
				Application.OpenURL(url);
			}
		}

		// Android 7+ rejects file:// URIs, so the image travels through the package FileProvider.
		private static bool TryAttachShareImage(AndroidJavaObject activity, AndroidJavaObject intent, AndroidJavaClass intentClass, string imagePath)
		{
			try
			{
				var authority = activity.Call<string>("getPackageName") + AndroidShareProviderAuthoritySuffix;
				using var file = new AndroidJavaObject("java.io.File", imagePath);
				using var providerClass = new AndroidJavaClass("androidx.core.content.FileProvider");
				using var imageUri = providerClass.CallStatic<AndroidJavaObject>("getUriForFile", activity, authority, file);
				intent.Call<AndroidJavaObject>("putExtra", intentClass.GetStatic<string>("EXTRA_STREAM"), imageUri);
				intent.Call<AndroidJavaObject>("addFlags", intentClass.GetStatic<int>("FLAG_GRANT_READ_URI_PERMISSION"));
				return true;
			}
			catch (Exception e)
			{
				Debug.LogWarning($"[GameLovers.MobileServices] Sharing the image failed ({e.Message}); sharing the text only. " +
					"Turn on 'Include Share FileProvider' in the Mobile Services Config and rebuild.");
				return false;
			}
		}

		private class ReviewFlowListener : AndroidJavaProxy
		{
			private readonly AndroidJavaObject _activity;
			private readonly AndroidJavaObject _manager;

			// Modern Play In-App Review (v2.x of com.google.android.play:review) uses Google Play Services Tasks.
			// The legacy com.google.android.play.core.tasks.OnCompleteListener applies to the deprecated
			// monolithic com.google.android.play:core library only — do not use it here.
			public ReviewFlowListener(AndroidJavaObject activity, AndroidJavaObject manager)
				: base("com.google.android.gms.tasks.OnCompleteListener")
			{
				_activity = activity;
				_manager = manager;
			}

			// ReSharper disable once InconsistentNaming
			public void onComplete(AndroidJavaObject task)
			{
				try
				{
					if (!task.Call<bool>("isSuccessful"))
					{
						Debug.LogWarning("[GameLovers.MobileServices] requestReviewFlow returned an unsuccessful task — the review prompt cannot be shown.");
						return;
					}

					using var reviewInfo = task.Call<AndroidJavaObject>("getResult");
					using var launchTask = _manager.Call<AndroidJavaObject>("launchReviewFlow", _activity, reviewInfo);
					_ = launchTask;
					// launchReviewFlow's task completes when the flow finishes, but the OS gives no
					// "was actually displayed" signal (it may be suppressed by quota — not an error).
					Debug.Log("[GameLovers.MobileServices] Launched Play In-App Review flow. The OS decides whether to actually show it; there is no shown callback.");
				}
				catch (Exception e)
				{
					Debug.LogError($"[GameLovers.MobileServices] launchReviewFlow failed: {e.Message}");
				}
				finally
				{
					_manager?.Dispose();
					_activity?.Dispose();
				}
			}
		}
#endif

#if UNITY_IOS
		private delegate void AlertButtonDelegate(long requestId, int buttonIndex);

		[System.Runtime.InteropServices.DllImport("__Internal", EntryPoint = "_GameLoversAlertMessage")]
		private static extern void AlertMessage(long requestId,
			[System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.I1)] bool isSheet,
			string title, string message, string[] buttonsText, int[] buttonsStyle, int buttonsLength,
			AlertButtonDelegate alertButtonCallback);

		[System.Runtime.InteropServices.DllImport("__Internal", EntryPoint = "_GameLoversDismissAlert")]
		private static extern void DismissAlert(long requestId);

		[System.Runtime.InteropServices.DllImport("__Internal", EntryPoint = "_GameLoversToastMessage")]
		private static extern void ToastMessage(string message, bool isLongDuration);

		[System.Runtime.InteropServices.DllImport("__Internal", EntryPoint = "_GameLoversRequestReview")]
		private static extern void RequestReviewNative();

		[System.Runtime.InteropServices.DllImport("__Internal", EntryPoint = "_GameLoversShare")]
		private static extern void ShareNative(string text, string url, string imagePath);

		[System.Runtime.InteropServices.DllImport("__Internal", EntryPoint = "_GameLoversOpenInAppBrowser")]
		private static extern void OpenInAppBrowserNative(string url);

		[AOT.MonoPInvokeCallback(typeof(AlertButtonDelegate))]
		private static void AlertButtonCallback(long requestId, int buttonIndex)
		{
			if (buttonIndex == DismissedButtonIndex)
			{
				TakeCurrentAlert(requestId)?.Completion.TrySetCanceled();
				return;
			}

			CompleteAlert(requestId, buttonIndex);
		}
#elif UNITY_ANDROID
		private sealed class AndroidAlertPresentation : IDisposable
		{
			public long RequestId { get; }
			public AndroidJavaObject Dialog { get; private set; }
			public List<AndroidJavaProxy> Callbacks { get; } = new List<AndroidJavaProxy>();

			public AndroidAlertPresentation(long requestId, AndroidJavaObject dialog)
			{
				RequestId = requestId;
				Dialog = dialog;
			}

			public void Dispose()
			{
				var dialog = Dialog;
				Dialog = null;
				Callbacks.Clear();
				dialog?.Dispose();
			}
		}

		private sealed class AndroidButtonCallback : AndroidJavaProxy
		{
			private readonly long _requestId;
			private readonly int _buttonIndex;

			public AndroidButtonCallback(long requestId, int buttonIndex) : base("android.content.DialogInterface$OnClickListener")
			{
				_requestId = requestId;
				_buttonIndex = buttonIndex;
			}

			// ReSharper disable once InconsistentNaming
			public void onClick(AndroidJavaObject dialog, int which)
			{
				CompleteAlert(_requestId, _buttonIndex, () => dialog.Call("dismiss"));
			}
		}

		private sealed class AndroidDismissCallback : AndroidJavaProxy
		{
			private readonly AndroidAlertPresentation _presentation;

			public AndroidDismissCallback(AndroidAlertPresentation presentation) : base("android.content.DialogInterface$OnDismissListener")
			{
				_presentation = presentation;
			}

			// ReSharper disable once InconsistentNaming
			public void onDismiss(AndroidJavaObject dialog)
			{
				ReleaseAndroidAlert(_presentation);
				TakeCurrentAlert(_presentation.RequestId)?.Completion.TrySetCanceled();
			}
		}

		private static int ConvertToAndroidStyle(AlertButtonStyle style)
		{
			switch (style)
			{
				case AlertButtonStyle.Default:
					return -3;
				case AlertButtonStyle.Destructive:
					return -1;
				case AlertButtonStyle.Cancel:
					return -2;
				default:
					throw new ArgumentOutOfRangeException(nameof(style), style, "Wrong given style");
			}
		}
#endif

		private sealed class AlertRequest
		{
			public long Id { get; }
			public AlertButton[] Buttons { get; }
			public AwaitableCompletionSource<int> Completion { get; } = new AwaitableCompletionSource<int>();

			public AlertRequest(long id, AlertButton[] buttons)
			{
				Id = id;
				Buttons = (AlertButton[])buttons.Clone();
			}
		}
	}
}
