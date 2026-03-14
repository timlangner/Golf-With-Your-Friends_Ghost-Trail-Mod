# Golf With Your Friends Plus

A BepInEx mod for [Golf With Your Friends](https://store.steampowered.com/app/431240/Golf_With_Your_Friends/) that adds quality-of-life features.

## Features

### Ghost Trail

After your ball resets (e.g. falling off the map), a translucent red line shows the path your ball took on the last shot. This helps you adjust your aim on the next attempt. The trail disappears when you take your next shot.

- Client-side only — no effect on other players, no desync risk in multiplayer
- Each player only sees their own ghost trail
- Configurable color, width, and toggle in the BepInEx config

## Installation

### Quick Install

1. Download the latest release and extract it
2. Double-click **`Install GolfWithYourFriendsPlus.bat`**
3. The installer will automatically:
   - Find your game directory
   - Download and install BepInEx 6 (if not already installed)
   - Launch the game once for first-time setup, then close it
   - Copy the mod into the plugins folder
4. Launch the game normally through Steam

### Manual Install

1. Download [BepInEx 6 Unity IL2CPP x64](https://github.com/BepInEx/BepInEx/releases/download/v6.0.0-pre.2/BepInEx-Unity.IL2CPP-win-x64-6.0.0-pre.2.zip)
2. Extract the zip into your game folder (e.g. `C:\Program Files (x86)\Steam\steamapps\common\Golf With Your Friends\`)
3. Launch the game once and close it (BepInEx generates required files on first launch)
4. Copy `GolfWithYourFriendsPlus.dll` into `Golf With Your Friends\BepInEx\plugins\`
5. Launch the game

## Configuration

After first launch with the mod, a config file is created at:

```
Golf With Your Friends\BepInEx\config\com.golfplus.golfwithyourfriendsplus.cfg
```

| Setting | Default | Description |
|---------|---------|-------------|
| `Enabled` | `true` | Enable/disable the ghost trail |
| `TrailWidth` | `0.15` | Width of the trail line |
| `TrailColor` | `FF4C4C` | Trail color as hex RGB |

## Uninstall

Delete `GolfWithYourFriendsPlus.dll` from `BepInEx\plugins\`. To fully remove BepInEx, delete the `BepInEx` folder and `winhttp.dll` + `doorstop_config.ini` from the game directory.

## Building from Source

Requires:
- .NET 6 SDK
- BepInEx 6 installed in the game directory (with interop assemblies generated)
- [Il2CppDumper](https://github.com/Perfare/Il2CppDumper) output in `dump/` (for reference only, not needed for compilation)

```
cd src\GolfWithYourFriendsPlus
dotnet build
```

The output DLL is at `bin\Debug\net6.0\GolfWithYourFriendsPlus.dll`.

## Game Compatibility

- **Game**: Golf With Your Friends (Steam, Windows)
- **Engine**: Unity 2021.3.28f1 (IL2CPP)
- **BepInEx**: 6.0.0-pre.2 (Unity IL2CPP x64)

Game updates may break the mod if method signatures change. If the mod stops working after an update, delete `BepInEx\interop\` and relaunch to regenerate interop assemblies.
