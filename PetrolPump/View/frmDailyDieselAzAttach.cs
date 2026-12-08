using System;
using System.Drawing;
using System.Windows.Forms;
using ZaibPetroleumService.Services;

namespace ZaibPetroleumService.View
{
    /// <summary>
    /// Daily Diesel: customer select → uske sath AZ Out attach (NK+AZ alag rehta hai).
    /// </summary>
    public class frmDailyDieselAzAttach : Form
    {
        private readonly ListBox _list;
        private readonly ComboBox _cmbCustomer;

        public frmDailyDieselAzAttach()
        {
            Text = "Daily Diesel — AZ Attach";
            Width = 480;
            Height = 500;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Color.FromArgb(24, 28, 48);
            ForeColor = Color.White;

            Controls.Add(new Label
            {
                Text = "Customer select karein → Out pe AZ dikhega (us customer ke ledger mein).\nNK+AZ alag. Har attached customer ka AZ alag.",
                Left = 16,
                Top = 10,
                Width = 440,
                Height = 44,
                Font = new Font("Segoe UI Semibold", 9f, FontStyle.Bold),
                ForeColor = Color.Gold
            });

            _list = new ListBox
            {
                Left = 16,
                Top = 60,
                Width = 430,
                Height = 260,
                Font = new Font("Segoe UI", 12f),
                BackColor = Color.FromArgb(36, 40, 64),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            Controls.Add(_list);

            Controls.Add(new Label
            {
                Text = "Add Customer:",
                Left = 16,
                Top = 336,
                Width = 120,
                Height = 22,
                ForeColor = Color.Silver
            });

            _cmbCustomer = new ComboBox
            {
                Left = 140,
                Top = 332,
                Width = 200,
                Height = 32,
                DropDownStyle = ComboBoxStyle.DropDown,
                Font = new Font("Segoe UI Semibold", 11f),
                BackColor = Color.White,
                ForeColor = Color.Black,
                AutoCompleteMode = AutoCompleteMode.SuggestAppend,
                AutoCompleteSource = AutoCompleteSource.ListItems
            };
            Controls.Add(_cmbCustomer);

            var btnAdd = MakeBtn("Attach", 350, 330, 96, Color.FromArgb(40, 120, 70));
            btnAdd.Click += (s, e) =>
            {
                string n = (_cmbCustomer.Text ?? "").Trim();
                if (n.Length == 0)
                {
                    MessageBox.Show("Customer select/likhein (Add Customer list se).", "AZ Attach");
                    return;
                }
                try
                {
                    DailyDieselAzAttachStore.Add(n);
                    _cmbCustomer.Text = "";
                    Reload();
                    MessageBox.Show(
                        "'" + n + "' attach.\nDaily Diesel mein yeh Name → In; Out pe AZ (uske ledger mein).",
                        "AZ Attach");
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "AZ Attach");
                }
            };
            Controls.Add(btnAdd);

            var btnDel = MakeBtn("Remove", 16, 380, 120, Color.FromArgb(140, 50, 50));
            btnDel.Click += (s, e) =>
            {
                string n = _list.SelectedItem as string;
                if (string.IsNullOrWhiteSpace(n))
                {
                    MessageBox.Show("List se naam select karein.", "AZ Attach");
                    return;
                }
                if (MessageBox.Show("Remove AZ attach for '" + n + "'?", "AZ Attach",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
                try
                {
                    DailyDieselAzAttachStore.Delete(n);
                    Reload();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "AZ Attach");
                }
            };
            Controls.Add(btnDel);

            var btnClose = MakeBtn("Close", 350, 380, 96, Color.FromArgb(70, 70, 90));
            btnClose.Click += (s, e) => Close();
            Controls.Add(btnClose);

            Controls.Add(new Label
            {
                Text = "Report/grid: Out rows pe Name = AZ (attached customer ke andar).",
                Left = 16,
                Top = 430,
                Width = 430,
                Height = 28,
                ForeColor = Color.FromArgb(180, 180, 200),
                Font = new Font("Segoe UI", 8.5f)
            });

            Load += (s, e) =>
            {
                ReloadCustomers();
                Reload();
            };
        }

        private static Button MakeBtn(string text, int x, int y, int w, Color bg)
        {
            return new Button
            {
                Text = text,
                Left = x,
                Top = y,
                Width = w,
                Height = 36,
                BackColor = bg,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI Semibold", 10f, FontStyle.Bold)
            };
        }

        private void ReloadCustomers()
        {
            _cmbCustomer.Items.Clear();
            foreach (string n in DailyDieselAzAttachStore.ListAddCustomerNames())
                _cmbCustomer.Items.Add(n);
        }

        private void Reload()
        {
            _list.Items.Clear();
            foreach (string n in DailyDieselAzAttachStore.ListActiveNames())
                _list.Items.Add(n);
        }
    }
}
