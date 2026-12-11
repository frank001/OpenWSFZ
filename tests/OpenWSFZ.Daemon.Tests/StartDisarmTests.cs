using FluentAssertions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Config;
using OpenWSFZ.Daemon;
using OpenWSFZ.TestSupport;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// FR-159 (#354): every daemon starts disarmed. Real <see cref="JsonConfigStore"/> on a temp file, real answerer and caller services, a
/// scripted CQ batch; every wait is on a positive condition (the batch PROCESSED, via <c>ObservedDecodeChannel</c>). NFR-021: Q-prefix calls only.
/// </summary>
[Trait("Category", "Unit")]
public sealed class StartDisarmTests : IDisposable
{
    private const string Ours = QsoRigBase.Ours, Partner = QsoRigBase.Partner, PartnerGrid = QsoRigBase.PartnerGrid;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "owsfz-startdisarm-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => Path.Combine(_dir, "app.json");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort */ }
    }

    /// <summary>Writes a config with the given flag through the real store, then returns a NEW store on the same file (a daemon start).</summary>
    private async Task<JsonConfigStore> StartedStoreAsync(bool storedAutoAnswer)
    {
        Directory.CreateDirectory(_dir);
        var writer = new JsonConfigStore(ConfigPath);
        await writer.SaveAsync(writer.Current with
        {
            Tx = new TxConfig { AutoAnswer = storedAutoAnswer, Callsign = Ours, Grid = QsoRigBase.Grid, RetryCount = 2, WatchdogMinutes = 4 },
        });
        return new JsonConfigStore(ConfigPath);
    }

    private static bool StoredFlag(string path)
        => new JsonConfigStore(path).Current.Tx!.AutoAnswer;

    [Fact(DisplayName = "FR-159: scenario stored true - start saves false, in memory and on disk")]
    public async Task StoredTrue_IsSavedFalse()
    {
        var store = await StartedStoreAsync(true);
        store.Current.Tx!.AutoAnswer.Should().BeTrue("the file holds true before the start step");
        var log = new RigCapturingLogger<JsonConfigStore>();

        (await StartDisarm.ApplyAsync(store, log)).Should().BeTrue();

        store.Current.Tx!.AutoAnswer.Should().BeFalse();
        StoredFlag(ConfigPath).Should().BeFalse("a later start reads false from the file");
        store.Current.Tx!.Callsign.Should().Be(Ours, "only the flag changes");
        log.Entries.Should().ContainSingle(e => e.Level == LogLevel.Information && e.Message.Contains("tx.autoAnswer"));
    }

    [Fact(DisplayName = "FR-159: scenario stored false - nothing is written and nothing is logged")]
    public async Task StoredFalse_WritesNothing()
    {
        var store = await StartedStoreAsync(false);
        var before = await File.ReadAllBytesAsync(ConfigPath);
        var saves  = 0;
        store.OnSaved += _ => Interlocked.Increment(ref saves);
        var log = new RigCapturingLogger<JsonConfigStore>();

        (await StartDisarm.ApplyAsync(store, log)).Should().BeFalse();

        (await File.ReadAllBytesAsync(ConfigPath)).Should().Equal(before);
        saves.Should().Be(0);
        log.Entries.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-159: scenario no tx section - nothing is written")]
    public async Task NoTxSection_WritesNothing()
    {
        Directory.CreateDirectory(_dir);
        var store = new JsonConfigStore(ConfigPath);
        var log   = new RigCapturingLogger<JsonConfigStore>();
        var saves = 0;
        store.OnSaved += _ => Interlocked.Increment(ref saves);

        (await StartDisarm.ApplyAsync(store, log)).Should().BeFalse();

        saves.Should().Be(0);
        log.Entries.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-159: scenario stored true - the answerer does not answer the first CQ it decodes")]
    public async Task Answerer_StoredTrue_DoesNotEngage()
    {
        var store = await StartedStoreAsync(true);
        await StartDisarm.ApplyAsync(store, new RigCapturingLogger<JsonConfigStore>());
        await using var rig = await AnswererRig.CreateAsync(store: store);

        await rig.Batch1Async(0, QsoRigBase.Make($"CQ {Partner} {PartnerGrid}"));   // returns once the batch is PROCESSED

        rig.Sut.State.Should().Be(QsoState.Idle);
        rig.Tx.Should().BeEmpty();
        rig.AudioLengths.Should().BeEmpty("nothing was handed to the transmitter");
    }

    [Fact(DisplayName = "FR-159: scenario stored true - the caller does not start calling CQ")]
    public async Task Caller_StoredTrue_DoesNotEngage()
    {
        var store = await StartedStoreAsync(true);
        await StartDisarm.ApplyAsync(store, new RigCapturingLogger<JsonConfigStore>());
        await using var rig = await CallerRig.CreateAsync(store: store);

        await rig.Batch1Async(0);

        rig.Sut.State.Should().Be(QsoState.Idle);
        rig.Tx.Should().BeEmpty();
        rig.AudioLengths.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-159: scenario control - after start, arming through a config save makes the next CQ engage")]
    public async Task Answerer_ArmedAfterStart_Engages()
    {
        var store = await StartedStoreAsync(true);
        await StartDisarm.ApplyAsync(store, new RigCapturingLogger<JsonConfigStore>());
        await using var rig = await AnswererRig.CreateAsync(store: store);
        await rig.Batch1Async(0, QsoRigBase.Make($"CQ {Partner} {PartnerGrid}"));
        rig.Sut.State.Should().Be(QsoState.Idle, "disarmed at start");

        // The same overlay the config POST performs: a running daemon still accepts tx.autoAnswer = true.
        await store.SaveAsync(store.Current with { Tx = store.Current.Tx! with { AutoAnswer = true } });
        await rig.Batch1Async(1, QsoRigBase.Make($"CQ {Partner} {PartnerGrid}"));

        await Poll.WaitForEqualAsync(() => rig.Sut.State, QsoState.WaitReport, timeout: TimeSpan.FromSeconds(3));
        rig.Tx.Should().NotBeEmpty();
    }

    [Fact(DisplayName = "FR-159: scenario the save fails - the run is still disarmed in memory, a warning is logged, no engagement")]
    public async Task SaveFails_StillDisarmedInMemory()
    {
        var inner = await StartedStoreAsync(true);
        var store = new ThrowingSaveStore(inner);
        var log   = new RigCapturingLogger<JsonConfigStore>();

        (await StartDisarm.ApplyAsync(store, log)).Should().BeTrue();

        store.Current.Tx!.AutoAnswer.Should().BeFalse();
        log.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning);
        log.Entries.Should().NotContain(e => e.Level == LogLevel.Information);

        await using var rig = await AnswererRig.CreateAsync(store: store);
        await rig.Batch1Async(0, QsoRigBase.Make($"CQ {Partner} {PartnerGrid}"));
        rig.Sut.State.Should().Be(QsoState.Idle);
        rig.Tx.Should().BeEmpty();
    }

    /// <summary>A store whose save always fails; reads and the in-memory override go to the real one.</summary>
    private sealed class ThrowingSaveStore(IConfigStore inner) : IConfigStore
    {
        public AppConfig Current => inner.Current;
        public event Action<AppConfig>? OnSaved { add { inner.OnSaved += value; } remove { inner.OnSaved -= value; } }
        public Task SaveAsync(AppConfig config, CancellationToken ct = default) => throw new IOException("disk full (test)");
        public void ForceCurrentInMemory(AppConfig config) => inner.ForceCurrentInMemory(config);
    }
}
