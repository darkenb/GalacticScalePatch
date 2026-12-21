# Changelog

## 1.0.21

- Target Galactic Scale 2.81.11. The patched methods are unchanged; audio and reflection sharing and hive orbit validation still apply.

## 1.0.20

- Target Galactic Scale 2.81.10. Removed the empty vein group fix: Galactic Scale now saves and loads those groups itself, including saves already written with `{}`. Audio and reflection sharing and hive orbit validation still apply.

## 1.0.19

- Saves and loads vein groups that have no veins (Astral adds such groups to start-system planets). Galactic Scale wrote them as `{}` and then could not read its own `.gs2` file back, so loading the save aborted at the loading screen. Saves already written this way load again.

## 1.0.18

- Target Galactic Scale 2.81.9. The patched methods are unchanged; audio and reflection sharing and hive orbit validation still apply.

## 1.0.17

- Target Galactic Scale 2.81.8. Keep audio and reflection sharing and hive orbit validation. Galactic Scale handles custom ocean materials.

## 1.0.16

- During save loading, prefer an in-range hive orbit when Galactic Scale draws another invalid radius. Keep the original draw when no suitable candidate remains.

## 1.0.15

- Target Galactic Scale 2.81.7. Removed the surface, foundation, scan, generation, preview input, save validation and error logging patches now handled upstream. Galactic Scale also handles tint caching and preview cleanup.
- Share ambient clips in CopySettingsAndAssets and custom reflection maps in Clone. Other Galactic Scale versions are skipped.

## 1.0.14

- Invisible planet surface (buildings visible, ground gone) could stay until the save was reloaded: the repair ran only when a planet or its factory loaded, skipped gas giants, and gave up if the starmap was open at that moment. The local planet is now re-checked about every 2 seconds (paused while the starmap or Dyson editor is open), gas giants included.

## 1.0.13

- Fixed `ScanPlanetGS` data race: planets that already have live `PlanetRawData` (`calcPlanet.data != null`) are no longer overwritten (`GenerateTerrain`, `vegeCursor = 1`, `veinCursor = 1`) on the background scan worker thread.
- Replaced sticky `currentSelectedGameObject` check in `StarMapClick` with true press-origin drag tracking and reused `PointerEventData` (fixing blocked star clicks when a setting control remained focused).
- Replaced `lock (planetScanThreadError)` (string lock / null crash risk) with a dedicated lock object; replaced worker-thread `UIRoot.instance == null` with `ReferenceEquals`; switched `Monitor.Enter` to `ref bool lockTaken`.
- Fixed intermittent invisible planet surfaces across star reloads / overlapping gas-giant-moon transitions: `SetLocalStar` now re-attaches any already-created or in-progress `PlanetSimulator` instead of orphaning it in `planetSimulators[]`, and `NotifyLoaded` / `OnActivePlanetFactoryLoaded` / GS2 `RestoreLocalPlanetSurface` repair orphaned simulators, camera-hidden terrain/reform layers (e.g. `cameraHiddenRenderers=100` stuck on layer 31), disabled `reformRenderer`, and stale local poses. Also guarded `ReleaseGenerationResources` from destroying shared theme materials/textures while a live galaxy is actively loaded and running.
- Fixed branch-label placement in `ToTheme` transpiler (moved labels onto `ldarg.0` before the injected call), guarded `CoreSquared` / `BlueprintCoreSquared` against `<= 0` / `NaN` / `Infinity` / null, silenced `AlreadyFixed()` HarmonyX warning via `Type.GetMethod`, added version-mismatch warning log, wrapped `AlreadyFixed()` in `try/catch`, and added `OnDestroy()` cleanup.

## 1.0.12

Blueprint foundation on planets smaller or larger than the vanilla 200 radius now flattens the ground like the game's own foundation brush. The game's blueprint code sizes the fully flattened area under each tile for radius 200 only; on a radius-80 moon it shrank to less than half, so hills showed through pasted foundation in large patches. Foundation already pasted keeps those patches until it is painted over again.

## 1.0.11

Updated for Galactic Scale 2.81.6. The fixes are unchanged; 2.81.6 does not touch the code they patch.

## 1.0.10

Updated for Galactic Scale 2.81.5 (game version 0.10.35.29642). The fixes are unchanged; 2.81.5 does not touch the code they patch.

## 1.0.9

Updated for Galactic Scale 2.81.4. The save settings check now targets the single-argument `GS2.LoadSettingsFromJson(string)` overload explicitly so it does not fail with an ambiguous match after 2.81.4 added an internal two-argument overload. All other fixes are unchanged.

## 1.0.8

Updated for Galactic Scale 2.81.2. The fixes are unchanged; 2.81.2 does not touch the code they patch.

## 1.0.7

Updated for Galactic Scale 2.81.1. The spray coater fix is removed: Galactic Scale 2.81.1 fixes bent spray coaters itself, including coaters in existing saves. The other fixes are unchanged; 2.81.1 does not touch the code they patch.

## 1.0.6

Updated for Galactic Scale 2.80.11. The fixes are unchanged; 2.80.11 does not touch the code they patch.

## 1.0.5

Updated for Galactic Scale 2.80.10. The fixes are unchanged; 2.80.10 does not touch the code they patch.

## 1.0.4

Updated for Galactic Scale 2.80.9. The planet scan fix follows 2.80.9's change to report whether a scan ran, and skips planets with no terrain generator as 2.80.9 does.

## 1.0.3

Updated for Galactic Scale 2.80.8. The fixes are unchanged; 2.80.8 does not touch the code they patch.

## 1.0.2

- New game screen: dragging a slider past the end of its bar no longer opens the star system under the cursor.
- Spray coaters are no longer drawn bent and twisted on planets whose size differs from the game's own; existing coaters are fixed when their planet loads.

## 1.0.1

README links to the other BUG mods point to the BUG team on Thunderstore.

## 1.0.0

First release: fixes for Galactic Scale 2.80.7.
