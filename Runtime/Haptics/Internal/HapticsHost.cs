using System;
using System.Collections;
using UnityEngine;

// ReSharper disable once CheckNamespace
namespace GameLovers.MobileServices.Haptics.Internal
{
	/// <summary>
	/// Internal MonoBehaviour that owns the single auto-stop coroutine for time-bounded haptics.
	/// Spawned lazily by <see cref="HapticsService"/> the first time a <c>Play*</c> call is made.
	/// </summary>
	internal sealed class HapticsHost : MonoBehaviour
	{
		private Coroutine _activeCoroutine;

		/// <summary>Schedules a one-time stop after <paramref name="delaySeconds"/> real-time seconds.</summary>
		public void ScheduleStop(float delaySeconds, Action onStop)
		{
			Cancel();
			_activeCoroutine = StartCoroutine(StopAfterDelay(delaySeconds, onStop));
		}

		/// <summary>Cancels any pending auto-stop. Does not invoke the stop callback.</summary>
		public void Cancel()
		{
			if (_activeCoroutine != null)
			{
				StopCoroutine(_activeCoroutine);
				_activeCoroutine = null;
			}
		}

		private IEnumerator StopAfterDelay(float delaySeconds, Action onStop)
		{
			yield return new WaitForSecondsRealtime(delaySeconds);
			_activeCoroutine = null;
			onStop?.Invoke();
		}

		private void OnDestroy()
		{
			Cancel();
		}
	}
}
