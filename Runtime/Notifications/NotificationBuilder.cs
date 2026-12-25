using System;

// ReSharper disable once CheckNamespace
namespace GameLovers.MobileServices.Notifications
{
	/// <summary>Configures a notification and schedules it through <see cref="Send"/>.</summary>
	public sealed class NotificationBuilder
	{
		private readonly INotificationService _service;
		private readonly IGameNotification _notification;

		internal NotificationBuilder(INotificationService service)
		{
			_service = service ?? throw new ArgumentNullException(nameof(service));
			_notification = service.CreateNotification();
		}

		/// <summary>
		/// Sets the notification title.
		/// </summary>
		public NotificationBuilder Title(string title)
		{
			_notification.Title = title;
			return this;
		}

		/// <summary>
		/// Sets the notification body.
		/// </summary>
		public NotificationBuilder Body(string body)
		{
			_notification.Body = body;
			return this;
		}

		/// <summary>
		/// Sets the subtitle (iOS only; ignored on Android).
		/// </summary>
		public NotificationBuilder Subtitle(string subtitle)
		{
			_notification.Subtitle = subtitle;
			return this;
		}

		/// <summary>
		/// Sets the Android channel id; ignored on iOS.
		/// </summary>
		public NotificationBuilder Channel(string channelId)
		{
			_notification.Channel = channelId;
			return this;
		}

		/// <summary>
		/// Sets an explicit id, so the notification can later be cancelled or dismissed.
		/// </summary>
		public NotificationBuilder Id(int id)
		{
			_notification.Id = id;
			return this;
		}

		/// <summary>
		/// Sets or clears the badge number. An explicit number disables auto-badging for the pending queue.
		/// </summary>
		public NotificationBuilder BadgeNumber(int? badge)
		{
			_notification.BadgeNumber = badge;
			return this;
		}

		/// <summary>
		/// Sets the Android small-icon key; ignored on iOS.
		/// </summary>
		public NotificationBuilder SmallIcon(string smallIcon)
		{
			_notification.SmallIcon = smallIcon;
			return this;
		}

		/// <summary>
		/// Sets the Android large-icon key; ignored on iOS.
		/// </summary>
		public NotificationBuilder LargeIcon(string largeIcon)
		{
			_notification.LargeIcon = largeIcon;
			return this;
		}

		/// <summary>
		/// Whether tapping the notification dismisses it.
		/// </summary>
		public NotificationBuilder AutoCancel(bool shouldAutoCancel = true)
		{
			_notification.ShouldAutoCancel = shouldAutoCancel;
			return this;
		}

		/// <summary>
		/// Sets an absolute delivery time.
		/// </summary>
		public NotificationBuilder At(DateTime deliveryTime)
		{
			_notification.DeliveryTime = deliveryTime;
			return this;
		}

		/// <summary>
		/// Sets delivery to <paramref name="delay"/> from the time of this call.
		/// </summary>
		public NotificationBuilder In(TimeSpan delay)
		{
			_notification.DeliveryTime = DateTime.Now + delay;
			return this;
		}

		/// <summary>
		/// Attaches an application-defined string, for example a deep-link URI, that is returned when the player
		/// opens the notification.
		/// </summary>
		public NotificationBuilder Data(string data)
		{
			_notification.Data = data;
			return this;
		}

		/// <summary>
		/// Clears the badge number so the notification can receive an automatic badge.
		/// Auto-badging applies when it is enabled in queue mode and all pending badge numbers are unset.
		/// </summary>
		public NotificationBuilder BadgeIncrement()
		{
			_notification.BadgeNumber = null;
			return this;
		}

		/// <summary>
		/// Schedules the built notification and returns the resulting <see cref="PendingNotification"/>.
		/// </summary>
		public PendingNotification Send()
		{
			return _service.ScheduleNotification(_notification);
		}
	}

	/// <summary>
	/// Extension methods exposing the fluent builder on <see cref="INotificationService"/>.
	/// </summary>
	public static class NotificationServiceExtensions
	{
		/// <summary>
		/// Returns a new <see cref="NotificationBuilder"/> backed by this service. Each call constructs
		/// a fresh notification via <see cref="INotificationService.CreateNotification"/>.
		/// </summary>
		public static NotificationBuilder Schedule(this INotificationService service)
		{
			return new NotificationBuilder(service);
		}
	}
}
