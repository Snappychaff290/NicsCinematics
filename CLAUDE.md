# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

This is a BepInEx plugin for the PEAK game called "NicsCinematics". It's a C# .NET Standard 2.1 project that follows the BepInEx modding framework conventions.

## Build Commands

**Standard Build:**
```sh
dotnet build
```

**Release Build:**
```sh
dotnet build -c Release
```

**Thunderstore Package Build:**
```sh
dotnet build -c Release -target:PackTS -v d
```

**Publish to Thunderstore:**
```sh
dotnet build -c Release -target:PackTS -property:PublishTS=true -v d
```

## Development Setup

1. Copy `Config.Build.user.props.template` to `Config.Build.user.props` and configure paths:
   - Set `PeakGameRootDir` to your PEAK game installation
   - Set `PeakPluginsDir` to your BepInEx plugins folder
2. Search for "TODO" comments throughout the project for configuration items

## Project Structure

- **src/NicsCinematics/**: Main plugin source code
  - `Plugin.cs`: Main plugin entry point using BepInAutoPlugin attribute
  - `NicsCinematics.csproj`: Project configuration
  - `thunderstore.toml`: Thunderstore packaging configuration

## Key Dependencies

- **BepInEx.Core**: Core modding framework
- **Hamunii.BepInEx.AutoPlugin**: Automatic plugin attribute generation
- **UnityEngine.Modules**: Unity engine APIs (fallback via NuGet if game not found)

## Assembly Configuration

- **Target Framework**: .NET Standard 2.1 (Unity compatibility)
- **Assembly Name**: `com.github.Snappychaff290.NicsCinematics`
- **Namespace**: `Snappy` (for Thunderstore)
- **Dependencies**: BepInExPack_PEAK v5.4.2403

## Game Integration

- Game assemblies are auto-referenced from `$(PeakGameRootDir)/PEAK_Data/Managed/`
- `Assembly-CSharp.dll` is publicized to access internal game members
- Plugin DLL auto-copies to BepInEx plugins folder via MSBuild configuration

## Thunderstore Integration

The project includes built-in Thunderstore packaging using TCLI. Package configuration is in `thunderstore.toml` with automatic artifact copying from build output.