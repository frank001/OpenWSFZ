namespace OpenWSFZ.TestSupport;

/// <summary>
/// A radio on a serial port, scripted (FR-135 tests): records every write, answers <c>FA;</c> with
/// <see cref="FrequencyReply"/> and <c>TX;\r</c> with the next entry of <see cref="PttReplies"/>.
/// It has an input buffer, so a stale reply is only gone if the code under test discards it.
/// No real port is ever opened. The test projects wrap this in their own
/// <c>ISerialPort</c> adapter (the interface is internal to <c>OpenWSFZ.Rig</c>).
/// </summary>
public sealed class ScriptedCatRadio
{
    private readonly object _gate = new();
    private readonly List<string> _written = new();
    private readonly Queue<string> _buffer = new();

    public const string FrequencyQuery = "FA;\r";
    public const string PttQuery       = "TX;\r";

    /// <summary>The reply to a frequency query, without the <c>;</c>; null = silence (timeout).</summary>
    public string? FrequencyReply { get; set; } = "FA014074000";

    /// <summary>Replies to successive PTT queries, without the <c>;</c>; null or empty = silence.</summary>
    public Queue<string?> PttReplies { get; } = new();

    /// <summary>Thrown by the next read after a PTT query.</summary>
    public Exception? PttReadThrows { get; set; }

    /// <summary>Called while the PTT reply is being read (for example to cancel a token).</summary>
    public Action? DuringPttRead { get; set; }

    /// <summary>A write for which this returns an exception throws it (and is not recorded).</summary>
    public Func<string, Exception?>? WriteThrows { get; set; }

    private bool _pttQueryPending;

    public bool IsOpen { get; private set; }

    /// <summary>Everything written to the port, in order.</summary>
    public IReadOnlyList<string> Written { get { lock (_gate) return _written.ToArray(); } }

    /// <summary>Everything written except the frequency queries and frequency sets.</summary>
    public IReadOnlyList<string> PttWritten
        => Written.Where(w => !w.StartsWith("FA", StringComparison.Ordinal)).ToArray();

    public void ClearWritten() { lock (_gate) _written.Clear(); }

    /// <summary>Puts a reply in the input buffer, as if it had arrived late.</summary>
    public void LeaveStaleReply(string reply) { lock (_gate) _buffer.Enqueue(reply); }

    public void Open() => IsOpen = true;

    public void Close() => IsOpen = false;

    public void Write(string text)
    {
        lock (_gate)
        {
            if (!IsOpen) throw new InvalidOperationException("port is closed");
            if (WriteThrows?.Invoke(text) is { } error) throw error;
            _written.Add(text);

            if (text == FrequencyQuery && FrequencyReply is not null)
                _buffer.Enqueue(FrequencyReply);

            if (text == PttQuery)
            {
                _pttQueryPending = true;
                if (PttReplies.Count > 0 && PttReplies.Dequeue() is { } reply)
                    _buffer.Enqueue(reply);
            }
        }
    }

    public string ReadTo(string delimiter)
    {
        bool ptt;
        lock (_gate) { ptt = _pttQueryPending; _pttQueryPending = false; }

        if (ptt)
        {
            DuringPttRead?.Invoke();
            if (PttReadThrows is { } error) throw error;
        }

        lock (_gate)
        {
            return _buffer.Count > 0 ? _buffer.Dequeue() : throw new TimeoutException();
        }
    }

    public void DiscardInBuffer() { lock (_gate) _buffer.Clear(); }
}
