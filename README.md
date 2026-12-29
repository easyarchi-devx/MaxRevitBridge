# Max → Revit Bridge (v0.5)

Two parts that talk through a folder:

| Part | Tech | Versions |
|---|---|---|
| `MaxScript/MaxToRevit.ms` | Pure MAXScript (no Python/.NET) | 3ds Max 2020 and up |
| `RevitAddin/` | C# add-in, WinForms UI | Revit 2022 to 2026 (net48 for 2022-24, net8 for 2025+) |

The plugin is working with Revit 2024. Other Revit versions in the table are build targets and have not been confirmed.

## Install: Revit
1. Install the [.NET SDK](https://dotnet.microsoft.com/download) (version 8 or newer).
2. Download this repository (**Code > Download ZIP**). Right-click the ZIP, open **Properties**, tick **Unblock** if it appears, then unzip it somewhere permanent, for example `C:\Tools\MaxRevitBridge`.
3. Open PowerShell in the folder that contains `build.ps1` and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Versions 2024 -Install
```

4. Start Revit. If a security prompt appears, choose **Always Load**. You should see a **Max to Revit** tab with a **3ds Max Manager** button.

## Install: 3ds Max
Drag `MaxScript/MaxToRevit_Install.ms` into 3ds Max once, keeping it next to `MaxToRevit.ms` and the `icons` folder. A **Max > Revit** menu appears in the menu bar. To remove it, drag in `MaxToRevit_Uninstall.ms` and restart Max.

## Use
1. In Max, select furniture or decor and press **From Selection**. Each top-level group becomes one family.
2. Optionally merge rows, rename, set the Revit category, quality and origin.
3. Press **EXPORT FOR REVIT**. Files go to `Documents\MaxRevitBridge` by default.
4. In Revit, open **3ds Max Manager**, point it at the same folder, tick the models and press **Create families and load**.

## How it works
- Max: `snapshotAsMesh` bakes modifiers, group/instance/pivot/negative-scale transforms; ProOptimizer
  reduces each part proportionally to the model's triangle budget; faces are bucketed by material colour
  (Corona, V-Ray, Physical, Standard; bitmap textures are averaged in linear light, gamma 2.2) and
  written as chunked DXF polyface meshes (≤16,000 faces / 30,000 vertices each).
- Revit: new family from the category's template → import DXF (mm) → each layer becomes an
  "Imports in Families" sub-category that gets a Revit material with the exact RGB/transparency →
  six reference planes at the bounding box → save `.rfa` → `LoadFamily` into the active project.

## Known issues
- Changing materials in Revit (**Assign Revit materials** / **Edit Component Materials**) does not work yet. The 3ds Max material is kept.

## Planned
- Fix Revit material assignment
- Cleaner interface and other improvements
