using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace OucAutoNet
{
    internal sealed class Setup : Form
    {
        private readonly ComboBox radios = Choice();
        private readonly ComboBox networks = Choice();
        private readonly ComboBox campuses = Choice();
        private readonly TextBox account = new TextBox();
        private readonly TextBox password = new TextBox { UseSystemPasswordChar = true };
        private readonly CheckBox monitor = new CheckBox { Text = "联网后持续监测，掉线时自动重连", AutoSize = true };
        private readonly CheckBox autoLogin = new CheckBox { Text = "OUC-AUTO 要求网页登录时，使用账号补登", AutoSize = true };
        private readonly TableLayoutPanel login = Grid();
        private readonly Label hint = Note();
        private readonly Label status = Note();
        private readonly Button save = new Button { Text = "保存配置", AutoSize = true };
        private readonly Timer refresh = new Timer { Interval = 1000 };
        private Settings saved;

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--boot") return Connect.Run();
            if (args.Length != 0) return 2;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                using (var window = new Setup(new Startup().Read(), ReadRadios())) Application.Run(window);
                return 0;
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, "无法打开校园网配置", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static ComboBox Choice()
        {
            return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        }

        private static Label Note()
        {
            return new Label { AutoSize = true, MaximumSize = new Size(425, 0), Margin = new Padding(3, 7, 3, 9) };
        }

        private static TableLayoutPanel Grid()
        {
            var grid = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2 };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 336));
            return grid;
        }

        private static void Row(TableLayoutPanel grid, string label, Control field)
        {
            int row = grid.RowCount++;
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
            field.Dock = DockStyle.Fill;
            field.Margin = new Padding(3, 4, 3, 4);
            grid.Controls.Add(field, 1, row);
        }

        private static void FullRow(TableLayoutPanel grid, Control item)
        {
            grid.Controls.Add(item, 0, grid.RowCount++);
            grid.SetColumnSpan(item, 2);
        }

        private static List<Radio> ReadRadios()
        {
            try { using (var wifi = new Wifi()) return wifi.Radios(); }
            catch (Win32Exception error) { throw new InvalidOperationException("无法读取无线网卡，请启用 Windows WLAN AutoConfig 服务。\n" + error.Message); }
        }

        private Setup(Settings saved, List<Radio> adapters)
        {
            this.saved = saved;
            Text = "OUC 校园网 · 开机自动连接";
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var body = Grid();
            body.Padding = new Padding(18);
            Controls.Add(body);
            if (adapters.Count == 0) throw new InvalidOperationException("未找到无线网卡。请接入或启用实验室电脑的 Wi-Fi 网卡后重试。");
            radios.Items.AddRange(adapters.ToArray());
            Radio previous = saved == null ? null : adapters.FirstOrDefault(r => r.Id == saved.Adapter);
            radios.SelectedItem = previous ?? adapters[0];
            if (adapters.Count > 1) Row(body, "无线网卡", radios);

            networks.Items.AddRange(new[] { Defaults.Auto, Defaults.Wifi });
            networks.SelectedItem = saved == null ? Defaults.Auto : saved.Ssid;
            Row(body, "开机连接", networks);
            FullRow(body, hint);
            autoLogin.Checked = saved != null && saved.Ssid == Defaults.Auto && saved.HasCredentials;
            FullRow(body, autoLogin);
            campuses.Items.AddRange(new[] { "崂山 / 鱼山 / 浮山", "西海岸" });
            campuses.SelectedIndex = saved != null && saved.PortalHost == Defaults.WestCoast ? 1 : 0;
            account.Text = saved == null ? "" : saved.Account;
            login.Margin = Padding.Empty;
            Row(login, "实验室校区", campuses);
            Row(login, "校园网账号", account);
            Row(login, "校园网密码", password);
            FullRow(body, login);
            monitor.Checked = saved == null ? Defaults.MonitorByDefault : saved.Monitor;
            FullRow(body, monitor);
            FullRow(body, status);
            var buttons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, WrapContents = false };
            var close = new Button { Text = "关闭", AutoSize = true, DialogResult = DialogResult.Cancel };
            buttons.Controls.AddRange(new Control[] { save, close });
            FullRow(body, buttons);
            AcceptButton = save;
            CancelButton = close;
            close.Click += delegate { Close(); };
            networks.SelectedIndexChanged += delegate { ShowMode(); };
            autoLogin.CheckedChanged += delegate { ShowMode(); };
            save.Click += Save;
            refresh.Tick += delegate { ShowStatus(); };
            FormClosed += delegate { refresh.Dispose(); };
            ShowMode();
            ShowStatus();
        }

        private void ShowMode()
        {
            bool wifi = (string)networks.SelectedItem == Defaults.Wifi;
            autoLogin.Visible = !wifi;
            login.Visible = wifi || autoLogin.Checked;
            hint.Text = wifi
                ? "门户要求登录时，程序会使用下方的校园网账号认证。"
                : "首次连接 OUC-AUTO 时，请在学校网页上登录并绑定网卡。绑定后通常可以免密重连。";
            if ((wifi || autoLogin.Checked) && saved != null && saved.HasCredentials)
                hint.Text += " 沿用同一账号时，密码可留空。";
        }

        private void ShowStatus()
        {
            string text = Connect.LastStatus();
            if (text != "") status.Text = "最近一次联网\n" + text;
            status.Visible = status.Text.Length > 0;
        }

        private Settings ReadSelection()
        {
            var settings = new Settings {
                Adapter = ((Radio)radios.SelectedItem).Id, Ssid = (string)networks.SelectedItem, Monitor = monitor.Checked
            };
            if (settings.Ssid == Defaults.Wifi || autoLogin.Checked)
            {
                settings.PortalHost = campuses.SelectedIndex == 1 ? Defaults.WestCoast : Defaults.ThreeCampuses;
                settings.Account = account.Text.Trim();
                settings.Password = password.Text;
                if (settings.Password == "" && saved != null && saved.HasCredentials && settings.Account == saved.Account)
                    settings.Password = saved.Password;
                if (settings.Account == "" || string.IsNullOrEmpty(settings.Password))
                    throw new InvalidOperationException("请填写校园网上网账号和密码。");
            }
            return settings;
        }

        private void Save(object sender, EventArgs e)
        {
            try
            {
                Settings settings = ReadSelection();
                var startup = new Startup();
                startup.Install(settings);
                saved = settings;
                password.Clear();
                ShowMode();
                string action = settings.Monitor ? "立即联网并开始监测" : "立即试连";
                var test = MessageBox.Show(this, "配置完成。Windows 下次开机时会连接 " + settings.Ssid +
                    (settings.Monitor ? "，并持续监测。" : "。") +
                    "\n\n选择“是”" + action + "，选择“否”在下次开机时生效。现在联网可能切换当前 Wi-Fi，并中断远程会话。",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Information, MessageBoxDefaultButton.Button2);
                if (test == DialogResult.No) { Close(); return; }
                startup.StartNow();
                status.Text = "联网任务已启动，可以关闭此窗口。";
                status.Visible = true;
                refresh.Start();
            }
            catch (Exception error) { MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
    }
}
