// ClaudeGo - demo mode (--demo: sample data, no network calls, never touches your settings or launchers) and README screenshots (--shot).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ClaudeGo
{
    /// <summary>In-memory stand-in for profile.env, the Go API and the installer. Touches neither disk nor network.</summary>
    sealed class DemoData
    {
        public const string FakeKey = "oc_sk_demo00000000_xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx";
        public const string MaskedKey = "oc_sk_…demo";
        const string FakeHome = @"C:\Users\you";
        public const string FakeEnvFile = FakeHome + @"\.claude-go\profile.env";

        public readonly Dictionary<string, string> Env = new Dictionary<string, string>();
        public bool Installed = true;
        readonly DateTime started = DateTime.UtcNow;
        List<Dictionary<string, object>> catalog;

        public DemoData()
        {
            Env["GO_API_KEY"] = FakeKey;
            Env["GO_MODEL"] = Backend.DefaultModel;
            Env["GO_SONNET"] = Backend.DefaultSonnet;
            Env["GO_HAIKU"] = Backend.DefaultHaiku;
            Env["GO_SUBAGENT"] = Backend.DefaultSubagent;
            Env["GO_SKIP_PERMISSIONS"] = "0";
        }

        /// <summary>First-run state: no key, no models, launchers not installed.</summary>
        public void Reset()
        {
            Env.Clear();
            Installed = false;
        }

        public List<Dictionary<string, object>> Catalog()
        {
            if (catalog == null)
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("demo-models.json"))
                using (var r = new StreamReader(s))
                    catalog = Backend.MapCatalog(Backend.Json.DeserializeObject(r.ReadToEnd()) as Dictionary<string, object>);
            }
            return catalog;
        }

        static Dictionary<string, object> Window(int percent, DateTime resets)
        {
            var d = new Dictionary<string, object>();
            d["status"] = "ok";
            d["percent"] = percent;
            d["resetsAt"] = resets.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            return d;
        }

        public Dictionary<string, object> Usage()
        {
            var u = new Dictionary<string, object>();
            u["rolling"] = Window(23, started.AddHours(2).AddMinutes(14));
            u["weekly"] = Window(41, started.AddDays(3).AddHours(6).AddMinutes(30));
            u["monthly"] = Window(37, started.AddDays(17).AddHours(4));
            var d = new Dictionary<string, object>();
            d["usage"] = u;
            return d;
        }

        public async Task<Dictionary<string, object>> Test(string model)
        {
            await Task.Delay(800).ConfigureAwait(false);
            var d = new Dictionary<string, object>();
            d["ok"] = true;
            d["ms"] = 700 + Math.Abs(model.GetHashCode() % 900);
            d["text"] = "OK";
            return d;
        }

        public Dictionary<string, object> Install(bool share)
        {
            Installed = true;
            var d = new Dictionary<string, object>();
            d["linked"] = share ? new List<string>(Installer.SharedNames) : new List<string>();
            d["alreadyThere"] = new List<string>();
            d["missing"] = new List<string>();
            d["pathAdded"] = false;
            d["shortcut"] = true;
            d["notes"] = new List<string>();
            return d;
        }

        public Dictionary<string, object> InstallState()
        {
            var d = new Dictionary<string, object>();
            d["installed"] = Installed;
            d["managed"] = Installed;
            d["bashInstalled"] = Installed;
            d["cmdPath"] = FakeHome + @"\.local\bin\claudego.cmd";
            d["bashPath"] = FakeHome + @"\.local\bin\claudego";
            d["binDir"] = FakeHome + @"\.local\bin";
            d["onPath"] = true;
            d["claudeFound"] = true;
            d["configDir"] = FakeHome + @"\.claude-go";
            d["shared"] = Installed ? new List<string>(Installer.SharedNames) : new List<string>();
            d["canShare"] = true;
            d["customHome"] = false;
            return d;
        }
    }

    /// <summary>--demo --shot folder: writes panel.png, models.png, setup.png and social-preview.png, then exits.</summary>
    static class ShotRunner
    {
        public const int Width = 1200, Height = 920;

        public static async Task Run(Form form, WebView2 web, Backend backend, string folder)
        {
            Directory.CreateDirectory(folder);
            CoreWebView2 cw = web.CoreWebView2;

            await WaitReady(cw);
            await Task.Delay(900);
            // panel.png ends just below the "Skip permission prompts" row, so no half-cut row shows at the edge.
            int panelBottom = await ScriptInt(cw, "(function(){var t=document.getElementById('skipPerm');var l=t&&t.closest('label');return l?Math.ceil(l.getBoundingClientRect().bottom):0;})()");
            using (var panel = await Capture(cw))
            {
                int ph = panelBottom > 400 && panelBottom + 8 <= panel.Height ? panelBottom + 8 : panel.Height;
                using (var croppedPanel = panel.Clone(new Rectangle(0, 0, panel.Width, ph), panel.PixelFormat))
                    Save(croppedPanel, Path.Combine(folder, "panel.png"));

                // Models table, with one finished test result showing.
                await cw.ExecuteScriptAsync("(function(){var b=document.querySelector('[data-test=\"" + Backend.DefaultSonnet +
                    "\"]'); if(b) b.click(); var c=document.getElementById('catalog'); c.scrollIntoView({block:'start'}); window.scrollBy(0,-12);})()");
                await Task.Delay(1600);
                // crop at the last table row that is fully visible
                int rowsBottom = await ScriptInt(cw, "(function(){var b=0;document.querySelectorAll('#models tr').forEach(function(r){var x=r.getBoundingClientRect().bottom;if(x<=innerHeight)b=x;});return Math.ceil(b);})()");
                using (var models = await Capture(cw))
                {
                    int h = rowsBottom > 300 ? Math.Min(models.Height, rowsBottom + 10) : models.Height;
                    using (var cropped = models.Clone(new Rectangle(0, 0, models.Width, h), models.PixelFormat))
                        Save(cropped, Path.Combine(folder, "models.png"));
                }

                using (var social = Social(panel)) Save(social, Path.Combine(folder, "social-preview.png"));
            }

            // First-run Setup card: no key yet.
            backend.DemoState.Reset();
            cw.Reload();
            await Task.Delay(300);
            await WaitReady(cw);
            await Task.Delay(700);
            int bottom = await ScriptInt(cw, "Math.ceil(document.querySelector('.wrap').getBoundingClientRect().bottom)");
            using (var setup = await Capture(cw))
            {
                int h = Math.Max(360, Math.Min(setup.Height, bottom + 4));
                using (var cropped = setup.Clone(new Rectangle(0, 0, setup.Width, h), setup.PixelFormat))
                    Save(cropped, Path.Combine(folder, "setup.png"));
            }
        }

        static async Task WaitReady(CoreWebView2 cw)
        {
            for (int i = 0; i < 150; i++)
            {
                string r = null;
                try { r = await cw.ExecuteScriptAsync("window.__cgReady === true"); } catch { }
                if (r == "true") return;
                await Task.Delay(100);
            }
            throw new TimeoutException("The page did not finish loading.");
        }

        static async Task<int> ScriptInt(CoreWebView2 cw, string js)
        {
            string r = await cw.ExecuteScriptAsync(js);
            int v;
            return int.TryParse(r, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        static async Task<Bitmap> Capture(CoreWebView2 cw)
        {
            using (var ms = new MemoryStream())
            {
                await cw.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                ms.Position = 0;
                using (var img = Image.FromStream(ms)) return new Bitmap(img);
            }
        }

        static void Save(Image img, string path)
        {
            img.Save(path, ImageFormat.Png);
        }

        // ---- social preview (1280x640) ------------------------------------------------------------

        static Bitmap Social(Bitmap panel)
        {
            const int W = 1280, H = 640;
            var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.FromArgb(14, 17, 22));

                // soft teal glow behind the title
                using (var glow = new GraphicsPath())
                {
                    glow.AddEllipse(-260, -120, 900, 760);
                    using (var pb = new PathGradientBrush(glow))
                    {
                        pb.CenterColor = Color.FromArgb(46, 45, 212, 191);
                        pb.SurroundColors = new[] { Color.FromArgb(0, 14, 17, 22) };
                        g.FillPath(pb, glow);
                    }
                }

                // panel screenshot on the right, cropped to the page column, clipped by the canvas
                var src = new Rectangle(44, 0, Math.Min(1112, panel.Width - 44), panel.Height);
                float scale = 700f / src.Width;
                var dst = new RectangleF(536, 74, src.Width * scale, src.Height * scale);
                using (var frame = Rounded(dst, 14))
                {
                    using (var shadow = Rounded(new RectangleF(dst.X + 6, dst.Y + 10, dst.Width, dst.Height), 14))
                    using (var sb = new SolidBrush(Color.FromArgb(90, 0, 0, 0)))
                        g.FillPath(sb, shadow);
                    var oldClip = g.Clip;
                    g.SetClip(frame);
                    g.DrawImage(panel, dst, src, GraphicsUnit.Pixel);
                    g.Clip = oldClip;
                    using (var pen = new Pen(Color.FromArgb(54, 62, 75), 1.5f)) g.DrawPath(pen, frame);
                }

                // icon + title + subtitle (typographic format: no extra left padding, so everything lines up at x=72)
                var fmt = StringFormat.GenericTypographic;
                DrawIcon(g, new RectangleF(72, 128, 92, 92));
                using (var title = new Font("Segoe UI", 64, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var white = new SolidBrush(Color.FromArgb(232, 235, 240)))
                    g.DrawString("ClaudeGo", title, white, 68, 246, fmt);
                using (var sub = new Font("Segoe UI", 27, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var muted = new SolidBrush(Color.FromArgb(166, 174, 188)))
                    g.DrawString("Claude Code on your\nOpenCode Go subscription", sub, muted, 72, 340, fmt);
                using (var small = new Font("Segoe UI Semibold", 19, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var teal = new SolidBrush(Color.FromArgb(45, 212, 191)))
                    g.DrawString("Usage  ·  Models  ·  One command", small, teal, 72, 444, fmt);
                using (var tiny = new Font("Segoe UI", 15, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var dim = new SolidBrush(Color.FromArgb(110, 118, 132)))
                    g.DrawString("Windows app · Unofficial\nNot affiliated with Anthropic or OpenCode", tiny, dim, 72, 560, fmt);
            }
            return bmp;
        }

        static GraphicsPath Rounded(RectangleF r, float radius)
        {
            float d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>Same drawing as make-icon.ps1: teal rounded square with "Go".</summary>
        static void DrawIcon(Graphics g, RectangleF r)
        {
            using (var path = Rounded(r, r.Width * 0.22f))
            using (var b = new SolidBrush(Color.FromArgb(15, 148, 136)))
                g.FillPath(b, path);
            using (var font = new Font("Segoe UI", r.Width * 0.40f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fmt = new StringFormat())
            {
                fmt.Alignment = StringAlignment.Center;
                fmt.LineAlignment = StringAlignment.Center;
                g.DrawString("Go", font, Brushes.White, new RectangleF(r.X, r.Y + r.Height * 0.02f, r.Width, r.Height), fmt);
            }
        }
    }
}
