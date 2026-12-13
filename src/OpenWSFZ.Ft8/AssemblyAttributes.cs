using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("OpenWSFZ.Ft8.Tests")]
[assembly: InternalsVisibleTo("GenerateFt8Fixture")]
[assembly: InternalsVisibleTo("Ft8.FitProbe")]
// FR-142: the engagement validator and the CQ caller use the filter's own callsign helpers.
[assembly: InternalsVisibleTo("OpenWSFZ.Daemon")]
