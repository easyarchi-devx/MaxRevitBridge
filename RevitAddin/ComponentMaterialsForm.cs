using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace MaxRevitBridge
{
    internal enum AfterAction { None, Materials, ObjectStyles }

    internal class LayerRow
    {
        public string Name;
        public string Current = "";
        public int R = 160, G = 160, B = 160;
        public string NewMaterial;   // null/empty = leave unchanged
        public bool InProject = true;
    }

    /// <summary>
    /// Change the project material of each colour layer of a placed component
    /// (the same setting as Manage > Object Styles > Imported Objects), or jump to Revit's own material tools.
    /// </summary>
    internal class ComponentMaterialsForm : Form
    {
        const string Keep = "(keep current)";
        readonly List<LayerRow> _rows;
        readonly DataGridView _grid = new DataGridView();

        public AfterAction After = AfterAction.None;

        public ComponentMaterialsForm(string familyName, List<LayerRow> rows, List<string> projectMaterials)
        {
            _rows = rows;
            Text = "Component materials - " + familyName;
            ClientSize = new Size(780, 420);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;

            var items = new List<string> { Keep };
            items.AddRange(projectMaterials);

            var hint = new Label
            {
                Text = "Pick a project material for each colour layer. It is applied in the project (Object Styles > Imported Objects), " +
                       "so it updates instantly. To edit a material itself or create a new one, press 'Apply + open Revit Materials' " +
                       "and look for the material name shown in the table.",
                Dock = DockStyle.Top, Height = 52, Padding = new Padding(8, 8, 8, 0)
            };

            _grid.Dock = DockStyle.Fill;
            _grid.AllowUserToAddRows = false;
            _grid.RowHeadersVisible = false;
            _grid.BackgroundColor = SystemColors.Window;
            _grid.DataError += delegate (object s, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Colour", Width = 70, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Layer", Width = 220, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Current material", Width = 210, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "New project material", Width = 240, DataSource = items });

            foreach (LayerRow r in rows)
            {
                string cur = !r.InProject ? "(not in project Object Styles)" : (string.IsNullOrEmpty(r.Current) ? "(none)" : r.Current);
                int i = _grid.Rows.Add("", r.Name, cur, Keep);
                Color c = Color.FromArgb(r.R, r.G, r.B);
                _grid.Rows[i].Cells[0].Style.BackColor = c;
                _grid.Rows[i].Cells[0].Style.SelectionBackColor = c;
            }

            var ok = new Button { Text = "Apply", DialogResult = DialogResult.OK, Width = 80 };
            var mats = new Button { Text = "Apply + open Revit Materials", DialogResult = DialogResult.OK, Width = 200 };
            var styles = new Button { Text = "Apply + open Object Styles", DialogResult = DialogResult.OK, Width = 190 };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 80 };
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
            bottom.Controls.Add(cancel);
            bottom.Controls.Add(styles);
            bottom.Controls.Add(mats);
            bottom.Controls.Add(ok);

            Controls.Add(_grid);
            Controls.Add(bottom);
            Controls.Add(hint);
            AcceptButton = ok;
            CancelButton = cancel;
            ok.Click += delegate { Save(); After = AfterAction.None; };
            mats.Click += delegate { Save(); After = AfterAction.Materials; };
            styles.Click += delegate { Save(); After = AfterAction.ObjectStyles; };
        }

        void Save()
        {
            _grid.EndEdit();
            for (int i = 0; i < _rows.Count && i < _grid.Rows.Count; i++)
            {
                string v = Convert.ToString(_grid.Rows[i].Cells[3].Value);
                _rows[i].NewMaterial = (string.IsNullOrEmpty(v) || v == Keep) ? null : v;
            }
        }
    }
}
