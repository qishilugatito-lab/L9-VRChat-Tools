# L9 VRChat Tools

Free, open-source Unity Editor utilities for VRChat avatar creators. This initial source release focuses on manual clothing adjustments, preserving selected Play Mode transform edits, and preparing avatar materials for Meta Quest / Android.

## Tools

| Tool | Unity menu | Purpose |
| --- | --- | --- |
| Cloth Sculpt | L9 > Cloth Sculpt - Ajustar ropa | Create an editable mesh copy and sculpt vertices in the Scene view with connected-surface falloff, seam grouping and optional Taubin smoothing. |
| Play Mode Object Mover | L9 > L9MoverObjetoPlayMode | Capture selected transform edits in Play Mode and attempt to restore them to the original scene objects on exit. |
| Quest Material Converter | Tools > L9 > Quest > Corregir materiales y particulas | Scan selected avatar renderers and supported VRCFury material references, then create replacement materials using available VRChat Mobile shaders. |

## Requirements and installation

- Unity 2022.3 (developed against 2022.3.22f1).
- For Quest Material Converter, a VRChat SDK project with the relevant VRChat Mobile shaders available. VRCFury integration is optional and uses serialized property inspection.
- No third-party SDK source, commercial avatar assets or binary plug-ins are bundled.

In a test project, download the source and copy the three C# files from Editor/ into Assets/L9-VRChat-Tools/Editor/. Do not install a second copy if you already have the same script classes. Wait for Unity to finish importing. The interface of these initial tools is in Spanish; this guide is in English.

## Usage and safety

### Cloth Sculpt

Select a garment renderer, create an editable copy, then select and move vertices in Scene view. Adjust the falloff radius and enable connected-surface mode to reduce unintended edits to nearby layers. Use smoothing sparingly, save the edited mesh, and save the scene. The original source mesh is not overwritten. Read/Write must be enabled for the mesh. The manual self-test is available under L9 > Cloth Sculpt - Autoprueba.

### Play Mode Object Mover

Save the source scene before entering Play Mode. Select an existing scene object, capture the desired position, rotation or scale edits, and exit Play Mode. Inspect the results before saving. Generated, renamed, reparented or ambiguous objects may not map to the source scene. Constraints or animations may override transforms. Some settings are persisted locally; scene backups and session data are not included in this repository. Do not commit generated L9 session/settings data from your own projects unless you intend to share it.

### Quest Material Converter

Work on a separate Quest avatar copy, select it from the Hierarchy, scan first, review the proposed replacements, then convert. The tool creates new materials rather than modifying original material assets. Inspect texture settings, animation-driven material changes, optional particle limits and appearance on the actual device. Conversion does not guarantee upload eligibility or visual parity; unsupported shader effects may change.

## Status

Early experimental release. Test on a duplicate project and keep version control or backups. The tools do not guarantee VRChat upload compliance, automatic clipping correction, or exact cross-platform appearance. No live VR or upload validation is claimed for this public snapshot.

## Contributing

Issues and reproducible bug reports are welcome. Use minimal synthetic examples instead of redistributing paid assets or sharing private project files, credentials, or personal telemetry. Include the Unity version, relevant package versions, and steps to reproduce.

Independent project; not affiliated with Unity Technologies, VRChat, Meta or VRCFury. MIT license for the original L9 source.

## Compilation check

The three published C# sources were compiled together using the Unity 2022.3.22f1 Roslyn compiler and editor/engine reference assemblies on 2026-12-03 (exit code 0). This is a compilation check, not an interactive Unity or headset test.
