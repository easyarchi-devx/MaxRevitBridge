using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace MaxRevitBridge
{
    /// <summary>Lets the user replace each exported 3ds Max colour with a material from the Revit project.</summary>
    public class MaterialMapForm : Form
    {
        const string UseMax = "(use 3ds Max colour)";
        readonly ModelManifest _mf;
        readonly DataGridView _grid = new DataGridView();

        public MaterialMapForm(ModelManifest mf, List<string> projectMaterials)
        {
            _mf = mf;
            Text = "Assign Revit materials - " + mf.Name;
            ClientSize = new Size(640, 400);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;

            var items = new List<string> { UseMax };
            items.AddRange(projectMaterials);

            var hint = new Label
            {
                Text = "Each row is one colour layer exported from 3ds Max. Pick a project material to replace it " +
                       "(its appearance is copied into the family), or keep the 3ds Max colour.",
                Dock = DockStyle.Top, Height = 44, Padding = new Padding(8, 8, 8, 0)
            };

            _grid.Dock = DockStyle.Fill;
            _grid.AllowUserToAddRows = false;
            _grid.RowHeadersVisible = false;
            _grid.SelectionMode = DataGridViewSelectionMode.CellSelect;
            _grid.BackgroundColor = SystemColors.Window;
            _grid.DataError += delegate (object s, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "3ds Max colour", Width = 210, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Layer", Width = 150, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "Revit material", Width = 250, DataSource = items });

            foreach (LayerInfo li in mf.Layers)
            {
                string label = "RGB " + li.R + ", " + li.G + ", " + li.B + (li.Transparency > 0 ? "   transp. " + li.Transparency + "%" : "");
                int i = _grid.Rows.Add(label, li.Layer, UseMax);
                Color c = Color.FromArgb(li.R, li.G, li.B);
                _grid.Rows[i].Cells[0].Style.BackColor = c;
                _grid.Rows[i].Cells[0].Style.ForeColor = (c.R * 0.3 + c.G * 0.59 + c.B * 0.11) > 140 ? Color.Black : Color.White;
                string cur;
                if (mf.MaterialOverrides.TryGetValue(li.Layer, out cur) && items.Contains(cur))
                    _grid.Rows[i].Cells[2].Value = cur;
            }

            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90 };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90 };
            var clear = new Button { Text = "Reset all", Width = 90 };
            clear.Click += delegate { foreach (DataGridViewRow r in _grid.Rows) r.Cells[2].Value = UseMax; };
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
            bottom.Controls.Add(cancel);
            bottom.Controls.Add(ok);
            bottom.Controls.Add(clear);

            Controls.Add(_grid);
            Controls.Add(bottom);
            Controls.Add(hint);
            AcceptButton = ok;
            CancelButton = cancel;
            ok.Click += delegate { Save(); };
        }

        void Save()
        {
            _grid.EndEdit();
            _mf.MaterialOverrides.Clear();
            foreach (DataGridViewRow r in _grid.Rows)
            {
                string layer = Convert.ToString(r.Cells[1].Value);
                string mat = Convert.ToString(r.Cells[2].Value);
                if (!string.IsNullOrEmpty(mat) && mat != UseMax) _mf.MaterialOverrides[layer] = mat;
            }
        }
    }
}
