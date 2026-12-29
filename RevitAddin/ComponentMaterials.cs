using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace MaxRevitBridge
{
    /// <summary>
    /// Select a placed component and run this command: it lists the component's 3ds Max colour layers and lets you give each
    /// one a Revit project material. The material is set on the layer's sub-category in the PROJECT (Manage > Object Styles >
    /// Imported Objects), so nothing is copied and no family is edited. Because the layer points at the real project material,
    /// editing that material in the Material Browser changes the component too.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class EditMaterialsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                UIApplication uiapp = data.Application;
                UIDocument uidoc = uiapp.ActiveUIDocument;
                if (uidoc == null || uidoc.Document.IsFamilyDocument)
                {
                    TaskDialog.Show("Max to Revit", "Open a project and select a placed component first.");
                    return Result.Cancelled;
                }
                Document doc = uidoc.Document;

                FamilyInstance inst = null;
                foreach (ElementId id in uidoc.Selection.GetElementIds())
                {
                    FamilyInstance fi = doc.GetElement(id) as FamilyInstance;
                    if (fi != null && fi.Symbol != null) { inst = fi; break; }
                }
                if (inst == null)
                {
                    TaskDialog.Show("Max to Revit", "Select a placed component (family instance) first, then click this button.");
                    return Result.Cancelled;
                }

                List<string> layers = FindLayers(doc, inst);
                if (layers.Count == 0)
                {
                    TaskDialog.Show("Max to Revit",
                        "No 3ds Max colour layers were found on this component. It may not come from the 3ds Max bridge, " +
                        "or its geometry is hidden in this view.\n\nYou can still open Manage > Object Styles > Imported Objects manually.");
                    return Result.Cancelled;
                }

                var rows = new List<LayerRow>();
                foreach (string name in layers)
                {
                    var row = new LayerRow { Name = name };
                    Category sub = FindSubcategory(doc, name);
                    row.InProject = sub != null;
                    if (sub != null)
                    {
                        Material m = null;
                        try { m = sub.Material; } catch { }
                        if (m != null)
                        {
                            row.Current = m.Name;
                            try { row.R = m.Color.Red; row.G = m.Color.Green; row.B = m.Color.Blue; } catch { }
                        }
                    }
                    rows.Add(row);
                }

                if (rows.All(r => !r.InProject))
                {
                    TaskDialog.Show("Max to Revit",
                        "This component's layers (" + string.Join(", ", layers.Take(3).ToArray()) + (layers.Count > 3 ? ", ..." : "") +
                        ") were not found in the project's Object Styles, so they cannot be changed from here.\n\n" +
                        "Open Manage > Object Styles > Imported Objects to check whether they are listed there, and tell me what you see.");
                    return Result.Cancelled;
                }

                AfterAction after;
                using (var dlg = new ComponentMaterialsForm(inst.Symbol.Family.Name, rows, FamilyBuilder.ProjectMaterialNames(doc)))
                {
                    if (dlg.ShowDialog(new RevitWindow(uiapp.MainWindowHandle)) != System.Windows.Forms.DialogResult.OK)
                        return Result.Cancelled;
                    after = dlg.After;
                }

                var log = new List<string>();
                List<LayerRow> changes = rows.Where(r => !string.IsNullOrEmpty(r.NewMaterial)).ToList();
                if (changes.Count > 0)
                {
                    Dictionary<string, Material> mats = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>()
                        .GroupBy(m => m.Name).ToDictionary(g => g.Key, g => g.First());

                    using (Transaction tx = new Transaction(doc, "Change component materials"))
                    {
                        tx.Start();
                        foreach (LayerRow row in changes)
                        {
                            Material mat;
                            if (!mats.TryGetValue(row.NewMaterial, out mat)) { log.Add("Material '" + row.NewMaterial + "' not found."); continue; }
                            Category sub = FindSubcategory(doc, row.Name);
                            if (sub == null) { log.Add("Layer " + row.Name + " not found in the project's Object Styles."); continue; }
                            try { sub.Material = mat; }
                            catch (Exception ex) { log.Add("Layer " + row.Name + ": " + ex.Message); }
                        }
                        tx.Commit();
                    }
                }

                if (after == AfterAction.Materials) PostMaterials(uiapp, log);
                else if (after == AfterAction.ObjectStyles) PostCommandById(uiapp, PostableCommand.ObjectStyles, log, "Object Styles");

                if (log.Count > 0) TaskDialog.Show("Max to Revit", string.Join("\n", log.ToArray()));
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.ToString();
                return Result.Failed;
            }
        }

        // ---- layers of a placed component: read from inside the family first (reliable), then from its geometry ----
        static List<string> FindLayers(Document doc, FamilyInstance inst)
        {
            List<string> names = LayersFromFamilyDocument(doc, inst.Symbol.Family);
            if (names.Count == 0) names = LayersFromGeometry(doc, inst);
            return names;
        }

        static List<string> LayersFromFamilyDocument(Document doc, Family fam)
        {
            var names = new List<string>();
            try
            {
                if (fam == null || !fam.IsEditable) return names;
                Document famDoc = doc.EditFamily(fam);
                try
                {
                    foreach (ImportInstance ii in new FilteredElementCollector(famDoc).OfClass(typeof(ImportInstance)).Cast<ImportInstance>())
                    {
                        Category c = ii.Category;
                        if (c == null || c.SubCategories == null) continue;
                        foreach (Category sub in c.SubCategories)
                            if (sub.Name != null && sub.Name.StartsWith("MR_", StringComparison.OrdinalIgnoreCase) && !names.Contains(sub.Name))
                                names.Add(sub.Name);
                    }
                }
                finally { famDoc.Close(false); }
            }
            catch { }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        static List<string> LayersFromGeometry(Document doc, FamilyInstance inst)
        {
            var ids = new HashSet<ElementId>();
            var opt = new Options { DetailLevel = ViewDetailLevel.Fine, ComputeReferences = false };
            Walk(inst.get_Geometry(opt), ids, 0);

            var names = new List<string>();
            foreach (ElementId id in ids)
            {
                GraphicsStyle gs = doc.GetElement(id) as GraphicsStyle;
                if (gs == null) continue;
                Category c = gs.GraphicsStyleCategory;
                if (c == null || c.Name == null) continue;
                if (c.Name.StartsWith("MR_", StringComparison.OrdinalIgnoreCase) && !names.Contains(c.Name)) names.Add(c.Name);
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        static void Walk(GeometryElement ge, HashSet<ElementId> ids, int depth)
        {
            if (ge == null || depth > 6) return;
            foreach (GeometryObject go in ge)
            {
                GeometryInstance gi = go as GeometryInstance;
                if (gi != null) { Walk(gi.GetSymbolGeometry(), ids, depth + 1); continue; }
                ElementId sid = go.GraphicsStyleId;
                if (sid != null && sid != ElementId.InvalidElementId) ids.Add(sid);
            }
        }

        // ---- the project-level sub-category for a layer (what Object Styles > Imported Objects shows) ----
        static Category FindSubcategory(Document doc, string name)
        {
            BuiltInCategory bic;
            if (Enum.TryParse("OST_ImportObjectStyles", out bic))
            {
                try
                {
                    Category c = Category.GetCategory(doc, bic);
                    if (c != null && c.SubCategories != null)
                        foreach (Category sub in c.SubCategories)
                            if (sub.Name == name) return sub;
                }
                catch { }
            }
            foreach (Category c in doc.Settings.Categories)
            {
                CategoryNameMap subs = c.SubCategories;
                if (subs == null) continue;
                foreach (Category sub in subs)
                    if (sub.Name == name) return sub;
            }
            return null;
        }

        // ---- open Revit's own dialogs (the API can open them, but cannot pre-select a material) ----
        static void PostMaterials(UIApplication uiapp, List<string> log)
        {
            RevitCommandId id = null;
            PostableCommand pc;
            if (Enum.TryParse("Materials", out pc)) id = RevitCommandId.LookupPostableCommandId(pc);
            if (id == null) id = RevitCommandId.LookupCommandId("ID_SETTINGS_MATERIALS");
            if (id != null && uiapp.CanPostCommand(id)) uiapp.PostCommand(id);
            else log.Add("Could not open the Material Browser automatically. Use Manage > Materials.");
        }

        static void PostCommandById(UIApplication uiapp, PostableCommand pc, List<string> log, string label)
        {
            RevitCommandId id = RevitCommandId.LookupPostableCommandId(pc);
            if (id != null && uiapp.CanPostCommand(id)) uiapp.PostCommand(id);
            else log.Add("Could not open " + label + " automatically. Use Manage > " + label + ".");
        }
    }
}
