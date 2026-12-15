// TapaDelay - by revmpt
// Janela propria do app (WebView2, o motor do Edge que ja vem no Windows).
// Fechar a janela fecha o app; se estiver em live, o painel pede confirmacao antes.
// Minimizar manda pra bandeja e destroi a janela (o motor do Edge sai da memoria).
using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace TapaDelay
{
    static class WebViewLibs
    {
        static string dir;

        /// Extrai as DLLs do WebView2 (embutidas no .exe) e ensina o .NET a acha-las.
        public static void Install()
        {
            try
            {
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"TapaDelay\bin\" + Program.Version);
                string pa = (Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "").ToUpperInvariant();
                string arch = pa == "ARM64" ? "arm64" : (Environment.Is64BitProcess ? "x64" : "x86");
                Extract("Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.Core.dll");
                Extract("Microsoft.Web.WebView2.WinForms.dll", "Microsoft.Web.WebView2.WinForms.dll");
                Extract("WebView2Loader." + arch + ".dll", "WebView2Loader.dll");
            }
            catch (Exception) { }
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                string name = new AssemblyName(e.Name).Name;
                if (dir == null || !name.StartsWith("Microsoft.Web.WebView2")) return null;
                string p = Path.Combine(dir, name + ".dll");
                return File.Exists(p) ? Assembly.LoadFrom(p) : null;
            };
        }

        public static string Dir { get { return dir; } }

        static void Extract(string res, string file)
        {
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, file);
            using (var rs = Assembly.GetExecutingAssembly().GetManifestResourceStream("TapaDelay.lib." + res))
            {
                if (rs == null) return;
                if (File.Exists(path) && new FileInfo(path).Length == rs.Length) return;
                using (var fs = File.Create(path)) rs.CopyTo(fs);
            }
        }
    }

    class MainWindow : Form
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        readonly WebView2 web;
        readonly Func<bool> isLive;
        readonly Action quit;
        readonly Action toTray;
        bool forceClose, loaded, confirmPending;
        static bool loaderSet;
        public bool Failed;

        public MainWindow(string url, Icon icon, Func<bool> isLive, Action quit, Action toTray, Rectangle? bounds)
        {
            this.isLive = isLive;
            this.quit = quit;
            this.toTray = toTray;
            Text = "TapaDelay";
            Icon = icon;
            ClientSize = new Size(1040, 720);
            MinimumSize = new Size(440, 600);
            StartPosition = FormStartPosition.CenterScreen;
            if (bounds.HasValue && Screen.FromRectangle(bounds.Value).WorkingArea.IntersectsWith(bounds.Value))
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = bounds.Value;
            }
            BackColor = Color.FromArgb(20, 22, 26);

            // so pode ser chamado uma vez por execucao (a janela e recriada ao voltar da bandeja)
            if (!loaderSet) { CoreWebView2Environment.SetLoaderDllFolderPath(WebViewLibs.Dir); loaderSet = true; }
            web = new WebView2
            {
                Dock = DockStyle.Fill,
                DefaultBackgroundColor = Color.FromArgb(20, 22, 26),
                CreationProperties = new CoreWebView2CreationProperties
                {
                    UserDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"TapaDelay\janela")
                }
            };
            Controls.Add(web);
            web.CoreWebView2InitializationCompleted += (s, e) =>
            {
                if (!e.IsSuccess) { Failed = true; return; }
                var st = web.CoreWebView2.Settings;
                st.AreDevToolsEnabled = false;
                st.IsStatusBarEnabled = false;
                st.IsZoomControlEnabled = false;
                st.AreBrowserAcceleratorKeysEnabled = false;
                st.IsPasswordAutosaveEnabled = false;
                st.IsGeneralAutofillEnabled = false;
                web.CoreWebView2.NewWindowRequested += (o, a) => { a.Handled = true; };
                web.CoreWebView2.NavigationCompleted += (o, a) =>
                {
                    loaded = true;
                    if (confirmPending) { confirmPending = false; AskConfirmClose(); }
                };
                web.CoreWebView2.Navigate(url);
            };
            web.EnsureCoreWebView2Async(null);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int on = 1;
                DwmSetWindowAttribute(Handle, 20, ref on, 4);           // barra de titulo escura
                int caption = 0x001A1614;                                // #14161A (BGR)
                DwmSetWindowAttribute(Handle, 35, ref caption, 4);       // cor da barra (Windows 11)
                int text = 0x00EDE9E7;
                DwmSetWindowAttribute(Handle, 36, ref text, 4);
            }
            catch (Exception) { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!forceClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                if (isLive()) { AskConfirmClose(); return; }
                quit();
                return;
            }
            base.OnFormClosing(e);
        }

        public void AskConfirmClose()
        {
            BringUp();
            if (!loaded || web.CoreWebView2 == null) { confirmPending = true; return; }
            try { web.CoreWebView2.ExecuteScriptAsync("setTimeout(function(){ window.TD && TD.confirmClose(); }, 300)"); }
            catch (Exception) { }
        }

        public void BringUp()
        {
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized && !forceClose) BeginInvoke(toTray);
        }

        public void ForceClose()
        {
            forceClose = true;
            Close();
        }
    }
}
