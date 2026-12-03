// ClaudeGo - a small Windows app for running Claude Code on an OpenCode Go subscription.
// Single exe: WinForms + WebView2. The UI (web/index.html) is served from the virtual origin
// https://claudego.local/ straight out of the exe; /api/* is answered in C# (Backend.cs).
// No local HTTP server, no Node.
//
// Build: build.ps1 (C# 5 compiler that ships with Windows - no $"", no ?., no nameof).
// Unofficial - not affiliated with Anthropic or OpenCode.  MIT License, (c) 2026 Ehab Mansour.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: AssemblyTitle("ClaudeGo")]
[assembly: AssemblyProduct("ClaudeGo")]
[assembly: AssemblyDescription("Claude Code on your OpenCode Go subscription")]
[assembly: AssemblyCompany("Ehab Mansour")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Ehab Mansour. MIT License.")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyInformationalVersion("1.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.6.2")]

namespace ClaudeGo
{
    sealed class Options
    {
        public bool Demo, DevTools;
        public string Shot, SelfTest, Home, InstallTest, Error;

        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                Func<string> next = () => i + 1 < args.Length ? args[++i] : null;
                if (a == "--demo") o.Demo = true;
                else if (a == "--devtools") o.DevTools = true;
                else if (a == "--shot") { o.Shot = next(); if (o.Shot == null) o.Error = "--shot needs a folder"; }
                else if (a == "--selftest") { o.SelfTest = next(); if (o.SelfTest == null) o.Error = "--selftest needs a file"; }
                else if (a == "--home") { o.Home = next(); if (o.Home == null) o.Error = "--home needs a folder"; }
                else if (a == "--install-test") { o.InstallTest = next(); if (o.InstallTest == null) o.Error = "--install-test needs a folder"; }
                else o.Error = "Unknown option: " + args[i];
            }
            if (o.Shot != null && !o.Demo) o.Error = "--shot only works together with --demo";
            if (o.Home != null) o.Home = Path.GetFullPath(o.Home);
            if (o.Shot != null) o.Shot = Path.GetFullPath(o.Shot);
            if (o.SelfTest != null) o.SelfTest = Path.GetFullPath(o.SelfTest);
            if (o.InstallTest != null) o.InstallTest = Path.GetFullPath(o.InstallTest);
            return o;
        }
    }

    static class Program
    {
        public const string Version = "1.0.0";
        public const string WebView2SdkVersion = "1.0.4370.26";   // must match build.ps1
        public const string RepoUrl = "https://github.com/ehabmansour1/ClaudeGo";
        public const string WebView2Download = "https://developer.microsoft.com/microsoft-edge/webview2/";
        public static int ExitCode;

        static readonly Dictionary<string, Assembly> loaded = new Dictionary<string, Assembly>();

        [STAThread]
        static int Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbedded;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

            var opt = Options.Parse(args);
            if (opt.Error != null)
            {
                MessageBox.Show(opt.Error + "\n\nOptions: --demo [--shot <folder>], --selftest <file>, --home <dir>, --install-test <dir>, --devtools",
                    "ClaudeGo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 2;
            }
            string home = opt.Home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (opt.InstallTest != null)
            {
                Directory.CreateDirectory(opt.InstallTest);
                return Installer.RunTest(opt.InstallTest);
            }
            if (opt.SelfTest != null) return Backend.RunSelfTest(opt.SelfTest, home, opt.Home != null);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (opt.Demo) return RunWindow(opt, home);   // demo runs side by side with the real app

            bool created;
            using (var mutex = new Mutex(true, "Local\\ClaudeGo.SingleInstance", out created))
            {
                if (!created) { FocusExisting(); return 0; }
                return RunWindow(opt, home);
            }
        }

        // Kept out of Main so that the WebView2 assemblies are only resolved after the hook is in place.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static int RunWindow(Options opt, string home)
        {
            var backend = new Backend(home, opt.Home != null, opt.Demo);
            Application.Run(new MainForm(opt, backend));
            return ExitCode;
        }

        static Assembly ResolveEmbedded(object sender, ResolveEventArgs e)
        {
            string name = new AssemblyName(e.Name).Name;
            if (name != "Microsoft.Web.WebView2.Core" && name != "Microsoft.Web.WebView2.WinForms") return null;
            lock (loaded)
            {
                Assembly a;
                if (loaded.TryGetValue(name, out a)) return a;
                byte[] bytes = Resource(name + ".dll");
                if (bytes == null) return null;
                a = Assembly.Load(bytes);
                loaded[name] = a;
                return a;
            }
        }

        public static byte[] Resource(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) return null;
                using (var ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    return ms.ToArray();
                }
            }
        }

        /// <summary>Writes WebView2Loader.dll next to nothing else, under %LOCALAPPDATA%\ClaudeGo\runtime-SDK.</summary>
        public static string ExtractLoader()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ClaudeGo", "runtime-" + WebView2SdkVersion);
            string dll = Path.Combine(dir, "WebView2Loader.dll");
            byte[] bytes = Resource("WebView2Loader.dll");
            if (!LoaderOk(dll, bytes.Length))
            {
                Directory.CreateDirectory(dir);
                string tmp = dll + "." + Process.GetCurrentProcess().Id + ".tmp";
                try
                {
                    File.WriteAllBytes(tmp, bytes);
                    if (File.Exists(dll)) File.Delete(dll);
                    File.Move(tmp, dll);
                }
                // Another instance won the race (its copy may already be loaded and locked): fine if it is complete.
                catch (IOException) { if (!LoaderOk(dll, bytes.Length)) throw; }
                catch (UnauthorizedAccessException) { if (!LoaderOk(dll, bytes.Length)) throw; }
                finally
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            }
            return dir;
        }

        static bool LoaderOk(string dll, long length)
        {
            try { return File.Exists(dll) && new FileInfo(dll).Length == length; } catch { return false; }
        }

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

        static void FocusExisting()
        {
            var me = Process.GetCurrentProcess();
            foreach (var p in Process.GetProcessesByName(me.ProcessName))
            {
                try
                {
                    if (p.Id == me.Id || p.MainWindowHandle == IntPtr.Zero) continue;
                    if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9 /*SW_RESTORE*/);
                    SetForegroundWindow(p.MainWindowHandle);
                    return;
                }
                catch { }
            }
        }

        public static void OpenInBrowser(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "https" && u.Scheme != "http")) return;
            try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); } catch { }
        }
    }

    sealed class MainForm : Form
    {
        const string Origin = "https://claudego.local/";
        readonly Options opt;
        readonly Backend backend;
        readonly WebView2 web = new WebView2();
        readonly Panel message = new Panel();
        readonly Label status = new Label();
        readonly bool dark;

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

        public MainForm(Options opt, Backend backend)
        {
            this.opt = opt;
            this.backend = backend;
            Text = "ClaudeGo";
            dark = opt.Shot != null || SystemDark();
            if (opt.Shot != null)
            {
                FormBorderStyle = FormBorderStyle.FixedSingle;
                MaximizeBox = false;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                Location = new Point(40, 40);
                ClientSize = new Size(ShotRunner.Width, ShotRunner.Height);
            }
            else
            {
                StartPosition = FormStartPosition.CenterScreen;
                Size = new Size(1200, 920);
                var wa = Screen.PrimaryScreen.WorkingArea;
                if (Height > wa.Height) Height = wa.Height;
                if (Width > wa.Width) Width = wa.Width;
                MinimumSize = new Size(560, 480);
            }
            BackColor = dark ? Color.FromArgb(14, 17, 22) : Color.FromArgb(246, 247, 249);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            message.Dock = DockStyle.Fill;
            status.Dock = DockStyle.Fill;
            status.TextAlign = ContentAlignment.MiddleCenter;
            status.Font = new Font("Segoe UI", 11f);
            status.ForeColor = dark ? Color.FromArgb(139, 148, 163) : Color.FromArgb(99, 107, 120);
            status.Text = "Starting…";
            message.Controls.Add(status);
            Controls.Add(message);

            web.Dock = DockStyle.Fill;
            web.DefaultBackgroundColor = BackColor;
            web.Visible = false;
            Controls.Add(web);

            Load += async (s, e) => await StartAsync();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (dark)
            {
                int on = 1;
                if (DwmSetWindowAttribute(Handle, 20 /*DWMWA_USE_IMMERSIVE_DARK_MODE*/, ref on, 4) != 0)
                    DwmSetWindowAttribute(Handle, 19 /*pre-20H1 value*/, ref on, 4);
            }
        }

        static bool SystemDark()
        {
            try
            {
                object v = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
                return v is int && (int)v == 0;
            }
            catch { return false; }
        }

        void ShowRuntimeMissing()
        {
            status.Text = "ClaudeGo needs the Microsoft Edge WebView2 Runtime.\n" +
                          "It is part of Windows 11 and most Windows 10 PCs, but it is missing here.";
            status.Dock = DockStyle.Top;
            status.Height = 140;
            status.TextAlign = ContentAlignment.BottomCenter;
            var link = new LinkLabel();
            link.Text = "Download the WebView2 Runtime (Evergreen) from Microsoft";
            link.Font = new Font("Segoe UI", 11f);
            link.TextAlign = ContentAlignment.TopCenter;
            link.Dock = DockStyle.Top;
            link.Height = 60;
            link.Padding = new Padding(0, 14, 0, 0);
            link.LinkColor = dark ? Color.FromArgb(45, 212, 191) : Color.FromArgb(15, 148, 136);
            link.LinkClicked += (s, e) => Program.OpenInBrowser(Program.WebView2Download);
            message.Controls.Add(link);
            link.BringToFront();
            var then = new Label();
            then.Text = "Install it, then open ClaudeGo again.";
            then.Font = new Font("Segoe UI", 10f);
            then.ForeColor = status.ForeColor;
            then.TextAlign = ContentAlignment.TopCenter;
            then.Dock = DockStyle.Top;
            then.Height = 40;
            message.Controls.Add(then);
            then.BringToFront();
        }

        async Task StartAsync()
        {
            CoreWebView2Environment env;
            try
            {
                CoreWebView2Environment.SetLoaderDllFolderPath(Program.ExtractLoader());
                string version = null;
                try { version = CoreWebView2Environment.GetAvailableBrowserVersionString(); }
                catch (WebView2RuntimeNotFoundException) { }
                if (string.IsNullOrEmpty(version)) { ShowRuntimeMissing(); Done(3); return; }

                string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ClaudeGo", opt.Demo ? "WebView2-demo" : "WebView2");
                env = await CoreWebView2Environment.CreateAsync(null, data, new CoreWebView2EnvironmentOptions());
                await web.EnsureCoreWebView2Async(env);
            }
            catch (WebView2RuntimeNotFoundException) { ShowRuntimeMissing(); Done(3); return; }
            catch (Exception ex)
            {
                status.Text = "ClaudeGo could not start its window:\n" + ex.Message;
                Done(1, ex);
                return;
            }

            var cw = web.CoreWebView2;
            var s = cw.Settings;
            s.IsStatusBarEnabled = false;
            s.AreDefaultContextMenusEnabled = false;
            s.AreDevToolsEnabled = opt.DevTools;
            s.IsZoomControlEnabled = opt.Shot == null;
            s.IsPasswordAutosaveEnabled = false;
            s.IsGeneralAutofillEnabled = false;
            s.IsBuiltInErrorPageEnabled = true;
            s.IsReputationCheckingRequired = false;   // no SmartScreen lookups: the page is local and never navigates away
            if (opt.Shot != null) cw.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;

            cw.AddWebResourceRequestedFilter(Origin + "*", CoreWebView2WebResourceContext.All);
            cw.WebResourceRequested += OnWebResourceRequested;
            cw.NavigationStarting += (o, a) =>
            {
                if (a.Uri.StartsWith(Origin, StringComparison.OrdinalIgnoreCase)) return;
                a.Cancel = true;
                Program.OpenInBrowser(a.Uri);
            };
            cw.NewWindowRequested += (o, a) =>
            {
                a.Handled = true;
                Program.OpenInBrowser(a.Uri);
            };
            cw.DocumentTitleChanged += (o, a) => { Text = "ClaudeGo"; };
            bool first = true;
            cw.NavigationCompleted += async (o, a) =>
            {
                message.Visible = false;
                web.Visible = true;
                if (!first || opt.Shot == null) return;
                first = false;
                try
                {
                    await ShotRunner.Run(this, web, backend, opt.Shot);
                    Done(0);
                }
                catch (Exception ex) { Done(1, ex); }
            };

            string q = opt.Shot != null ? "?theme=dark&shot=1" : "";
            cw.Navigate(Origin + q);
        }

        /// <summary>In --shot mode: record the exit code and close. Otherwise the window stays open.</summary>
        void Done(int code, Exception ex = null)
        {
            if (opt.Shot == null) return;
            Program.ExitCode = code;
            if (ex != null)
            {
                // Into %TEMP%, not the shot folder (docs/ in the repo): the text can hold local paths.
                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "ClaudeGo-shot-error.txt"), ex.ToString()); } catch { }
            }
            BeginInvoke(new Action(Close));
        }

        // ---- virtual origin: index.html + /api/* --------------------------------------------------

        static CoreWebView2WebResourceResponse Respond(CoreWebView2Environment env, int status, string contentType, byte[] body)
        {
            string reason = status == 200 ? "OK" : status == 404 ? "Not Found" : status == 403 ? "Forbidden" : "Error";
            string headers = "Content-Type: " + contentType + "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff";
            if (contentType.StartsWith("text/html"))
                headers += "\r\nContent-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; " +
                           "connect-src 'self'; img-src 'self' data:; base-uri 'none'; form-action 'none'";
            return env.CreateWebResourceResponse(new MemoryStream(body), status, reason, headers);
        }

        static CoreWebView2WebResourceResponse RespondJson(CoreWebView2Environment env, int status, string json)
        {
            return Respond(env, status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
        }

        async void OnWebResourceRequested(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            var env = web.CoreWebView2.Environment;
            CoreWebView2Deferral deferral = null;
            try
            {
                var req = e.Request;
                var uri = new Uri(req.Uri);
                string path = uri.AbsolutePath;
                string method = (req.Method ?? "GET").ToUpperInvariant();

                if (method == "GET" && (path == "/" || path == "/index.html"))
                {
                    e.Response = Respond(env, 200, "text/html; charset=utf-8", Program.Resource("index.html"));
                    return;
                }
                if (!path.StartsWith("/api/"))
                {
                    e.Response = Respond(env, 404, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("not found"));
                    return;
                }
                if (method == "POST")
                {
                    bool header = req.Headers.Contains("X-Panel") && req.Headers.GetHeader("X-Panel") == "1";
                    if (!header) { e.Response = RespondJson(env, 403, "{\"error\":\"missing header\"}"); return; }
                }
                string body = null;
                if (req.Content != null)
                {
                    using (var r = new StreamReader(req.Content, Encoding.UTF8)) body = r.ReadToEnd();
                }
                deferral = e.GetDeferral();
                ApiResult result = await backend.Handle(method, path, uri.Query.TrimStart('?'), body);
                e.Response = RespondJson(env, result.Status, result.Json);   // back on the UI thread here
            }
            catch (Exception ex)
            {
                try { e.Response = RespondJson(env, 500, Backend.Json.Serialize(new Dictionary<string, object> { { "error", ex.Message } })); }
                catch { }
            }
            finally
            {
                if (deferral != null) deferral.Complete();
            }
        }
    }
}
