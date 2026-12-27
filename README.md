# Budget Cuts — IRON NEST

A MelonLoader mod for **IRON NEST: Heavy Turret Simulator**, designed for solo play. Reduce requisition costs and restock limited-use cards without changing shell delivery or storage rules.

## Version 1.2.0

- Normal requisition cards cost **1 RQ**.
- **F7:** Restock exhausted limited-use cards, one per exhausted type.
- **L:** Create one temporary unlimited-use ATMC card when the ordinary ATMC card is already available or exhausted in the current solo mission. It does not unlock unavailable cards or work in multiplayer.
- The special card uses the native unlimited-use convention (`Uses: -1`). Repeated presses do not create multiple copies.
- Normal delivery, storage capacity, and card availability restrictions remain in place.

## Installation

1. Install MelonLoader for the game (tested with **0.7.5**, x64 IL2CPP).
2. Download `BudgetCuts-1.2.0.zip` from the [Releases](https://github.com/IronNestPlayer/Iron-Nest-Budget-Cuts/releases) page.
3. Close the game. Extract `IronNest.BudgetCuts.dll` to the game's `Mods` directory.
4. Remove older Budget Cuts DLLs from that directory to avoid loading multiple versions.

Custom Records is a separate mod and is not required for Budget Cuts.

## Compatibility and testing

The author has confirmed the unlimited-use ATMC card works in live gameplay (including repeat redemptions). The temporary card is intended to be mission-local; save/reload behavior and compatibility with other versions of the game or loader have not been comprehensively verified. Check the MelonLoader log for initialization warnings.

If the checkpoint or lifecycle guard fails, the unlimited-use feature is disabled rather than risking normal saved-use counts. No original game files or existing saves are modified directly.

## Build from source

Requires .NET SDK 6.0, MelonLoader 0.7.5 and the game's generated IL2CPP assemblies. No game assemblies are redistributed.

From the `Source` directory:

```powershell
dotnet restore BudgetCuts.csproj --configfile NuGet.Config
dotnet build BudgetCuts.csproj -c Release --no-restore
```

For a different game installation, append `-p:GameDir="C:\Path\To\Iron Nest Heavy Turret Simulator"` to the build command.

## Checksums

| File | SHA-256 |
| --- | --- |
| BudgetCuts-1.2.0.zip | `a9a525c700818a0ea2ac0bfa38a791a8107cab2d168de5efe36fb39c2b1541a8` |
| IronNest.BudgetCuts.dll | `9b4b4267909befabadb33823accc3be5925cbc11617e843bdcb51a47d7bd72da` |

Created by Director. This is an unofficial mod; it is not affiliated with the game developers.
