// KC Overlay Native Win7 — sincronizar, 2026-12-25. GPL-3.0.
using System;
using System.Windows.Forms;
namespace KCNative
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
