using UnityEngine;

namespace GameLovers.MobileServices.Gestures
{
    /// <summary>
    /// A completed tap: where it started and ended, how long it lasted, and how far the finger
    /// drifted while down.
    /// </summary>
    public struct TapInput
    {
        /// <summary>Screen position where the touch began.</summary>
        public readonly Vector2 PressPosition;
        /// <summary>Screen position where the touch ended.</summary>
        public readonly Vector2 ReleasePosition;
        /// <summary>Time from press to release, in seconds.</summary>
        public readonly double TapDuration;
        /// <summary>Total path length traveled during the tap, in screen units.</summary>
        public readonly float TapDrift;
        /// <summary>Release time in seconds on the Unity Input System timeline.</summary>
        public readonly double TimeStamp;

        internal TapInput(ActiveGesture gesture) : this()
        {
            PressPosition = gesture.StartPosition;
            ReleasePosition = gesture.EndPosition;
            TapDuration = gesture.EndTime - gesture.StartTime;
            TapDrift = gesture.TravelDistance;
            TimeStamp = gesture.EndTime;
        }
    }
}
