using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Config;
using System.Text.Json;
using Xunit;

namespace OpenWSFZ.Config.Tests;

/// <summary>
/// Configuration of the rig control (issue #252, T19, FR-111, FR-114, FR-116): every new key
/// defaults as the spec says and survives load, an unrelated save and a reload.
/// </summary>
[Trait("Category", "Unit")]
public sealed class RigControlConfigTests
{
    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "openwsfz-rigcfg-" + System.IO.Path.GetRandomFileName());

        public TempDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch { /* best-effort */ }
        }
    }

    [Fact(DisplayName = "FR-111: T19: an absent cat.rigctldLaunch block and absent keys load as the defaults")]
    public void Load_AbsentBlocks_Defaults()
    {
        const string json = """{"cat":{"enabled":true,"rigModel":"RigCtld"},"tx":{"callsign":"Q1OFZ"}}""";
        var config = JsonSerializer.Deserialize(json, ConfigJsonContext.Default.AppConfig)!;

        var launch = config.Cat!.RigctldLaunch;
        launch.Enabled.Should().BeFalse();
        launch.ExecutablePath.Should().BeEmpty();
        launch.ModelNumber.Should().Be(0);
        launch.RigPort.Should().BeEmpty();
        launch.BaudRate.Should().Be(0);
        launch.ExtraArguments.Should().BeEmpty();
        config.Cat.MaxRfPowerWatts.Should().BeNull("no cap by default");

        var interlock = config.Tx!.RigInterlock;
        interlock.Enabled.Should().BeFalse();
        interlock.RequiredMode.Should().BeEmpty();
        interlock.MaxStateAgeSeconds.Should().Be(5);
    }

    [Fact(DisplayName = "FR-111: T19: a present block with absent keys fills each key with its default (not the CLR default)")]
    public void Load_PartialBlocks_AbsentKeysDefault()
    {
        const string json = """
            {"cat":{"rigctldLaunch":{"enabled":true}},"tx":{"rigInterlock":{"enabled":true}}}
            """;
        var config = JsonSerializer.Deserialize(json, ConfigJsonContext.Default.AppConfig)!;

        config.Cat!.RigctldLaunch.Enabled.Should().BeTrue();
        config.Cat.RigctldLaunch.ExtraArguments.Should().NotBeNull().And.BeEmpty();
        config.Tx!.RigInterlock.Enabled.Should().BeTrue();
        config.Tx.RigInterlock.MaxStateAgeSeconds.Should().Be(5, "absent key keeps its default of 5, not 0");
    }

    [Fact(DisplayName = "FR-111: T19: values survive a load, an unrelated save and a reload")]
    public async Task Values_SurviveUnrelatedSaveAndReload()
    {
        using var dir = new TempDirectory();
        var path = System.IO.Path.Combine(dir.Path, "config.json");
        const string json = """
            {"cat":{"enabled":true,"rigModel":"RigCtld","maxRfPowerWatts":50.5,
              "rigctldLaunch":{"enabled":true,"executablePath":"/opt/rigctld","modelNumber":1,"rigPort":"COM6","baudRate":19200,"extraArguments":["-P","RIG"]}},
             "tx":{"rigInterlock":{"enabled":true,"requiredMode":"PKTUSB","maxStateAgeSeconds":9}}}
            """;
        File.WriteAllText(path, json);

        var store = new JsonConfigStore(path);
        await store.SaveAsync(store.Current with { Port = store.Current.Port + 1 });   // an unrelated change
        var reloaded = new JsonConfigStore(path).Current;

        reloaded.Cat!.MaxRfPowerWatts.Should().Be(50.5);
        var l = reloaded.Cat.RigctldLaunch;
        l.Enabled.Should().BeTrue();
        l.ExecutablePath.Should().Be("/opt/rigctld");
        l.ModelNumber.Should().Be(1);
        l.RigPort.Should().Be("COM6");
        l.BaudRate.Should().Be(19200);
        l.ExtraArguments.Should().Equal("-P", "RIG");
        reloaded.Tx!.RigInterlock.Should().Be(new RigInterlockConfig(true, "PKTUSB", 9));
    }
}
