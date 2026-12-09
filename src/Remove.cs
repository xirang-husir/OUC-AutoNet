using System;
using System.Windows.Forms;

namespace OucAutoNet
{
    internal static class Remove
    {
        [STAThread]
        public static int Main()
        {
            Application.EnableVisualStyles();
            try
            {
                new Startup().Remove();
                MessageBox.Show("此电脑的 OUC 开机自动联网配置已取消。", "OUC 校园网", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, "取消配置失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }
}
