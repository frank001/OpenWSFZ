## ADDED Requirements

### Requirement: A restart link appears only when a restart is due

The PTT method help text SHALL carry no link. The notice shown when the saved PTT method differs from the running one SHALL link "Go to Restart Daemon", which only moves to the button. The remote-access restart warning SHALL be shown only when `status.remoteAccessRestartDue` is true or the form differs from its loaded values; `remoteAccessRestartDue` SHALL be true when the saved enabled flag or passphrase differs from the values read at startup, and neither SHALL be sent.

#### Scenario: Nothing changed

- **WHEN** Settings is opened with saved values equal to the running ones
- **THEN** no restart link SHALL be shown

#### Scenario: Only the passphrase changed

- **WHEN** a new passphrase is saved and the daemon has not restarted
- **THEN** the remote-access restart warning SHALL be shown
