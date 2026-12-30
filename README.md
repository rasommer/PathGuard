# PathGuard

**PathGuard** is a Windows desktop application for backing up, comparing, and selectively restoring environment variables, including the user and machine `PATH` values.

> PathGuard is currently an early-stage MVP. Captures are manual; the app does not run a background monitor or create snapshots automatically.

[Leia em português (Brasil)](README.pt-BR.md)

## What it does

- Capture a snapshot of the current user's or machine's environment variables.
- Store snapshot history in a local SQLite database.
- Compare snapshots, including added, removed, and moved `PATH` entries and changes to other variables.
- Compare a selected snapshot with the current environment, with a status for each variable and an optional differences-only filter. Select variables to restore from the snapshot or select current-only variables to remove.
- Review `PATH` changes one entry per line, including entries added, removed, or moved.
- Confirm changes before writing them to the Windows Registry. Before applying a selection, PathGuard automatically saves a snapshot of the current state so it can be restored later.
- Hide credential-like variable values in the UI and diff by default, with an explicit reveal option.
- Export and import snapshot history as a password-protected archive using AES-GCM encryption.

Capturing a snapshot only reads the environment and saves it locally. It does not modify the Registry. Restoration changes only the selected variables; it does not replace the whole environment.

## Requirements

- Windows 10 or later
- .NET 10 SDK to build and run from source (the .NET 10 Desktop Runtime is required to run a published framework-dependent build)
- Visual Studio 2022 or later with the **.NET desktop development** workload, or the .NET SDK and command line

## Run

From the repository root:

```powershell
dotnet run --project .\PathGuard.App\PathGuard.App.csproj
```

In Visual Studio, set **PathGuard.App** as the startup project, then press **F5** or **Ctrl+F5**. `PathGuard.Core` is a class library and cannot be started directly.

## Build and test

```powershell
dotnet build .\PathGuard.sln --configuration Release
dotnet test .\PathGuard.Core.Tests\PathGuard.Core.Tests.csproj --configuration Release
```

## Using snapshots and restoring variables

1. Choose **User** or **Machine** and click **Capture now**.
2. Make the desired environment change in Windows, then capture again to compare the new snapshot with the previous one.
3. Select a snapshot and open the **Variables** tab. The table compares that snapshot with the current registry values.
4. Use the status column or **Differences only** filter to find changes, then select one or more rows and click **Apply selection**. Rows present in the snapshot are restored; rows that exist only in the current environment are removed.
5. Review the confirmation dialog, including the individual `PATH` entries that will change. PathGuard saves the current state as a new snapshot before applying the selected changes.

Use **Export backup** to save history to a password-protected `.pgbackup` file, and **Import backup** to add snapshots from an archive. The archive password must be at least 12 characters; keep it separately because it cannot be recovered. Archives are encrypted with AES-GCM and derived keys use PBKDF2-SHA256.

Restoring user variables normally does not require elevation. Changing machine-level variables generally requires running PathGuard as an administrator. Windows broadcasts environment changes, but already-running applications may need to be restarted to pick them up.

## Data and security

- The history database is stored at `%LOCALAPPDATA%\PathGuard\history.db`.
- Environment variable values and snapshot content hashes are protected at rest using Windows DPAPI for the current Windows user. Existing plaintext history is migrated when the app initializes the database.
- Use the same Windows account to read and restore that history. DPAPI-protected data cannot normally be decrypted by another account or on another machine.
- Credential-like variable names and recognizable embedded URL/connection-string credentials are masked in the UI and diff by default. The reveal option displays them on screen until turned off; detection is best-effort and may miss secrets.
- DPAPI protects stored values in the local history database, but that database is not a complete encrypted-database container. Exported `.pgbackup` archives are separately protected by the chosen password. Protect your Windows account and do not share screenshots or database files containing environment data.
- PathGuard does not send snapshots to an external service. Restoration writes the selected values directly to the Windows Registry.

## Repository layout

- `PathGuard.App` — WPF user interface, Windows Registry access, and DPAPI integration.
- `PathGuard.Core` — snapshot models, comparison and restore-planning logic, and SQLite history storage.
- `PathGuard.Core.Tests` — unit and storage tests.
- `.github/workflows/build.yml` — GitHub Actions build and test workflow.

## License

PathGuard is licensed under the MIT License. See [LICENSE](LICENSE).
