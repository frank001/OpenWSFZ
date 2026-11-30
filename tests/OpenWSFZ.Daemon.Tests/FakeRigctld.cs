using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// A scripted TCP server that speaks the line protocol of <c>rigctld</c> (issue #252, tests T5-T15).
/// No Hamlib and no radio are needed. Every received command is recorded; a hook can park the
/// answer on a gate (so a test never sleeps to simulate a slow rig) or answer with an error or not
/// at all. Like the real thing it validates nothing: an out-of-range level is simply accepted.
/// </summary>
internal sealed class FakeRigctld : IAsyncDisposable
{
    /// <summary>A capability dump with RFPOWER and watts conversion (the shape of Hamlib 4.7.2).</summary>
    public const string CapsWithPower =
        "Caps dump for model: 9999\n" +
        "Get level: PREAMP(0..0/0) RF(0.000000..1.000000/0.003922) RFPOWER(0.050000..1.000000/0.003922) SQL(0..0/0)\n" +
        "Set level: PREAMP(0..0/0) RF(0.000000..1.000000/0.003922) RFPOWER(0.050000..1.000000/0.003922)\n" +
        "Mode list: AM CW USB LSB RTTY FM PKTUSB\n" +
        "\t\tMode list: AM CW USB LSB RTTY FM\n" +
        "Can get power2mW:\tY\n" +
        "Can get mW2power:\tY\n" +
        "Overall backend warnings: 0\n";

    /// <summary>A dump that only has RF gain (<c>RF(</c>), no RFPOWER.</summary>
    public const string CapsRfGainOnly =
        "Caps dump for model: 9998\n" +
        "Get level: RF(0.000000..1.000000/0.003922) SQL(0..0/0)\n" +
        "Set level: RF(0.000000..1.000000/0.003922)\n" +
        "Mode list: AM CW USB LSB\n" +
        "Can get power2mW:\tN\n";

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentQueue<string> _commands = new();
    private readonly List<Task> _sessions = new();
    private readonly object _gate = new();
    private int _commandCount;

    /// <summary>Port the server listens on (127.0.0.1).</summary>
    public int Port { get; }

    /// <summary>The capability dump sent for <c>\dump_caps</c>.</summary>
    public string Caps { get; set; } = CapsWithPower;

    /// <summary>Current RF power fraction (text, as the rig would print it).</summary>
    public string PowerText { get; set; } = "0.5";

    /// <summary>Current mode token.</summary>
    public string Mode { get; set; } = "PKTUSB";

    /// <summary>Dial frequency in Hz.</summary>
    public long FrequencyHz { get; set; } = 14_074_000;

    /// <summary>Watts per unit fraction used by the conversion commands (100 W rig).</summary>
    public double FullScaleWatts { get; set; } = 100.0;

    /// <summary>
    /// Hook called before each command is answered. Return a task to park the answer on a gate;
    /// return <c>null</c> to answer at once.
    /// </summary>
    public Func<string, Task?>? BeforeAnswer { get; set; }

    /// <summary>
    /// Override: return a string to answer with it (lines separated by \n), the empty string to
    /// send nothing (a timeout), or <c>null</c> for the normal answer.
    /// </summary>
    public Func<string, string?>? Override { get; set; }

    public FakeRigctld()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoopAsync);
    }

    /// <summary>Every command received so far, in order.</summary>
    public IReadOnlyList<string> Commands => _commands.ToArray();

    /// <summary>Number of commands received so far.</summary>
    public int CommandCount => Volatile.Read(ref _commandCount);

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
                lock (_gate) _sessions.Add(Task.Run(() => SessionAsync(client)));
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (SocketException) { }
    }

    private async Task SessionAsync(TcpClient client)
    {
        using var _ = client;
        var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
                if (line is null) return;
                line = line.Trim();
                if (line.Length == 0) continue;

                _commands.Enqueue(line);
                Interlocked.Increment(ref _commandCount);

                var gate = BeforeAnswer?.Invoke(line);
                if (gate is not null) await gate.WaitAsync(_cts.Token).ConfigureAwait(false);

                var answer = Override?.Invoke(line) ?? Answer(line);
                if (answer.Length == 0) continue;
                await stream.WriteAsync(Encoding.ASCII.GetBytes(answer), _cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    private string Answer(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (parts[0])
        {
            case @"\get_freq":
                return FrequencyHz.ToString(CultureInfo.InvariantCulture) + "\n";
            case @"\dump_caps":
                return Caps + "RPRT 0\n";
            case @"\get_mode":
                return Mode + "\n15000\n";
            case @"\set_mode":
                Mode = parts[1];
                return "RPRT 0\n";
            case @"\get_level":
                return PowerText + "\n";
            case @"\set_level":
                // Like the real daemon: no range check.
                PowerText = parts[2];
                return "RPRT 0\n";
            case @"\power2mW":
                return ((long)Math.Round(double.Parse(parts[1], CultureInfo.InvariantCulture) * FullScaleWatts * 1000.0))
                    .ToString(CultureInfo.InvariantCulture) + "\n";
            case @"\mW2power":
                return (double.Parse(parts[1], CultureInfo.InvariantCulture) / 1000.0 / FullScaleWatts)
                    .ToString("0.######", CultureInfo.InvariantCulture) + "\n";
            case @"\set_ptt":
                return "RPRT 0\n";
            default:
                return "RPRT -11\n";
        }
    }

    private int _disposed;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await _cts.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        Task[] sessions;
        lock (_gate) sessions = _sessions.ToArray();
        try { await Task.WhenAll(sessions).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
        catch { /* best effort */ }
        _cts.Dispose();
    }
}
