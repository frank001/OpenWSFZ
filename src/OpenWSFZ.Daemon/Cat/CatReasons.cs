namespace OpenWSFZ.Daemon.Cat;

/// <summary>The operator sentences about CAT and PTT (FR-135, FR-136). No maker or model name (NFR-019).</summary>
internal static class CatReasons
{
    public const string StillKeyed = "The radio may still be transmitting. Check it now.";

    public const string SentNotConfirmed = "PTT sent, not confirmed (no read-back for this command set)";
}
