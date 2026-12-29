using System;
using System.Reflection;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace MaxRevitBridge
{
    public class App : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication app)
        {
            const string tab = "Max to Revit";
            try { app.CreateRibbonTab(tab); } catch { /* tab already exists */ }

            RibbonPanel panel = app.CreateRibbonPanel(tab, "3ds Max Bridge");
            var data = new PushButtonData(
                "MaxRevitBridge_Manager",
                "3ds Max\nManager",
                Assembly.GetExecutingAssembly().Location,
                typeof(ShowManagerCommand).FullName);
            data.ToolTip = "Build .rfa families from models exported by the 3ds Max exporter.";
            panel.AddItem(data);

            var edit = new PushButtonData(
                "MaxRevitBridge_EditMaterials",
                "Edit Component\nMaterials",
                Assembly.GetExecutingAssembly().Location,
                typeof(EditMaterialsCommand).FullName);
            edit.ToolTip = "Select a placed 3ds Max component, then change the Revit material of each of its colour layers.";
            panel.AddItem(edit);
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication app)
        {
            return Result.Succeeded;
        }
    }

    internal class RevitWindow : System.Windows.Forms.IWin32Window
    {
        public RevitWindow(IntPtr handle) { Handle = handle; }
        public IntPtr Handle { get; private set; }
    }

    [Transaction(TransactionMode.Manual)]
    public class ShowManagerCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIApplication uiapp = commandData.Application;
                using (var form = new ImportForm(uiapp))
                {
                    form.ShowDialog(new RevitWindow(uiapp.MainWindowHandle));
                }
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.ToString();
                return Result.Failed;
            }
        }
    }
}
