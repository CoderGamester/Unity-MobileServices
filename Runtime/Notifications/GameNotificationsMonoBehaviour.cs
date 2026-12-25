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
    /// <see cref="Queue"/> delays timed notifications until the application enters the background.
    /// Untimed iOS triggers are still scheduled immediately.
    /// <see cref="RescheduleAfterClearing"/> is only meaningful alongside <see cref="ClearOnForegrounding"/>,
    /// and only re-queues notifications marked <c>PendingNotification.Reschedule</c>.
    /// </remarks>
    [Flags]
    public enum OperatingMode
    {
        NoQueue = 0x00, // No queueing; every notification is scheduled with the OS immediately.

        Queue = 0x01, // Hold timed notifications until the application enters the background.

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

        private static readonly TimeSpan _minimumNotificationTime = new TimeSpan(0, 0, 2);

        /// <summary>
        /// The operating mode for the notifications manager
        /// </summary>
        public OperatingMode Mode = OperatingMode.NoQueue;

        /// <summary>
        /// Assigns sequential badge numbers by delivery time in queue mode when every pending badge number is unset.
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

        private void Update()
        {
            if ((Mode & OperatingMode.Queue) != OperatingMode.Queue)
            {
                return;
            }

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

            if ((Mode & OperatingMode.Queue) == OperatingMode.Queue)
            {
                for (var i = PendingNotifications.Count - 1; i >= 0; i--)
                {
                    PendingNotification pendingNotification = PendingNotifications[i];
                    if (pendingNotification.Notification.Scheduled)
                    {
                        continue;
                    }

                    if (pendingNotification.Notification.DeliveryTime != null &&
                        pendingNotification.Notification.DeliveryTime - DateTime.Now < _minimumNotificationTime)
                    {
                        PendingNotifications.RemoveAt(i);
                    }
                }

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
                    if (pendingNotification.Notification.Scheduled)
                    {
                        continue;
                    }

                    _platform.ScheduleNotification(pendingNotification.Notification);
                }

                // Persist automatic badge numbers as unset so the next schedule can recalculate them.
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

            var notificationsToSave = new List<SerializableNotification>(PendingNotifications.Count);
            foreach (var pendingNotification in PendingNotifications)
            {
                if ((Mode & OperatingMode.ClearOnForegrounding) == OperatingMode.ClearOnForegrounding)
                {
                    if ((Mode & OperatingMode.RescheduleAfterClearing) != OperatingMode.RescheduleAfterClearing)
                    {
                        continue;
                    }

                    if (pendingNotification.Reschedule &&
                        pendingNotification.Notification.Scheduled &&
                        pendingNotification.Notification.DeliveryTime.HasValue)
                    {
                        notificationsToSave.Add(pendingNotification.AsSerializableNotification());
                    }
                }
                else
                {
                    if (pendingNotification.Notification.Scheduled)
                    {
                        notificationsToSave.Add(pendingNotification.AsSerializableNotification());
                    }
                }
            }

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

            // Untimed iOS triggers bypass the queue.
            if ((Mode & OperatingMode.Queue) != OperatingMode.Queue || notification.DeliveryTime == null)
            {
                _platform?.ScheduleNotification(notification);
            }
            else if (!notification.Id.HasValue)
            {
                // A queued notification needs an ID for cancellation before the platform schedules it.
                notification.Id = Math.Abs(DateTime.Now.ToString("yyMMddHHmmssffffff").GetHashCode());
            }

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

        private void OnNotificationReceived(IGameNotification deliveredNotification)
        {
            // Android can invoke delivery callbacks in the background. This event is foreground-only.
            if (!_inForeground)
            {
                return;
            }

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

            var snapshot = JsonUtility.FromJson<PersistedNotifications>(PlayerPrefs.GetString(NotificationsKey));
            var notifications = snapshot?.Entries;

            if ((Mode & OperatingMode.ClearOnForegrounding) == OperatingMode.ClearOnForegrounding)
            {
                _platform.CancelAllScheduledNotifications();

                if (notifications == null || (Mode & OperatingMode.RescheduleAfterClearing) != OperatingMode.RescheduleAfterClearing)
                {
                    return;
                }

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
                // The OS still owns these schedule entries. Restore only our pending list.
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
