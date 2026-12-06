# Changelog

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
