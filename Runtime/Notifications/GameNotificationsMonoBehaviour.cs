using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// ReSharper disable once CheckNamespace

namespace GameLovers.MobileServices.Notifications
{
    /// <summary>
    /// The operating modes for the notifications manager
    /// </summary>
    /// <remarks>
    /// Under <see cref="Queue"/> nothing reaches the OS until the application is backgrounded, and badge
    /// numbers are auto-incremented only when NO pending notification ever sets one explicitly.
    /// <see cref="RescheduleAfterClearing"/> is only meaningful alongside <see cref="ClearOnForegrounding"/>,
    /// and only re-queues notifications marked <c>PendingNotification.Reschedule</c>.
    /// <see cref="QueueClearAndReschedule"/> is the combination that guarantees a notification is never
    /// displayed while the application is in the foreground.
    /// </remarks>
    [Flags]
    public enum OperatingMode
    {
        NoQueue = 0x00, // No queueing; every notification is scheduled with the OS immediately.

        Queue = 0x01, // Hold scheduled notifications until the application is backgrounded.

        ClearOnForegrounding = 0x02, // On foregrounding, clear all pending notifications.

        RescheduleAfterClearing = 0x04, // After clearing, re-queue the future ones marked to reschedule.

        QueueAndClear = Queue | ClearOnForegrounding,

        QueueClearAndReschedule = Queue | ClearOnForegrounding | RescheduleAfterClearing,
    }

    /// <summary>
    /// Global notifications manager that serves as a wrapper for multiple platforms' notification systems.
    /// </summary>
    public sealed class GameNotificationsMonoBehaviour : MonoBehaviour
    {
        private const string NotificationsKey = "notifications";

        // Minimum amount of time that a notification should be into the future before it's queued when we background.
        private static readonly TimeSpan _minimumNotificationTime = new TimeSpan(0, 0, 2);

        /// <summary>
        /// The operating mode for the notifications manager
        /// </summary>
        public OperatingMode Mode = OperatingMode.NoQueue;

        /// <summary>
        /// Check to make the notifications manager automatically set badge numbers so that they increment.
        /// Schedule notifications with no numbers manually set to make use of this feature.
        /// </summary>
        public bool AutoBadging = true;

        /// <summary>
        /// Event fired when a scheduled local notification is delivered while the app is in the foreground.
        /// </summary>
        public Action<PendingNotification> OnLocalNotificationDelivered;

        /// <summary>
        /// Event fired when a queued local notification is cancelled because the application is in the foreground
        /// when it was meant to be displayed.
        /// </summary>
        /// <seealso cref="OperatingMode.Queue"/>
        public Action<PendingNotification> OnLocalNotificationExpired;

        /// <summary>
        /// Event fired when the player opens a notification while the application is running or returns to it. The
        /// notification that cold-started the application is exposed through <see cref="LaunchNotification"/>.
        /// </summary>
        public Action<PendingNotification> OnNotificationOpened;

        private IGameNotificationsPlatform _platform;
        private bool _inForeground = true;
        private string _lastOpenedKey;

        /// <summary>
        /// Gets a collection of notifications that are scheduled or queued.
        /// </summary>
        public List<PendingNotification> PendingNotifications { get; private set; } = new List<PendingNotification>();

        /// <summary>
        /// Gets whether this manager has been initialized.
        /// </summary>
        public bool Initialized { get; private set; }

        /// <summary>
        /// Gets the notification the player opened to start the application, or null when it was not started from a
        /// notification.
        /// </summary>
        public PendingNotification LaunchNotification { get; private set; }

        // Clean up platform object if necessary
        private void OnDestroy()
        {
            if (_platform == null)
            {
                return;
            }

            _platform.NotificationReceived -= OnNotificationReceived;
            if (_platform is IDisposable disposable)
            {
                disposable.Dispose();
            }

            _inForeground = false;
        }

        // Check pending list for expired notifications, when in queue mode.
        private void Update()
        {
            if ((Mode & OperatingMode.Queue) != OperatingMode.Queue)
            {
                return;
            }

            // Check each pending notification for expiry, then remove it
            for (int i = PendingNotifications.Count - 1; i >= 0; --i)
            {
                PendingNotification queuedNotification = PendingNotifications[i];
                DateTime? time = queuedNotification.Notification.DeliveryTime;
                if (time != null && time < DateTime.Now)
                {
                    PendingNotifications.RemoveAt(i);
                    OnLocalNotificationExpired?.Invoke(queuedNotification);
                }
            }
        }

        // Respond to application foreground/background events.
        private void OnApplicationFocus(bool hasFocus)
        {
            if (_platform == null || !Initialized)
            {
                return;
            }

            _inForeground = hasFocus;

            if (hasFocus)
            {
                OnForegrounding();

                return;
            }

            _platform.OnBackground();

            // Backgrounding. Queue future dated notifications
            if ((Mode & OperatingMode.Queue) == OperatingMode.Queue)
            {
                // Filter out past events
                for (var i = PendingNotifications.Count - 1; i >= 0; i--)
                {
                    PendingNotification pendingNotification = PendingNotifications[i];
                    // Ignore already scheduled ones
                    if (pendingNotification.Notification.Scheduled)
                    {
                        continue;
                    }

                    // If a non-scheduled notification is in the past (or not within our threshold)
                    // just remove it immediately
                    if (pendingNotification.Notification.DeliveryTime != null &&
                        pendingNotification.Notification.DeliveryTime - DateTime.Now < _minimumNotificationTime)
                    {
                        PendingNotifications.RemoveAt(i);
                    }
                }

                // Sort notifications by delivery time, if no notifications have a badge number set
                bool noBadgeNumbersSet =
                    PendingNotifications.All(notification => notification.Notification.BadgeNumber == null);

                if (noBadgeNumbersSet && AutoBadging)
                {
                    PendingNotifications.Sort((a, b) =>
                    {
                        if (!a.Notification.DeliveryTime.HasValue)
                        {
                            return 1;
                        }

                        if (!b.Notification.DeliveryTime.HasValue)
                        {
                            return -1;
                        }

                        return a.Notification.DeliveryTime.Value.CompareTo(b.Notification.DeliveryTime.Value);
                    });

                    // Set badge numbers incrementally
                    var nextBadgeNumber = 1;
                    foreach (var pendingNotification in PendingNotifications)
                    {
                        if (pendingNotification.Notification.DeliveryTime.HasValue &&
                            !pendingNotification.Notification.Scheduled)
                        {
                            pendingNotification.Notification.BadgeNumber = nextBadgeNumber++;
                        }
                    }
                }

                for (int i = PendingNotifications.Count - 1; i >= 0; i--)
                {
                    var pendingNotification = PendingNotifications[i];
                    // Ignore already scheduled ones
                    if (pendingNotification.Notification.Scheduled)
                    {
                        continue;
                    }

                    // Schedule it now
                    _platform.ScheduleNotification(pendingNotification.Notification);
                }

                // Clear badge numbers again (for saving)
                if (noBadgeNumbersSet && AutoBadging)
                {
                    foreach (var pendingNotification in PendingNotifications)
                    {
                        if (pendingNotification.Notification.DeliveryTime.HasValue)
                        {
                            pendingNotification.Notification.BadgeNumber = null;
                        }
                    }
                }
            }

            // Calculate notifications to save
            var notificationsToSave = new List<SerializableNotification>(PendingNotifications.Count);
            foreach (var pendingNotification in PendingNotifications)
            {
                // If we're in clear mode, add nothing unless we're in rescheduling mode
                // Otherwise add everything
                if ((Mode & OperatingMode.ClearOnForegrounding) == OperatingMode.ClearOnForegrounding)
                {
                    if ((Mode & OperatingMode.RescheduleAfterClearing) != OperatingMode.RescheduleAfterClearing)
                    {
                        continue;
                    }

                    // In reschedule mode, add ones that have been scheduled, are marked for
                    // rescheduling, and that have a time
                    if (pendingNotification.Reschedule &&
                        pendingNotification.Notification.Scheduled &&
                        pendingNotification.Notification.DeliveryTime.HasValue)
                    {
                        notificationsToSave.Add(pendingNotification.AsSerializableNotification());
                    }
                }
                else
                {
                    // In non-clear mode, just add all scheduled notifications
                    if (pendingNotification.Notification.Scheduled)
                    {
                        notificationsToSave.Add(pendingNotification.AsSerializableNotification());
                    }
                }
            }

            // Save to disk
            PlayerPrefs.SetString(NotificationsKey, JsonUtility.ToJson(new PersistedNotifications
            {
                Entries = notificationsToSave
            }));
        }

        /// <summary>
        /// Initialize the notifications manager.
        /// </summary>
        /// <param name="channels">An optional collection of channels to register, for Android</param>
        /// <exception cref="InvalidOperationException"><see cref="Initialize"/> has already been called.</exception>
        public void Initialize(params GameNotificationChannel[] channels)
        {
            if (Initialized)
            {
                throw new InvalidOperationException("NotificationsManager already initialized.");
            }

            Initialized = true;

#if UNITY_ANDROID
            var platform = new AndroidNotificationsPlatform();

            // Register the notification channels
            var defaultChannelAssigned = false;
            foreach (var notificationChannel in channels)
            {
                if (!defaultChannelAssigned)
                {
                    defaultChannelAssigned = true;
                    platform.DefaultChannelId = notificationChannel.Id;
                }

                platform.RegisterChannel(notificationChannel);
            }

            AttachPlatform(platform);
#elif UNITY_IOS
            AttachPlatform(new iOSNotificationsPlatform());
#endif
        }

        /// <summary>
        /// Creates a new notification object for the current platform.
        /// </summary>
        /// <returns>The new notification, ready to be scheduled, or null if there's no valid platform.</returns>
        /// <exception cref="InvalidOperationException"><see cref="Initialize"/> has not been called.</exception>
        public IGameNotification CreateNotification()
        {
            if (!Initialized)
            {
                throw new InvalidOperationException("Must call Initialize() first.");
            }

            return _platform?.CreateNotification();
        }

        /// <summary>
        /// Schedules a notification to be delivered.
        /// </summary>
        /// <param name="notification">The notification to deliver.</param>
        public PendingNotification ScheduleNotification(IGameNotification notification)
        {
            if (!Initialized)
            {
                throw new InvalidOperationException("Must call Initialize() first.");
            }

            if (notification == null)
            {
                return null;
            }

            // If we queue, don't schedule immediately.
            // Also immediately schedule non-time based deliveries (for iOS)
            if ((Mode & OperatingMode.Queue) != OperatingMode.Queue || notification.DeliveryTime == null)
            {
                _platform?.ScheduleNotification(notification);
            }
            else if (!notification.Id.HasValue)
            {
                // Generate an ID for items that don't have one (just so they can be identified later)
                notification.Id = Math.Abs(DateTime.Now.ToString("yyMMddHHmmssffffff").GetHashCode());
            }

            // Register pending notification
            var result = new PendingNotification(notification);
            PendingNotifications.Add(result);

            return result;
        }

        /// <summary>
        /// Cancels a scheduled notification.
        /// </summary>
        /// <param name="notificationId">The ID of the notification to cancel.</param>
        /// <exception cref="InvalidOperationException"><see cref="Initialize"/> has not been called.</exception>
        public void CancelNotification(int notificationId)
        {
            if (!Initialized)
            {
                throw new InvalidOperationException("Must call Initialize() first.");
            }

            _platform?.CancelNotification(notificationId);

            // Remove the cancelled notification from scheduled list
            var index = PendingNotifications.FindIndex(scheduledNotification =>
                scheduledNotification.Notification.Id == notificationId);

            if (index >= 0)
            {
                PendingNotifications.RemoveAt(index);
            }
        }

        /// <summary>
        /// Cancels all scheduled notifications.
        /// </summary>
        /// <exception cref="InvalidOperationException"><see cref="Initialize"/> has not been called.</exception>
        public void CancelAllNotifications()
        {
            if (!Initialized)
            {
                throw new InvalidOperationException("Must call Initialize() first.");
            }

            _platform?.CancelAllScheduledNotifications();

            PendingNotifications.Clear();
        }

        /// <summary>
        /// Dismisses a displayed notification.
        /// </summary>
        /// <param name="notificationId">The ID of the notification to dismiss.</param>
        /// <exception cref="InvalidOperationException"><see cref="Initialize"/> has not been called.</exception>
        public void DismissNotification(int notificationId)
        {
            if (!Initialized)
            {
                throw new InvalidOperationException("Must call Initialize() first.");
            }

            _platform?.DismissNotification(notificationId);
        }

        /// <summary>
        /// Dismisses all displayed notifications.
        /// </summary>
        /// <exception cref="InvalidOperationException"><see cref="Initialize"/> has not been called.</exception>
        public void DismissAllNotifications()
        {
            if (!Initialized)
            {
                throw new InvalidOperationException("Must call Initialize() first.");
            }

            _platform?.DismissAllDisplayedNotifications();
        }

        /// <summary>
        /// Registers an editor-only notification in the same pending collection used by runtime scheduling.
        /// </summary>
        internal PendingNotification RegisterPendingNotification(IGameNotification notification)
        {
            if (notification == null)
            {
                throw new ArgumentNullException(nameof(notification));
            }

            var result = new PendingNotification(notification);
            PendingNotifications.Add(result);
            return result;
        }

        /// <summary>Hands the host a platform and starts the foreground flow; null leaves it inert.</summary>
        internal void AttachPlatform(IGameNotificationsPlatform platform)
        {
            Initialized = true;
            _platform = platform;

            if (_platform == null)
            {
                return;
            }

            _platform.NotificationReceived += OnNotificationReceived;

            var launchNotification = _platform.GetLastOpenedNotification();
            if (launchNotification != null)
            {
                LaunchNotification = new PendingNotification(launchNotification);
                _lastOpenedKey = GetOpenedKey(launchNotification);
            }

            OnForegrounding();
        }

#if UNITY_EDITOR
        /// <summary>
        /// Delivers one pending notification through the normal foreground callback path for editor simulation.
        /// </summary>
        internal bool TrySimulateDelivery(int notificationId)
        {
            int deliveredIndex = PendingNotifications.FindIndex(
                pendingNotification => pendingNotification.Notification.Id == notificationId);
            if (deliveredIndex < 0)
            {
                return false;
            }

            var pendingNotification = PendingNotifications[deliveredIndex];
            PendingNotifications.RemoveAt(deliveredIndex);
            OnLocalNotificationDelivered?.Invoke(pendingNotification);
            return true;
        }

        /// <summary>
        /// Reports a notification as opened through the normal callback path for editor simulation.
        /// </summary>
        internal void SimulateOpen(IGameNotification notification)
        {
            OnNotificationOpened?.Invoke(new PendingNotification(notification));
        }
#endif

        private static string GetOpenedKey(IGameNotification notification) =>
            notification.Id.HasValue ? notification.Id.Value.ToString() : notification.Title + "|" + notification.Body;

        // The platforms only expose the last opened notification, so a repeat read is skipped by key.
        private void PublishOpenedNotification(IGameNotification opened)
        {
            if (opened == null)
            {
                return;
            }

            var key = GetOpenedKey(opened);
            if (key == _lastOpenedKey)
            {
                return;
            }

            _lastOpenedKey = key;
            OnNotificationOpened?.Invoke(new PendingNotification(opened));
        }

        // Event fired by _platform when a notification is received.
        private void OnNotificationReceived(IGameNotification deliveredNotification)
        {
            // Ignore for background messages (this happens on Android sometimes)
            if (!_inForeground)
            {
                return;
            }

            // Find in pending list
            int deliveredIndex = PendingNotifications.FindIndex(
                scheduledNotification => scheduledNotification.Notification.Id == deliveredNotification.Id);

            if (deliveredIndex >= 0)
            {
                OnLocalNotificationDelivered?.Invoke(PendingNotifications[deliveredIndex]);
                PendingNotifications.RemoveAt(deliveredIndex);
            }
        }

        private void OnForegrounding()
        {
            var opened = _platform.GetLastOpenedNotification();
            RestorePendingNotifications();
            PublishOpenedNotification(opened);
        }

        private void RestorePendingNotifications()
        {
            PendingNotifications.Clear();
            _platform.OnForeground();

            // Deserialize saved items
            var snapshot = JsonUtility.FromJson<PersistedNotifications>(PlayerPrefs.GetString(NotificationsKey));
            var notifications = snapshot?.Entries;

            // Foregrounding
            if ((Mode & OperatingMode.ClearOnForegrounding) == OperatingMode.ClearOnForegrounding)
            {
                // Clear on foregrounding
                _platform.CancelAllScheduledNotifications();

                // Only reschedule in reschedule mode, and if we loaded any items
                if (notifications == null || (Mode & OperatingMode.RescheduleAfterClearing) != OperatingMode.RescheduleAfterClearing)
                {
                    return;
                }

                // Reschedule notifications from deserialization
                foreach (var savedNotification in notifications)
                {
                    var deliveryTime = savedNotification.GetDeliveryTime();
                    if (deliveryTime.HasValue && deliveryTime.Value > DateTime.Now)
                    {
                        var pendingNotification = ScheduleNotification(savedNotification.AsGameNotification(_platform));

                        pendingNotification.Reschedule = true;
                    }
                }
            }
            else
            {
                // Just create PendingNotification wrappers for all deserialized items.
                // We're not rescheduling them because they were not cleared
                if (notifications == null)
                {
                    return;
                }

                foreach (var savedNotification in notifications)
                {
                    var deliveryTime = savedNotification.GetDeliveryTime();
                    if (deliveryTime.HasValue && deliveryTime.Value > DateTime.Now)
                    {
                        PendingNotifications.Add(new PendingNotification(savedNotification.AsGameNotification(_platform)));
                    }
                }
            }
        }
        [Serializable]
        private sealed class PersistedNotifications
        {
            public List<SerializableNotification> Entries;
        }
    }
}
