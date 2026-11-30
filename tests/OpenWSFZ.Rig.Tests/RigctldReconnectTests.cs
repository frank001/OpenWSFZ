using FluentAssertions;
using OpenWSFZ.Rig;
using OpenWSFZ.Rig.Internal;
using Xunit;

namespace OpenWSFZ.Rig.Tests;

/// <summary>
/// After an extra command times out the connection replaces its transport so a late reply cannot be
/// read as the next answer (issue #252, RC1). The reconnect must survive a slow moment: these tests
/// park the reconnect deterministically on the transport seam (no wall-clock race, no repetition).
/// </summary>
[Trait("Category", "Unit")]
public sealed class RigctldReconnectTests
{
    /// <summary>
    /// A transport that models a socket: after <c>Close()</c> nothing works until a connect succeeds.
    /// The first command's reply never comes (the command times out); the Nth connect attempt after
    /// that can be parked until its token is cancelled (a connect that does not finish in time).
    /// </summary>
    private sealed class ParkableTcp : ITcpConnection
    {
        private readonly HashSet<int> _parkedAttempts;
        private int _connects;
        private bool _open;
        private int _replyToSend;

        public ParkableTcp(params int[] parkedAttempts) => _parkedAttempts = new(parkedAttempts);

        /// <summary>Completes when the first reconnect attempt (connect number 2) has started.</summary>
        public TaskCompletionSource ReconnectStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int ConnectCalls => Volatile.Read(ref _connects);
        public bool IsConnected => _open;

        public async Task ConnectAsync(string host, int port, CancellationToken ct = default)
        {
            var n = Interlocked.Increment(ref _connects);   // 1 is the initial connect
            if (n == 2) ReconnectStarted.TrySetResult();
            if (_parkedAttempts.Contains(n))
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);   // ends only by cancellation
            _open = true;
        }

        public Task SendAsync(string message, CancellationToken ct = default)
        {
            if (!_open) throw new InvalidOperationException("Not connected.");
            _replyToSend++;
            return Task.CompletedTask;
        }

        public async Task<string> ReceiveLineAsync(CancellationToken ct = default)
        {
            if (!_open) throw new InvalidOperationException("Not connected.");
            // The first command is never answered (it times out); later ones are answered at once.
            if (_replyToSend == 1) await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            return "0.5";
        }

        public void Close() => _open = false;
        public void Dispose() { }
    }

    private static RigctldConnection Make(ParkableTcp tcp, TimeSpan attemptTimeout)
        => new("127.0.0.1", 4532, tcp,
               commandTimeout: TimeSpan.FromMilliseconds(50), reconnectAttemptTimeout: attemptTimeout);

    [Fact(DisplayName = "FR-113: T6 a reconnect that is parked past the command timeout does not end the link: a later attempt succeeds and the next command is answered")]
    public async Task Reconnect_ParkedFirstAttempt_LinkSurvives()
    {
        var tcp = new ParkableTcp(parkedAttempts: 2);   // the first reconnect attempt never completes in time
        var sut = Make(tcp, attemptTimeout: TimeSpan.FromMilliseconds(200));
        await sut.ConnectAsync();

        var first = () => sut.GetRfPowerFractionAsync();
        await first.Should().ThrowAsync<TimeoutException>("the first reply never comes");

        tcp.IsConnected.Should().BeTrue("the second attempt reconnected");
        tcp.ConnectCalls.Should().Be(3, "initial connect, the parked attempt, the attempt that worked");
        (await sut.GetRfPowerFractionAsync()).Should().Be(0.5, "the link is usable after the parked reconnect");
    }

    [Fact(DisplayName = "FR-113: T6 when every reconnect attempt fails the link is left down: the next command reports it, no hidden retry loop")]
    public async Task Reconnect_AllAttemptsFail_LinkDown()
    {
        var tcp = new ParkableTcp(2, 3, 4);
        var sut = Make(tcp, attemptTimeout: TimeSpan.FromMilliseconds(50));
        await sut.ConnectAsync();

        var first = () => sut.GetRfPowerFractionAsync();
        await first.Should().ThrowAsync<TimeoutException>();
        tcp.ConnectCalls.Should().Be(4, "three attempts, then it stops");
        tcp.IsConnected.Should().BeFalse();

        var next = () => sut.GetRfPowerFractionAsync();
        await next.Should().ThrowAsync<InvalidOperationException>("the owner sees the dead link on the next read");
    }

    [Fact(DisplayName = "FR-113: T6 the caller's cancellation ends the reconnect at once")]
    public async Task Reconnect_CallerCancels_Stops()
    {
        var tcp = new ParkableTcp(2, 3, 4);
        var sut = Make(tcp, attemptTimeout: TimeSpan.FromSeconds(30));
        await sut.ConnectAsync();
        using var cts = new CancellationTokenSource();

        // Cancel the caller once the first (parked) reconnect attempt has started.
        var call = sut.GetRfPowerFractionAsync(cts.Token);
        await tcp.ReconnectStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cts.Cancel();

        var act = async () => await call;
        await act.Should().ThrowAsync<OperationCanceledException>();
        tcp.ConnectCalls.Should().Be(2, "no further attempt after the cancellation");
    }
}
