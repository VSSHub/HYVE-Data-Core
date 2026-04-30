# HYVE Data Core Desktop

HYVE Data Core Desktop is an Avalonia UI over the hardened `Hyve.DataCore` engine.

Launch from the repository root:

```powershell
dotnet run --project Hyve.DataCore.Desktop
```

The desktop app supports:

```text
Create Core
Open Core
Add Files
Add Folder
Verify
Doctor
Restore
Export Report
Open Tutorial
Inspect archive status
List stored files
View PSO entropy bars
View Reed-Solomon shard health
View progress
Cancel active operations
Choose PBKDF2 or Argon2id
Choose a keyfile
```

The UI calls the engine directly. It does not shell out to the CLI.

## Current Panels

```text
Archive
  Status
  Files
  Chunks
  Storage
  Recovery policy
  Shard health
  PSO entropy average

Files
  File id
  Original path
  Original size

PSO
  Chunk id
  Entropy score
  Entropy bar

Tutorial
  First-run walkthrough
  Archive format explainer
  Store and restore pipelines
  PSO explanation
  Repair expectations
  Security model
  Status meanings
  Trust checklist
  CLI examples
  Live guidance for the selected core
```

## Recovery Profiles

When creating a core, choose:

```text
standard = 4 data + 2 parity
strong   = 6 data + 3 parity
max      = 8 data + 4 parity
```

## Notes

Long-running operations execute off the UI thread, report engine progress to the activity bar, support cancellation, then refresh the dashboard using `Inspect` and `ListFiles`.
