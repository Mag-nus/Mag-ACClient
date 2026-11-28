# Mag-ACClient

A client for Asheron's Call, written in C#, for connecting to [ACEmulator (ACE)](https://github.com/ACEmulator/ACE) servers.

It reuses ACE's shared libraries for the parts a client and server have in common: reading the game's `.dat` files, the game's data types and enums, and the ISAAC cipher used for packet checksums.

> **Status:** early. The solution builds, but the client doesn't do anything yet. Pending work is tracked in [docs/TODO.md](docs/TODO.md).

## Repository layout

| Path | Contents |
|---|---|
| `Source/Mag-ACClient/` | The client app (.NET 10 console app) and the solution file, `Mag-ACClient.slnx` |
| `Source/ACE.Common/` | From ACE: ISAAC and Hash32 for packet checksums, logging, shared helpers |
| `Source/ACE.DatLoader/` | From ACE: reads `client_portal.dat`, `client_cell_1.dat` and `client_local_English.dat` |
| `Source/ACE.Entity/` | From ACE: game enums, positions, object appearance (`ObjDesc`) and other shared types |
| `Dats/` | Your copy of the game's `.dat` files. Not included, and ignored by git. |
| `docs/` | [TODO list](docs/TODO.md), [ACE.Networking plan](docs/ACE.Networking.md), [references](docs/REFERENCES.md) to other AC clients |

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- The Asheron's Call `.dat` files from your own copy of the game, placed in `Dats/`. They're large and copyrighted, so they are never committed.
- An ACE server to connect to, once networking is in place.

## Building and running

From the repository root:

```sh
dotnet build Source/Mag-ACClient/Mag-ACClient.slnx
dotnet run --project Source/Mag-ACClient
```

Or open `Source/Mag-ACClient/Mag-ACClient.slnx` in Visual Studio.

## Platform notes

The solution builds on both Windows and Linux. Texture decoding in `ACE.DatLoader` (`FileTypes/Texture.cs`) uses `System.Drawing`, which modern .NET supports only on Windows, so texture export will fail at runtime on other platforms.

## Credits and license

The libraries under `Source/ACE.*` come from [ACEmulator](https://github.com/ACEmulator/ACE), by the ACEmulator team and contributors.

Mag-ACClient is licensed under the GNU Affero General Public License v3.0, the same license as ACE. See [LICENSE](LICENSE).
