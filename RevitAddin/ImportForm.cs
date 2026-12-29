using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace MaxRevitBridge
{
    internal static class Settings
    {
        static string FilePath
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MaxRevitBridge");
                Directory.CreateDirectory(d);
                return Path.Combine(d, "settings.txt");
            }
        }

        public static string DefaultDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MaxRevitBridge"); }
        }

        public static string LoadDir()
        {
            try { if (File.Exists(FilePath)) { string s = File.ReadAllText(FilePath).Trim(); if (s.Length > 0) return s; } }
            catch { }
            return DefaultDir;
        }

        public static void SaveDir(string dir)
        {
            try { File.WriteAllText(FilePath, dir); } catch { }
        }
    }

    public class ImportForm : Form
    {
        readonly Autodesk.Revit.UI.UIApplication _uiapp;

        readonly TextBox _txtDir = new TextBox();
        readonly DataGridView _grid = new DataGridView();
        readonly RadioButton _rbColor = new RadioButton();
        readonly RadioButton _rbWhite = new RadioButton();
        readonly CheckBox _cbContour = new CheckBox();
        readonly CheckBox _cbPlanes = new CheckBox();
        readonly CheckBox _cbLoad = new CheckBox();
        readonly CheckBox _cbDelete = new CheckBox();
        readonly ProgressBar _pb = new ProgressBar();
        readonly Label _lbl = new Label();
        readonly Button _btnRun = new Button();

        public ImportForm(Autodesk.Revit.UI.UIApplication uiapp)
        {
            _uiapp = uiapp;
            Text = "Max > Revit : Batch Import Manager";
            ClientSize = new Size(900, 580);
            MinimumSize = new Size(780, 540);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f);
            BuildUi();
            _txtDir.Text = Settings.LoadDir();
            LoadList();
        }

        T Place<T>(T c, int x, int y, int w, int h, AnchorStyles a) where T : Control
        {
            c.Location = new Point(x, y);
            c.Size = new Size(w, h);
            c.Anchor = a;
            Controls.Add(c);
            return c;
        }

        const AnchorStyles TL = AnchorStyles.Top | AnchorStyles.Left;
        const AnchorStyles TLR = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        const AnchorStyles BL = AnchorStyles.Bottom | AnchorStyles.Left;
        const AnchorStyles BLR = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        const AnchorStyles TR = AnchorStyles.Top | AnchorStyles.Right;

        void BuildUi()
        {
            Place(new Label { Text = "Exchange folder (3ds Max export):", AutoSize = true }, 12, 16, 220, 18, TL);
            Place(_txtDir, 12, 36, 660, 23, TLR);

            var btnBrowse = Place(new Button { Text = "Browse..." }, 682, 34, 95, 27, TR);
            btnBrowse.Click += delegate
            {
                using (var fd = new FolderBrowserDialog())
                {
                    fd.SelectedPath = _txtDir.Text;
                    if (fd.ShowDialog(this) == DialogResult.OK) { _txtDir.Text = fd.SelectedPath; LoadList(); }
                }
            };
            var btnRefresh = Place(new Button { Text = "Refresh list" }, 785, 34, 100, 27, TR);
            btnRefresh.Click += delegate { LoadList(); };

            var btnAll = Place(new Button { Text = "Select all" }, 12, 70, 90, 27, TL);
            btnAll.Click += delegate { SetAllChecked(true); };
            var btnNone = Place(new Button { Text = "Select none" }, 108, 70, 90, 27, TL);
            btnNone.Click += delegate { SetAllChecked(false); };
            var btnMat = Place(new Button { Text = "Assign Revit materials to selected family..." }, 210, 70, 290, 27, TL);
            btnMat.Click += delegate { AssignMaterials(); };

            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.RowHeadersVisible = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.BackgroundColor = SystemColors.Window;
            _grid.DataError += delegate (object s, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };

            _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Import", Width = 55 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Family name", Width = 190 });
            _grid.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "Revit category", Width = 140, DataSource = FamilyBuilder.CategoryNames });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Triangles (before > after)", Width = 170, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Size (mm)", Width = 130, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Status", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, ReadOnly = true });
            Place(_grid, 12, 104, 876, 300, AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right);

            _rbColor.Text = "Coloured model (colours from 3ds Max)";
            _rbColor.Checked = true;
            _rbWhite.Text = "White model (technical drawings)";
            Place(_rbColor, 12, 416, 280, 22, BL);
            Place(_rbWhite, 12, 440, 280, 22, BL);

            _cbContour.Text = "Black contours";
            _cbContour.Checked = true;
            _cbPlanes.Text = "Reference planes for dimensions / alignment (DI / AL)";
            _cbPlanes.Checked = true;
            Place(_cbContour, 320, 416, 200, 22, BL);
            Place(_cbPlanes, 320, 440, 360, 22, BL);

            _cbLoad.Text = "Load created families into the open project";
            _cbLoad.Checked = true;
            _cbDelete.Text = "Delete .dxf / manifest after success";
            Place(_cbLoad, 600, 416, 290, 22, BL);
            Place(_cbDelete, 600, 440, 290, 22, BL);

            Place(_pb, 12, 476, 876, 12, BLR);
            _lbl.Text = "Ready.";
            _lbl.AutoSize = false;
            Place(_lbl, 12, 494, 876, 20, BLR);

            _btnRun.Text = "CREATE FAMILIES (.RFA) AND LOAD";
            _btnRun.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            _btnRun.BackColor = Color.FromArgb(46, 125, 200);
            _btnRun.ForeColor = Color.White;
            _btnRun.FlatStyle = FlatStyle.Flat;
            Place(_btnRun, 12, 522, 780, 42, BLR);
            _btnRun.Click += delegate { RunBuild(); };

            var btnClose = Place(new Button { Text = "Close" }, 800, 522, 88, 42, AnchorStyles.Bottom | AnchorStyles.Right);
            btnClose.Click += delegate { Close(); };
        }

        void AssignMaterials()
        {
            if (_grid.CurrentRow == null || !(_grid.CurrentRow.Tag is ModelManifest))
            {
                MessageBox.Show(this, "Click a family row first.", "Assign materials");
                return;
            }
            Autodesk.Revit.DB.Document doc = null;
            try { var ui = _uiapp.ActiveUIDocument; if (ui != null) doc = ui.Document; } catch { }
            if (doc == null || doc.IsFamilyDocument)
            {
                MessageBox.Show(this, "Open a Revit project first: the materials are taken from the project.", "Assign materials");
                return;
            }
            ModelManifest mf = (ModelManifest)_grid.CurrentRow.Tag;
            using (var dlg = new MaterialMapForm(mf, FamilyBuilder.ProjectMaterialNames(doc)))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    int n = 0;
                    foreach (string v in mf.MaterialOverrides.Values) if (!string.IsNullOrEmpty(v)) n++;
                    _grid.CurrentRow.Cells[5].Value = n > 0 ? n + " Revit material(s) assigned" : "Ready";
                }
            }
        }

        void SetAllChecked(bool v)
        {
            foreach (DataGridViewRow r in _grid.Rows) r.Cells[0].Value = v;
        }

        void LoadList()
        {
            _grid.Rows.Clear();
            string dir = _txtDir.Text.Trim();
            List<ModelManifest> list = ModelManifest.LoadFolder(dir);
            string[] names = FamilyBuilder.CategoryNames;
            string rfaDir = Path.Combine(dir, "Families");

            foreach (ModelManifest mf in list)
            {
                string cat = Array.IndexOf(names, mf.Category) >= 0 ? mf.Category : "Generic Models";
                string tris = mf.TrisBefore.ToString("N0") + "  >  " + mf.TrisAfter.ToString("N0");
                string size = mf.SizeX.ToString("0") + " x " + mf.SizeY.ToString("0") + " x " + mf.SizeZ.ToString("0");
                bool exists = File.Exists(Path.Combine(rfaDir, ModelManifest.SafeFileName(mf.Name) + ".rfa"));
                int i = _grid.Rows.Add(true, mf.Name, cat, tris, size, exists ? ".rfa already exists (will be overwritten)" : "Ready");
                _grid.Rows[i].Tag = mf;
            }
            _lbl.Text = "Found " + list.Count + " model(s) in " + dir;
            _pb.Value = 0;
        }

        void RunBuild()
        {
            _grid.EndEdit();
            string dir = _txtDir.Text.Trim();
            Settings.SaveDir(dir);

            var opt = new BuildOptions
            {
                Colored = _rbColor.Checked,
                BlackContours = _cbContour.Checked,
                RefPlanes = _cbPlanes.Checked,
                LoadIntoProject = _cbLoad.Checked,
                DeleteSource = _cbDelete.Checked
            };

            Autodesk.Revit.DB.Document doc = null;
            try { var ui = _uiapp.ActiveUIDocument; if (ui != null) doc = ui.Document; } catch { }
            if (opt.LoadIntoProject && (doc == null || doc.IsFamilyDocument))
            {
                opt.LoadIntoProject = false;
                _lbl.Text = "No project is open: families will be created but not loaded.";
            }

            string rfaDir = Path.Combine(dir, "Families");
            var log = new List<string>();

            var rows = new List<DataGridViewRow>();
            foreach (DataGridViewRow r in _grid.Rows)
                if (r.Cells[0].Value is bool && (bool)r.Cells[0].Value) rows.Add(r);

            if (rows.Count == 0) { _lbl.Text = "Nothing selected."; return; }

            _btnRun.Enabled = false;
            int done = 0, failed = 0;
            foreach (DataGridViewRow r in rows)
            {
                ModelManifest mf = (ModelManifest)r.Tag;
                mf.Name = Convert.ToString(r.Cells[1].Value);
                mf.Category = Convert.ToString(r.Cells[2].Value);
                r.Cells[5].Value = "Building...";
                _lbl.Text = "Building " + mf.Name + " ...";
                System.Windows.Forms.Application.DoEvents();

                try
                {
                    FamilyBuilder.Build(_uiapp, doc, mf, opt, rfaDir, log);
                    r.Cells[5].Value = opt.LoadIntoProject ? "Created and loaded" : "Created";
                    done++;
                }
                catch (Exception ex)
                {
                    r.Cells[5].Value = "ERROR: " + ex.Message;
                    failed++;
                }
                _pb.Value = (int)(100.0 * (done + failed) / rows.Count);
                System.Windows.Forms.Application.DoEvents();
            }
            _btnRun.Enabled = true;
            _lbl.Text = "Finished: " + done + " ok, " + failed + " failed. Families folder: " + rfaDir;

            if (log.Count > 0)
            {
                int n = Math.Min(log.Count, 15);
                MessageBox.Show(this, string.Join("\n", log.GetRange(0, n).ToArray()) + (log.Count > n ? "\n..." : ""),
                                "Notes from the build", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }
}
