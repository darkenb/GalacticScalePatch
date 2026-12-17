# BUG_GalacticScalePatch

Galactic Scale 2.81.9 still duplicates ambient audio clips and custom reflection cubemaps when it copies themes. This mod shares those read-only assets between copies. Galactic Scale still creates its own materials and tinted maps and handles preview cleanup.

When loading a save, Galactic Scale sometimes replaces an out-of-range Dark Fog hive orbit with another out-of-range orbit. If this happens, the patch chooses an unused candidate within the same limits from Galactic Scale's list. If none fits, the original choice stands. This does not change new galaxy generation or edit save files directly.

Galactic Scale writes a vein group that has no veins as `{}` and then cannot read it back, so the whole `.gs2` file is rejected and the save stops at the loading screen. Other mods (for example Astral) add such groups to planets in the starting system. The patch saves the group's type and reads an old `{}` back as an empty group, so saves already written this way load again.

The runtime patches apply only to Galactic Scale 2.81.9. Other versions are skipped and logged. Removing the plugin restores the original behavior. The star count display fix is in [BUG_UIFix](https://thunderstore.io/c/dyson-sphere-program/p/BUG/BUG_UIFix/).

## Licence

MIT. Galactic Scale is released under CC0 1.0; this mod contains none of its files and patches it at runtime. Not made or endorsed by the Galactic Scale authors.

## Building from source

You need a current .NET SDK and the .NET Framework 4.7.2 targeting pack. The game, Unity and BepInEx assemblies are referenced from your own installation and are not part of this repository.

```text
dotnet build -c Release "-p:DSPGamePath=D:\Games\Dyson Sphere Program" "-p:BepInExCorePath=C:\path\to\BepInEx\core"
```

The output is `bin/Release/net472/BUG_GalacticScalePatch.dll`. Copy it to `BepInEx/plugins/BUG_GalacticScalePatch/`.
