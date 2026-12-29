using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace MaxRevitBridge
{
    public class BuildOptions
    {
        public bool Colored = true;          // false = pure white family
        public bool BlackContours = true;    // black line colour on the imported layers
        public bool RefPlanes = true;        // six bounding-box reference planes (DI / AL)
        public bool LoadIntoProject = true;
        public bool DeleteSource = false;    // delete .dxf + .mrmanifest after success
    }

    internal class OverwriteLoadOptions : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
        {
            overwriteParameterValues = true;
            return true;
        }

        public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
        {
            source = FamilySource.Family;
            overwriteParameterValues = true;
            return true;
        }
    }

    public static class FamilyBuilder
    {
        const double MmToFt = 1.0 / 304.8;

        static readonly Dictionary<string, Tuple<string, BuiltInCategory>> Cats =
            new Dictionary<string, Tuple<string, BuiltInCategory>>(StringComparer.OrdinalIgnoreCase)
        {
            { "Furniture",           Tuple.Create("Metric Furniture.rft",           BuiltInCategory.OST_Furniture) },
            { "Lighting Fixtures",   Tuple.Create("Metric Lighting Fixture.rft",    BuiltInCategory.OST_LightingFixtures) },
            { "Plumbing Fixtures",   Tuple.Create("Metric Plumbing Fixture.rft",    BuiltInCategory.OST_PlumbingFixtures) },
            { "Generic Models",      Tuple.Create("Metric Generic Model.rft",       BuiltInCategory.OST_GenericModel) },
            { "Casework",            Tuple.Create("Metric Casework.rft",            BuiltInCategory.OST_Casework) },
            { "Planting",            Tuple.Create("Metric Planting.rft",            BuiltInCategory.OST_Planting) },
            { "Entourage",           Tuple.Create("Metric Entourage.rft",           BuiltInCategory.OST_Entourage) },
            { "Specialty Equipment", Tuple.Create("Metric Specialty Equipment.rft", BuiltInCategory.OST_SpecialityEquipment) },
            { "Electrical Fixtures", Tuple.Create("Metric Electrical Fixture.rft",  BuiltInCategory.OST_ElectricalFixtures) },
        };

        public static string[] CategoryNames
        {
            get { return new List<string>(Cats.Keys).ToArray(); }
        }

        // ------------------------------------------------------------------
        public static string Build(UIApplication uiapp, Document projectDoc, ModelManifest mf,
                                   BuildOptions opt, string rfaDir, List<string> log)
        {
            Application app = uiapp.Application;

            Tuple<string, BuiltInCategory> cat;
            if (!Cats.TryGetValue(mf.Category, out cat)) cat = Cats["Generic Models"];

            bool fallback = false;
            string template = FindTemplate(app, cat.Item1);
            if (template == null)
            {
                template = FindTemplate(app, "Metric Generic Model.rft");
                fallback = true;
                log.Add(mf.Name + ": template '" + cat.Item1 + "' not found, used Generic Model.");
            }
            if (template == null)
                throw new Exception("No family templates found. Check Options > File Locations > Family Template Files.");

            Directory.CreateDirectory(rfaDir);
            string rfaPath = Path.Combine(rfaDir, ModelManifest.SafeFileName(mf.Name) + ".rfa");

            Document fam = app.NewFamilyDocument(template);
            if (fam == null) throw new Exception("Could not create a family document from " + template);

            try
            {
                using (Transaction tx = new Transaction(fam, "Build family from 3ds Max"))
                {
                    tx.Start();

                    if (fallback)
                    {
                        try { fam.OwnerFamily.FamilyCategory = Category.GetCategory(fam, cat.Item2); }
                        catch (Exception ex) { log.Add(mf.Name + ": could not set category (" + ex.Message + ")"); }
                    }

                    // ---- materials ----
                    var matByLayer = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
                    Material white = null;
                    if (!opt.Colored) white = MakeMaterial(fam, "MaxRevit_White", 255, 255, 255, 0);
                    var copied = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
                    foreach (LayerInfo li in mf.Layers)
                    {
                        Material chosen = null;
                        string ovName;
                        if (opt.Colored && projectDoc != null && !projectDoc.IsFamilyDocument &&
                            mf.MaterialOverrides.TryGetValue(li.Layer, out ovName) && !string.IsNullOrEmpty(ovName))
                        {
                            if (!copied.TryGetValue(ovName, out chosen))
                            {
                                chosen = CopyProjectMaterial(projectDoc, fam, ovName, log, mf.Name);
                                copied[ovName] = chosen;
                            }
                        }
                        if (chosen == null)
                        {
                            chosen = opt.Colored
                                ? MakeMaterial(fam, "MaxRevit_" + li.Layer.Replace("MR_", ""), li.R, li.G, li.B, li.Transparency)
                                : white;
                        }
                        matByLayer[li.Layer] = chosen;
                    }

                    // ---- import the DXF ----
                    View importView = FindView(fam, v => v.ViewType == ViewType.FloorPlan)
                                   ?? FindView(fam, v => v.ViewType == ViewType.CeilingPlan)
                                   ?? FindView(fam, v => v.ViewType == ViewType.ThreeD);
                    if (importView == null) throw new Exception("The family template has no view to import into.");

                    var io = new DWGImportOptions();
                    io.Unit = ImportUnit.Millimeter;
                    io.ColorMode = ImportColorMode.Preserved;
                    io.Placement = ImportPlacement.Origin;
                    io.ThisViewOnly = false;
                    io.OrientToView = false;

                    ElementId impId;
                    if (!fam.Import(mf.DxfPath, io, importView, out impId))
                        throw new Exception("Revit could not import " + Path.GetFileName(mf.DxfPath));

                    ImportInstance ii = fam.GetElement(impId) as ImportInstance;

                    // ---- layer (sub-category) -> material + line colour ----
                    int mapped = 0;
                    Category icat = ii != null ? ii.Category : null;
                    if (icat != null && icat.SubCategories != null)
                    {
                        foreach (Category sub in icat.SubCategories)
                        {
                            Material m = null;
                            foreach (var kv in matByLayer)
                                if (sub.Name.IndexOf(kv.Key, StringComparison.OrdinalIgnoreCase) >= 0) { m = kv.Value; break; }
                            if (m == null) continue;

                            try { sub.Material = m; mapped++; }
                            catch (Exception ex) { log.Add(mf.Name + ": material on layer " + sub.Name + " failed: " + ex.Message); }

                            try
                            {
                                sub.SetLineWeight(1, GraphicsStyleType.Projection);
                                sub.LineColor = opt.BlackContours ? new Color(0, 0, 0) : m.Color;
                            }
                            catch { /* line style is cosmetic */ }
                        }
                    }
                    if (mapped == 0)
                        log.Add(mf.Name + ": no materials could be assigned to the imported layers (check Object Styles > Imports in Families).");

                    // ---- reference planes (DI / AL) ----
                    if (opt.RefPlanes && ii != null)
                    {
                        BoundingBoxXYZ bb = ii.get_BoundingBox(null);
                        if (bb == null)
                        {
                            double sx = mf.SizeX * MmToFt, sy = mf.SizeY * MmToFt, sz = mf.SizeZ * MmToFt;
                            bb = new BoundingBoxXYZ();
                            bb.Min = new XYZ(-sx / 2, -sy / 2, 0);
                            bb.Max = new XYZ(sx / 2, sy / 2, sz);
                            log.Add(mf.Name + ": used manifest size for reference planes (assumes bottom-centre origin).");
                        }
                        AddReferencePlanes(fam, bb, log, mf.Name);
                    }

                    tx.Commit();
                }

                fam.SaveAs(rfaPath, new SaveAsOptions { OverwriteExistingFile = true });
            }
            finally
            {
                fam.Close(false);
            }

            // ---- load into the open project ----
            if (opt.LoadIntoProject && projectDoc != null && !projectDoc.IsFamilyDocument)
            {
                using (Transaction tx = new Transaction(projectDoc, "Load " + mf.Name))
                {
                    tx.Start();
                    Family loaded;
                    projectDoc.LoadFamily(rfaPath, new OverwriteLoadOptions(), out loaded);
                    tx.Commit();
                }
            }

            if (opt.DeleteSource)
            {
                try { File.Delete(mf.DxfPath); File.Delete(mf.ManifestPath); } catch { }
            }
            return rfaPath;
        }

        // ------------------------------------------------------------------
        /// <summary>Names of all materials in the project (for the material assignment window).</summary>
        public static List<string> ProjectMaterialNames(Document doc)
        {
            var list = new List<string>();
            if (doc == null) return list;
            foreach (Material m in new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>())
                list.Add(m.Name);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        /// <summary>
        /// Brings a project material into the family document. Revit forbids copying elements between a project and a
        /// family ("Can't copy between Family and Project"), so the material is rebuilt in the family from the project
        /// material's properties, and its appearance asset is recreated from the project's asset.
        /// </summary>
        internal static Material CopyProjectMaterial(Document projectDoc, Document fam, string name, List<string> log, string who)
        {
            try
            {
                Material existing = new FilteredElementCollector(fam).OfClass(typeof(Material)).Cast<Material>()
                                    .FirstOrDefault(m => m.Name == name);
                if (existing != null) return existing;

                Material src = new FilteredElementCollector(projectDoc).OfClass(typeof(Material)).Cast<Material>()
                               .FirstOrDefault(m => m.Name == name);
                if (src == null) { log.Add(who + ": project material '" + name + "' not found."); return null; }

                ElementId newId = Material.Create(fam, name);
                Material mat = fam.GetElement(newId) as Material;

                try { if (src.Color != null && src.Color.IsValid) mat.Color = new Color(src.Color.Red, src.Color.Green, src.Color.Blue); } catch { }
                try { mat.Transparency = src.Transparency; } catch { }
                try { mat.Shininess = src.Shininess; } catch { }
                try { mat.Smoothness = src.Smoothness; } catch { }

                try
                {
                    AppearanceAssetElement srcAsset = projectDoc.GetElement(src.AppearanceAssetId) as AppearanceAssetElement;
                    if (srcAsset != null)
                    {
                        AppearanceAssetElement dst = AppearanceAssetElement.GetAppearanceAssetElementByName(fam, srcAsset.Name);
                        if (dst == null) dst = AppearanceAssetElement.Create(fam, srcAsset.Name, srcAsset.GetRenderingAsset());
                        mat.AppearanceAssetId = dst.Id;
                        try { mat.UseRenderAppearanceForShading = src.UseRenderAppearanceForShading; } catch { }
                    }
                }
                catch (Exception ex)
                {
                    log.Add(who + ": the appearance (render look) of '" + name + "' could not be copied (" + ex.Message + "); its colour was copied instead.");
                }
                return mat;
            }
            catch (Exception ex)
            {
                log.Add(who + ": could not bring in material '" + name + "' (" + ex.Message + "); the 3ds Max colour was used.");
            }
            return null;
        }

        static Material MakeMaterial(Document fam, string name, int r, int g, int b, int transparency)
        {
            ElementId id = Material.Create(fam, name);
            Material m = fam.GetElement(id) as Material;
            m.Color = new Color((byte)r, (byte)g, (byte)b);
            m.Transparency = Math.Max(0, Math.Min(100, transparency));
            return m;
        }

        static View FindView(Document d, Func<View, bool> pred)
        {
            return new FilteredElementCollector(d).OfClass(typeof(View)).Cast<View>()
                   .FirstOrDefault(v => !v.IsTemplate && pred(v));
        }

        static string FindTemplate(Application app, string file)
        {
            var roots = new List<string>();
            string root = app.FamilyTemplatePath;
            if (!string.IsNullOrEmpty(root) && Directory.Exists(root))
            {
                roots.Add(root);
                DirectoryInfo parent = Directory.GetParent(root);
                if (parent != null) roots.Add(parent.FullName);
            }
            foreach (string r in roots)
            {
                string direct = Path.Combine(r, file);
                if (File.Exists(direct)) return direct;
            }
            foreach (string r in roots)
            {
                try
                {
                    string[] hit = Directory.GetFiles(r, file, SearchOption.AllDirectories);
                    if (hit.Length > 0) return hit[0];
                }
                catch { }
            }
            return null;
        }

        // ------------------------------------------------------------------
        // Six invisible-in-use reference planes around the bounding box so that
        // curved furniture can be dimensioned and aligned in the project.
        static void AddReferencePlanes(Document fam, BoundingBoxXYZ bb, List<string> log, string who)
        {
            View plan = FindView(fam, v => v.ViewType == ViewType.FloorPlan)
                     ?? FindView(fam, v => v.ViewType == ViewType.CeilingPlan);
            View elev = FindView(fam, v => v.ViewType == ViewType.Elevation && Math.Abs(v.ViewDirection.Y) > 0.9);

            double m = 0.5; // margin in feet
            XYZ mn = bb.Min, mx = bb.Max;

            if (plan != null)
            {
                double z = 0;
                ViewPlan vp = plan as ViewPlan;
                if (vp != null && vp.GenLevel != null) z = vp.GenLevel.Elevation;

                AddPlane(fam, plan, new XYZ(mn.X, mn.Y - m, z), new XYZ(mn.X, mx.Y + m, z), XYZ.BasisZ, "MR_Left", 3, log, who);
                AddPlane(fam, plan, new XYZ(mx.X, mn.Y - m, z), new XYZ(mx.X, mx.Y + m, z), XYZ.BasisZ, "MR_Right", 5, log, who);
                AddPlane(fam, plan, new XYZ(mn.X - m, mn.Y, z), new XYZ(mx.X + m, mn.Y, z), XYZ.BasisZ, "MR_Front", 6, log, who);
                AddPlane(fam, plan, new XYZ(mn.X - m, mx.Y, z), new XYZ(mx.X + m, mx.Y, z), XYZ.BasisZ, "MR_Back", 8, log, who);
            }
            else log.Add(who + ": no plan view, skipped plan reference planes.");

            if (elev != null)
            {
                AddPlane(fam, elev, new XYZ(mn.X - m, 0, mn.Z), new XYZ(mx.X + m, 0, mn.Z), XYZ.BasisY, "MR_Bottom", 9, log, who);
                AddPlane(fam, elev, new XYZ(mn.X - m, 0, mx.Z), new XYZ(mx.X + m, 0, mx.Z), XYZ.BasisY, "MR_Top", 11, log, who);
            }
            else log.Add(who + ": no front/back elevation view, skipped top/bottom reference planes.");
        }

        static void AddPlane(Document fam, View v, XYZ bubble, XYZ free, XYZ cut, string name, int isRefValue, List<string> log, string who)
        {
            try
            {
                ReferencePlane rp = fam.FamilyCreate.NewReferencePlane(bubble, free, cut, v);
                try { rp.Name = name; } catch { }
                SetIsReference(rp, isRefValue, log, who, name);
            }
            catch (Exception ex)
            {
                log.Add(who + ": reference plane " + name + " failed: " + ex.Message);
            }
        }

        // "Is Reference" values: 1 Strong, 2 Weak, 3 Left, 4 Centre(L/R), 5 Right,
        // 6 Front, 7 Centre(F/B), 8 Back, 9 Bottom, 10 Centre(Elev), 11 Top.
        // The parameter is located by its built-in id rather than its (localised) name.
        static void SetIsReference(ReferencePlane rp, int value, List<string> log, string who, string planeName)
        {
            Parameter target = null;
            foreach (Parameter p in rp.Parameters)
            {
                if (p.StorageType != StorageType.Integer || p.IsReadOnly) continue;
                InternalDefinition d = p.Definition as InternalDefinition;
                if (d == null) continue;
                string bip = d.BuiltInParameter.ToString();
                if (bip.IndexOf("REFERENCE", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    bip.IndexOf("NAME", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    target = p;
                    break;
                }
            }
            if (target == null) target = rp.LookupParameter("Is Reference");
            if (target == null || !target.Set(value))
                log.Add(who + ": could not set 'Is Reference' on " + planeName + " (set it manually).");
        }
    }
}
