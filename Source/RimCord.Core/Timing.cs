using System;
using System.Diagnostics;

namespace RimCord.Core
{
    public interface IClock
    {
        double Now { get; }
    }

    public sealed class StopwatchClock : IClock
    {
        public static readonly StopwatchClock Instance = new StopwatchClock();
        private static readonly Stopwatch Watch = Stopwatch.StartNew();
        public double Now => Watch.Elapsed.TotalSeconds;
    }

    public sealed class ManualClock : IClock
    {
        public double Now { get; set; }
        public void Advance(double seconds) => Now += seconds;
    }

    public sealed class Backoff
    {
        private readonly double initialSeconds;
        private readonly double maxSeconds;

        public Backoff(double initialSeconds = 2, double maxSeconds = 300)
        {
            this.initialSeconds = initialSeconds;
            this.maxSeconds = maxSeconds;
        }

        public int Attempts { get; private set; }
        public double NextAttemptAt { get; private set; }

        public bool CanAttempt(double now) => now >= NextAttemptAt;

        public double DelayForAttempt(int attempt)
        {
            if (attempt <= 0) return 0;
            double delay = initialSeconds * Math.Pow(2, Math.Min(attempt - 1, 30));
            return Math.Min(delay, maxSeconds);
        }

        public void RecordFailure(double now)
        {
            Attempts++;
            NextAttemptAt = now + DelayForAttempt(Attempts);
        }

        public void RecordSuccess()
        {
            Attempts = 0;
            NextAttemptAt = 0;
        }

        public void AllowNow(double now) => NextAttemptAt = now;
    }

    /// <summary>
    /// Outgoing SET_ACTIVITY limiter. Discord documents 5 activity updates per 20 seconds
    /// (Game SDK UpdateActivity). We stay below that: a minimum spacing between sends plus
    /// a sliding window as a hard cap.
    /// </summary>
    public sealed class SendRateLimiter
    {
        private readonly double[] stamps;
        private readonly double windowSeconds;
        private int count;
        private int head;

        public SendRateLimiter(int maxPerWindow = 5, double windowSeconds = 20, double minSpacingSeconds = 5)
        {
            if (maxPerWindow < 1) throw new ArgumentOutOfRangeException(nameof(maxPerWindow));
            stamps = new double[maxPerWindow];
            this.windowSeconds = windowSeconds;
            MinSpacingSeconds = minSpacingSeconds;
            LastSendAt = double.NegativeInfinity;
        }

        public double MinSpacingSeconds { get; set; }
        public double LastSendAt { get; private set; }

        public double NextAllowedAt(double now)
        {
            double next = LastSendAt + MinSpacingSeconds;
            if (count == stamps.Length)
            {
                double oldest = stamps[head];
                next = Math.Max(next, oldest + windowSeconds);
            }
            return Math.Max(next, now);
        }

        public bool CanSend(double now) => NextAllowedAt(now) <= now;

        public bool TryAcquire(double now)
        {
            if (!CanSend(now)) return false;
            Record(now);
            return true;
        }

        private void Record(double now)
        {
            if (count < stamps.Length)
            {
                stamps[(head + count) % stamps.Length] = now;
                count++;
            }
            else
            {
                stamps[head] = now;
                head = (head + 1) % stamps.Length;
            }
            LastSendAt = now;
        }

        public void Reset()
        {
            count = 0;
            head = 0;
            LastSendAt = double.NegativeInfinity;
        }
    }
}
