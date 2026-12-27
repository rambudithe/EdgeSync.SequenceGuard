namespace EdgeSync.SequenceGuard;

/// <summary>Classification relative to the highest ID seen in this session.</summary>
public enum SequenceStatus
{
    /// <summary>Establishes a baseline after creation or reset.</summary>
    First,
    /// <summary>Exactly one higher than the previous maximum.</summary>
    InOrder,
    /// <summary>Advances past one or more IDs that may still arrive.</summary>
    Gap,
    /// <summary>An unseen ID below the maximum and inside the window.</summary>
    OutOfOrder,
    /// <summary>An ID already observed within the window.</summary>
    Duplicate,
    /// <summary>Older than the retained range. Prior receipt is unknown.</summary>
    OutsideWindow
}

/// <summary>Skipped counts newly observed gaps only. Delay is null when timestamps were omitted.</summary>
/// <param name="Status">Position relative to earlier calls.</param>
/// <param name="Highest">Largest observed sequence after this call.</param>
/// <param name="Skipped">Number of IDs bypassed by this call alone.</param>
/// <param name="Delay">Receive time minus production time, or null.</param>
/// <param name="IsDelayed">True when delay strictly exceeds the threshold.</param>
public readonly record struct Observation(
    SequenceStatus Status, long Highest, long Skipped, TimeSpan? Delay, bool IsDelayed)
{
    /// <summary>True when the production time is later than the receive time.</summary>
    public bool IsFutureDated => Delay < TimeSpan.Zero;
}

/// <summary>One instance tracks a single device stream within one counter epoch.</summary>
public sealed class SequenceGuard
{
    private readonly object _gate = new();
    private readonly long[] _slots;
    private long _highest = -1;
    /// <summary>Maximum age before an observation is flagged as delayed.</summary>
    public TimeSpan DelayThreshold { get; }
    /// <summary>Number of consecutive ID positions retained, including the maximum.</summary>
    public int WindowSize => _slots.Length;

    /// <summary>Creates a thread-safe, in-memory tracker for one sequence.</summary>
    /// <param name="windowSize">Positive number of ID positions. Defaults to 1024.</param>
    /// <param name="delayThreshold">Nonnegative age limit. Defaults to 30 seconds.</param>
    /// <exception cref="ArgumentOutOfRangeException">An option is outside its allowed range.</exception>
    public SequenceGuard(int windowSize = 1024, TimeSpan? delayThreshold = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(windowSize);
        DelayThreshold = delayThreshold ?? TimeSpan.FromSeconds(30);
        ArgumentOutOfRangeException.ThrowIfLessThan(DelayThreshold, TimeSpan.Zero, nameof(delayThreshold));
        _slots = new long[windowSize];
        Array.Fill(_slots, -1L);
    }

    /// <summary>Classify an ID without measuring age.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The sequence is negative.</exception>
    public Observation Observe(long sequence) => Record(sequence, null);

    /// <summary>Classify an ID and measure arrival delay independently.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The sequence is negative.</exception>
    public Observation Observe(long sequence, DateTimeOffset producedAt, DateTimeOffset receivedAt)
        => Record(sequence, receivedAt - producedAt);

    private Observation Record(long sequence, TimeSpan? delay)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        lock (_gate)
        {
            // Distinct sequences inside the window never share a slot. Full IDs
            // distinguish stale entries even after jumps spanning many windows.
            int slot = (int)(sequence % WindowSize);
            SequenceStatus status;
            long skipped = 0;
            if (_highest < 0)
                status = SequenceStatus.First;
            else if (sequence > _highest)
            {
                skipped = sequence - _highest - 1;
                status = skipped == 0 ? SequenceStatus.InOrder : SequenceStatus.Gap;
            }
            else if (_highest - sequence >= WindowSize)
                status = SequenceStatus.OutsideWindow;
            else if (_slots[slot] == sequence)
                status = SequenceStatus.Duplicate;
            else
                status = SequenceStatus.OutOfOrder;

            if (status is not (SequenceStatus.Duplicate or SequenceStatus.OutsideWindow))
            {
                _slots[slot] = sequence;
                _highest = Math.Max(_highest, sequence);
            }
            return new(status, _highest, skipped, delay, delay > DelayThreshold);
        }
    }

    /// <summary>Forget all observations after a known counter restart.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            Array.Fill(_slots, -1L);
            _highest = -1;
        }
    }
}
