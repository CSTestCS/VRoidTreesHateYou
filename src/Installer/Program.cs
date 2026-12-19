using System;
using System.Windows.Forms;

namespace VRoidTreesHateYou.Installer
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            string game = null;
            foreach (var a in args)
                if (a.StartsWith("--game=", StringComparison.OrdinalIgnoreCase)) game = a.Substring(7).Trim('"');

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (_, e) =>
                MessageBox.Show(e.Exception.Message, "VRoid Avatar Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Application.Run(new MainForm(game));
        }
    }
}
