# Changelog

## v0.2 changes
- **Batch export:** every queued model is exported independently; one failure no longer stops the rest and a summary lists what failed.
  Duplicate names get `_2`, `_3`. "Selection = 1 model" builds one family from many loose objects.
- **Geometry quality:** ProOptimizer now calculates first, then applies the percentage, checks the real triangle count and corrects it
  (up to 3 passes); MultiRes is the fallback. Small parts (<=300 tris) keep their triangles so the budget goes to the heavy parts.
  The MAXScript Listener (F11) and the Revit window show "before > after" triangle counts so you can verify.
- **Scale factor:** multiplies every exported dimension (use it when the scene units do not match reality).
- **Materials:** (a) Max side: colour/transparency override per queue row; (b) Revit side: "Assign Revit materials..." replaces each
  exported colour with a material from the open project (its appearance is copied into the family).


## v0.3 changes
- **Edit Component Materials** (ribbon button, Max to Revit tab): select a placed component in the project, click the button,
  choose a project material for each colour layer. The family is edited in the background and reloaded (overwrite), so all
  instances update. Revit cannot attach a *type parameter* to imported mesh geometry (only native geometry accepts material
  parameters), so this button is the closest equivalent.
- **Triangle counts fixed:** the exporter counted polygons (quads = 1) on editable-poly objects but triangles afterwards, so
  "after" looked bigger than "before" and the reduction target was mis-sized. Everything is triangles now.
- **Polygon reducer:** ProOptimizer is now added through the modify panel; every failure is printed in the MAXScript Listener
  (F11) and a warning box appears if the target was not reached. Your scene selection is restored after export.


## v0.4 changes
- **APPLY quality to the queue** button (section 3): runs the real polygon reduction on every queued model and shows
  `original > reduced tris` in the list, so you can see the result before exporting. The reduced meshes are kept and reused by
  the export, so the export does not repeat the work. Changing the quality setting clears the displayed counts.
- **Built-in fallback reducer** (grid vertex clustering) used if ProOptimizer and MultiRes both fail, so a model can no longer
  silently export at full density. The status line tells you which method was used.


## v0.4.1
- Fixed "Can't copy between Family and Project" when assigning Revit materials (both in the Batch Import Manager and in
  Edit Component Materials). Revit forbids copying elements between a project and a family, so the material is now rebuilt inside
  the family from the project material (colour, transparency, shininess, smoothness, render appearance).


## v0.5
- **Edit Component Materials** now sets the material on the layer's sub-category in the PROJECT (the same setting as
  Manage > Object Styles > Imported Objects). Nothing is copied and no family is edited, so it applies instantly, and because the
  layer points at the real project material, editing that material in the Material Browser changes the component too.
  (The earlier version edited the family, but the project keeps its own per-layer material, which is why changes looked ignored.)
- Buttons in that window open Revit's own **Materials** (Material Browser) and **Object Styles** dialogs. The Revit API cannot
  pre-select a material in the browser, so the material name is shown in the table for you to find.
- **Per-model layer names** (3ds Max exporter): layers are now named `MR_<ModelTag>_<RRGGBB>_T<transparency>`, so changing a layer's
  material only affects that model. Components exported with older versions keep shared names (e.g. `MR_B39B79_T0`): a change on
  those layers affects every component using that colour until you re-export them.
