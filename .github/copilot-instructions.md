# Project Guidelines

## Architecture
This folder is the BSCCityBuilder module inside the Unity project rooted at d:/Unity/DevAmbient1.
It is split into assemblies and namespaces; keep new code inside them:
- `BSCCityBuilder.Runtime` (`Scripts/`): data model (`BSCCityBuilder.Core`), generation algorithms (`BSCCityBuilder.Generation`), plugin contracts (`BSCCityBuilder.Plugins`), `CityManager`, `CityRenderer`. It is compiled into player builds: every `UnityEditor` usage must be wrapped in `#if UNITY_EDITOR`.
- `BSCCityBuilder.Editor` (`Editor/`): windows, inspectors, plugin registry, generation pipeline host, road mesh engines, spawner.
- `BSCCityBuilder.Editor.Tests` (`Editor/Tests/`): NUnit EditMode tests.

Generation steps are plugins discovered through `[CityPlugin]` and `TypeCache`; extend the system by adding a plugin or a `BlockLayoutOperation` asset rather than special-casing the core.

## Code Style
PascalCase types and methods, serialized inspector-facing fields when designers need to wire references.
Inside `BSCCityBuilder.Editor.*` namespaces, qualify `UnityEditor.Editor` to avoid the type-vs-namespace clash.
Comments and user-facing strings are in Italian.

## Data and serialization
`CityData` is a ScriptableObject: never rename serialized fields without `[FormerlySerializedAs]`.
Use `CityData.GetNode/GetSegment/GetBlock/GetLot` (O(1) indexed) instead of `List.Find` in loops.
Lots store the chosen prefab in `CityLot.assignedPrefab`; `assignedPrefabIndex` is a legacy fallback resolved through `ZoneType.GetLayoutPrefabEntries()`.
Wrap multi-step edits in `CityManager.BeginBulkEdit` / `EndBulkEdit` (in a `finally`) to get one Undo step and the bulk spatial indices.

## Build And Test
Target Unity Editor 6000.4.0f1 with HDRP.
Run the EditMode tests in `Editor/Tests` after changing generation code, and check that a player build still compiles after touching `Scripts/`.
