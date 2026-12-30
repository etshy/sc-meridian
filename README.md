# Meridian

A flat map of Nyx I for Star Citizen: your position, places, biomes and your own points, with distance and heading.

**This project is independent and unofficial.** It is neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games. It is free and non-commercial.

## Features

- Shows the whole planet as a flat map, with terrain, biomes, and the altitude and climate at the target.
- Lists the places in the game, closest first, with search and filters by type.
- Highlights quantum targets.
- Tracks your position and gives the distance and heading to a target.
- Keeps your own points: name, category, note.

Only Nyx I is supported for now.

## Before you install

Meridian reads data from your `Data.p4k`, without changing it. **Cloud Imperium Games' terms may forbid this extraction: using it is your own decision.** The extracted data belongs to them. It stays on your PC; do not publish it. This repository contains none of it.

## Install

You need Windows 11, an installed copy of Star Citizen and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/etshy/sc-meridian.git
cd sc-meridian
dotnet publish src/Meridian.App -c Release -o publish
```

Run `publish\Meridian.exe`, then click "Create map". The game folder is detected automatically; if it is not found, choose it in the settings, on the Data page. Recreate the map when the game version changes.

## Getting your position

1. **`r_DisplayInfo 1`** in the game console. Meridian reads the top right corner of the screen once per second and accepts a position after three consistent readings. The game must run in a window or in borderless windowed mode.
2. **`/showlocation`** in the chat. Meridian converts the copied position, once method 1 has measured the planet's rotation.
3. **By hand**: paste your X / Y / Z coordinates in the search box, then click "I am here".

`Ctrl+Alt+M` marks your position without leaving the game.

**In flight (optional)**, the official telemetry extends your position between two fixes, using your speed and heading. Turn it on in game under Options, Comms, FOIP, VR & Head Tracking, then paste the passphrase in Meridian's settings. It contains no coordinates, so a first fix is always needed.

## Limitations

- Biomes and quantum targets are derived from the game's data, not read as such: [details](docs/game-data.md).
- The map is about 1.5 km per pixel: use it to choose where to go, not to land within a metre.
- Screen reading has been checked on a single screenshot. An uncertain character makes the line rejected, never guessed.
- An estimated or old position is always labelled as such.

## Your data

- Meridian does not use the Internet. Your position and telemetry never leave your PC.
- It does not read the game's memory, inject code, modify game files, simulate key presses or send any action to the game.
- Screen captures are read, then discarded. They are never saved.
- The passphrase is encrypted by Windows for your account. "Forget passphrase" deletes it.
- Everything is in `%LOCALAPPDATA%\Meridian`: delete that folder to erase it all.

For support or privacy questions, [open an issue](https://github.com/etshy/sc-meridian/issues). Issues are public, so never paste your passphrase there.

## Development

```powershell
dotnet test
```

`Meridian.Core` holds the geometry, rotation and position tracking, with no user interface. `Meridian.App` holds the WPF window, the screen reading and the game file reading.

The full window walkthrough (`InterfaceTests`) needs the game installed. Enable it with two disposable folders: `MERIDIAN_DATA` for the data and `MERIDIAN_UI` for the images it produces.

## Licence

The code is under the [PolyForm Noncommercial License 1.0.0](LICENSE.md): you may use, modify and share it, but not for commercial purposes. The telemetry schemas (`proto/`) remain under the [Star Citizen SDK licence](proto/LICENSE), which also requires tools to be free. See [NOTICE.md](NOTICE.md) for details and third-party components.
