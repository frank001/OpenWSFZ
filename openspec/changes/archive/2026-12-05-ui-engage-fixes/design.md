## Design

The spec's Parts A to D, amended by §9:

- **K1 (replaces A3's `remoteAccessRunning`).** `GET /api/v1/status` gains the boolean `remoteAccessRestartDue`: true
  when the saved `enabled` or passphrase differs from the values read at startup. The comparison happens in the daemon;
  no address or passphrase goes out. The page shows the warning when it is true or when the form differs from its
  loaded values.
