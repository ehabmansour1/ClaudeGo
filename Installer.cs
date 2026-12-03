// ClaudeGo - Installer: writes the claudego launchers (cmd + bash), the config dir, optional junctions
// to the user's Claude Code skills/commands/agents/plugins, the user PATH entry and a Start-menu shortcut.
// Every path is derived from Home (the user profile, or --home <dir>). With --home, PATH and the
// Start menu are never touched.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace ClaudeGo
{
    sealed class Installer
    {
        public const string Marker = "Written by ClaudeGo";
        public static readonly string[] SharedNames = { "skills", "commands", "agents", "plugins" };
        const string SetupUrl = "https://docs.claude.com/en/docs/claude-code/setup";

        public readonly string Home;
        public readonly bool CustomHome;

        public Installer(string home, bool customHome)
        {
            Home = home;
            CustomHome = customHome;
        }

        public string ConfigDir { get { return Path.Combine(Home, ".claude-go"); } }
        public string BinDir { get { return Path.Combine(Home, ".local", "bin"); } }
        public string CmdPath { get { return Path.Combine(BinDir, "claudego.cmd"); } }
        public string BashPath { get { return Path.Combine(BinDir, "claudego"); } }
        public string ClaudeDir { get { return Path.Combine(Home, ".claude"); } }

        static string UserProfile { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }
        bool HomeIsProfile
        {
            get { return !CustomHome && string.Equals(Norm(Home), Norm(UserProfile), StringComparison.OrdinalIgnoreCase); }
        }
        static string Norm(string p)
        {
            try { return Path.GetFullPath(Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'))).TrimEnd('\\'); }
            catch { return p.Trim().TrimEnd('\\'); }
        }

        // ---- state -------------------------------------------------------------------------------

        public Dictionary<string, object> State()
        {
            bool installed = File.Exists(CmdPath);
            bool managed = installed && FileContains(CmdPath, Marker);
            var d = new Dictionary<string, object>();
            d["installed"] = installed;
            d["managed"] = managed;
            d["bashInstalled"] = File.Exists(BashPath);
            d["cmdPath"] = CmdPath;
            d["bashPath"] = BashPath;
            d["binDir"] = BinDir;
            d["onPath"] = IsOnPath(BinDir);
            d["claudeFound"] = ClaudeFound();
            d["configDir"] = ConfigDir;
            d["shared"] = SharedLinks();
            d["canShare"] = Directory.Exists(ClaudeDir);
            d["customHome"] = CustomHome;
            return d;
        }

        static bool FileContains(string path, string text)
        {
            try { return File.ReadAllText(path).Contains(text); } catch { return false; }
        }

        List<string> SharedLinks()
        {
            var list = new List<string>();
            foreach (var n in SharedNames)
            {
                string p = Path.Combine(ConfigDir, n);
                try
                {
                    if (Directory.Exists(p) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) list.Add(n);
                }
                catch { }
            }
            return list;
        }

        static IEnumerable<string> PathEntries(string pathValue)
        {
            if (string.IsNullOrEmpty(pathValue)) yield break;
            foreach (var e in pathValue.Split(';'))
                if (e.Trim().Length > 0) yield return Norm(e);
        }

        static string RegistryPath(RegistryKey root, string sub)
        {
            try
            {
                using (var k = root.OpenSubKey(sub))
                    return k == null ? "" : (k.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "");
            }
            catch { return ""; }
        }
        static string UserPathRaw() { return RegistryPath(Registry.CurrentUser, "Environment"); }
        static string MachinePathRaw()
        {
            return RegistryPath(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment");
        }

        /// <summary>On the persistent user or machine PATH (what new terminals will get).</summary>
        static bool IsOnPath(string dir)
        {
            string want = Norm(dir);
            return PathEntries(UserPathRaw()).Concat(PathEntries(MachinePathRaw()))
                .Any(e => string.Equals(e, want, StringComparison.OrdinalIgnoreCase));
        }

        bool ClaudeFound()
        {
            var dirs = new List<string>();
            dirs.Add(BinDir);
            dirs.AddRange(PathEntries(Environment.GetEnvironmentVariable("PATH")));
            dirs.AddRange(PathEntries(UserPathRaw()));
            dirs.AddRange(PathEntries(MachinePathRaw()));
            foreach (var d in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if (File.Exists(Path.Combine(d, "claude.exe")) || File.Exists(Path.Combine(d, "claude.cmd"))) return true;
                }
                catch { }
            }
            return false;
        }

        // ---- install / uninstall -----------------------------------------------------------------

        public Dictionary<string, object> Install(bool share, string exePath)
        {
            var notes = new List<string>();
            Directory.CreateDirectory(ConfigDir);
            string claudeJson = Path.Combine(ConfigDir, ".claude.json");
            if (!File.Exists(claudeJson))
                File.WriteAllText(claudeJson, "{\"hasCompletedOnboarding\": true}\n", new UTF8Encoding(false));

            var linked = new List<string>();
            var already = new List<string>();
            var missing = new List<string>();
            if (share)
            {
                if (!Directory.Exists(ClaudeDir)) notes.Add("No " + ClaudeDir + " folder, nothing to share.");
                else
                {
                    foreach (var n in SharedNames)
                    {
                        string link = Path.Combine(ConfigDir, n), target = Path.Combine(ClaudeDir, n);
                        if (Directory.Exists(link) || File.Exists(link)) { already.Add(n); continue; }   // never replace or delete
                        if (!Directory.Exists(target)) { missing.Add(n); continue; }
                        if (MakeJunction(link, target)) linked.Add(n);
                        else notes.Add("Could not link " + n + ".");
                    }
                }
            }

            Directory.CreateDirectory(BinDir);
            var backedUp = new List<string>();
            BackupForeign(CmdPath, backedUp);
            BackupForeign(BashPath, backedUp);
            if (backedUp.Count > 0) notes.Add("Your own launcher was kept as " + string.Join(" and ", backedUp) + ".");
            File.WriteAllText(CmdPath, CmdScript(), Encoding.ASCII);
            File.WriteAllText(BashPath, BashScript(), new UTF8Encoding(false));

            bool pathAdded = false, shortcut = false;
            if (!CustomHome)
            {
                try { pathAdded = AddToUserPath(BinDir); }
                catch (Exception e) { notes.Add("Could not update PATH: " + e.Message); }
                try { shortcut = CreateShortcut(exePath); }
                catch (Exception e) { notes.Add("Could not create the Start-menu shortcut: " + e.Message); }
            }

            var d = new Dictionary<string, object>();
            d["linked"] = linked;
            d["alreadyThere"] = already;
            d["missing"] = missing;
            d["pathAdded"] = pathAdded;
            d["shortcut"] = shortcut;
            d["notes"] = notes;
            d["backedUp"] = backedUp;
            return d;
        }

        /// <summary>A launcher ClaudeGo did not write is copied to name.bak (or a timestamped .bak) before it is replaced.</summary>
        static void BackupForeign(string path, List<string> backedUp)
        {
            if (!File.Exists(path) || FileContains(path, Marker)) return;
            string bak = path + ".bak";
            if (File.Exists(bak)) bak = path + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak";
            File.Copy(path, bak, false);
            backedUp.Add(Path.GetFileName(bak));
        }

        /// <summary>Removes the two launcher files only - never the config dir or profile.env - and only
        /// when ClaudeGo wrote them. Returns the names of launchers that were left alone.</summary>
        public List<string> Uninstall()
        {
            var skipped = new List<string>();
            foreach (var p in new[] { CmdPath, BashPath })
            {
                if (!File.Exists(p)) continue;
                if (FileContains(p, Marker)) File.Delete(p);
                else skipped.Add(Path.GetFileName(p));
            }
            return skipped;
        }

        static bool MakeJunction(string link, string target)
        {
            var psi = new ProcessStartInfo("cmd.exe", "/d /c mklink /J \"" + link + "\" \"" + target + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (var p = Process.Start(psi))
            {
                p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                p.WaitForExit(15000);
                return p.HasExited && p.ExitCode == 0 && Directory.Exists(link);
            }
        }

        // ---- launcher scripts ----------------------------------------------------------------------

        /// <summary>Config dir as written into claudego.cmd: %USERPROFILE%-relative for the real profile.</summary>
        string CmdConfigDir()
        {
            if (HomeIsProfile) return "%USERPROFILE%\\.claude-go";
            return ConfigDir.Replace("%", "%%");
        }

        public string CmdScript()
        {
            var s = new StringBuilder();
            Action<string> L = line => s.Append(line).Append("\r\n");
            L("@echo off");
            L("rem claudego - Claude Code on your OpenCode Go subscription (opencode.ai/go), no proxy needed.");
            L("rem " + Marker + " " + Program.Version + " (" + Program.RepoUrl + "). Reinstall from the app to update.");
            L("rem Settings (key + models): profile.env in the config dir below - edit them in the ClaudeGo app.");
            L("rem One-off model override:  set CLAUDEGO_MODEL=glm-5.3  before calling claudego.");
            L("setlocal");
            L("set \"CLAUDEGO_DIR=" + CmdConfigDir() + "\"");
            L("if not exist \"%CLAUDEGO_DIR%\\profile.env\" goto :nosettings");
            L("for /f \"usebackq eol=# tokens=1,* delims==\" %%a in (\"%CLAUDEGO_DIR%\\profile.env\") do set \"%%a=%%b\"");
            L("if defined CLAUDEGO_MODEL set \"GO_MODEL=%CLAUDEGO_MODEL%\"");
            L("if not defined GO_API_KEY goto :nosettings");
            L("set \"CLAUDE_CONFIG_DIR=%CLAUDEGO_DIR%\"");
            L("set \"ANTHROPIC_API_KEY=\"");
            L("set \"ANTHROPIC_BASE_URL=" + Backend.BaseUrl + "\"");
            L("set \"ANTHROPIC_AUTH_TOKEN=%GO_API_KEY%\"");
            L("set \"ANTHROPIC_MODEL=%GO_MODEL%\"");
            L("set \"ANTHROPIC_DEFAULT_OPUS_MODEL=%GO_MODEL%\"");
            L("set \"ANTHROPIC_DEFAULT_SONNET_MODEL=%GO_SONNET%\"");
            L("set \"ANTHROPIC_DEFAULT_HAIKU_MODEL=%GO_HAIKU%\"");
            L("set \"CLAUDE_CODE_SUBAGENT_MODEL=%GO_SUBAGENT%\"");
            L("set \"CLAUDEGO_FLAGS=\"");
            L("if \"%GO_SKIP_PERMISSIONS%\"==\"1\" set \"CLAUDEGO_FLAGS=--dangerously-skip-permissions\"");
            // claude.exe (native installer) first, then npm's claude.cmd. No "call" when starting it: call would
            // expand % a second time and double quoted carets in the user's arguments.
            L("set \"CLAUDEGO_CLAUDE=\"");
            L("for %%I in (claude.exe) do if not \"%%~$PATH:I\"==\"\" set \"CLAUDEGO_CLAUDE=%%~$PATH:I\"");
            L("if not defined CLAUDEGO_CLAUDE if exist \"%~dp0claude.exe\" set \"CLAUDEGO_CLAUDE=%~dp0claude.exe\"");
            L("if not defined CLAUDEGO_CLAUDE for %%I in (claude.cmd) do if not \"%%~$PATH:I\"==\"\" set \"CLAUDEGO_CLAUDE=%%~$PATH:I\"");
            L("if defined CLAUDEGO_CLAUDE goto :run");
            L(">&2 echo claudego: Claude Code ^(the claude command^) was not found.");
            L(">&2 echo Install it first: " + SetupUrl);
            L("exit /b 1");
            L(":run");
            L("title claudego");
            // An .exe returns here; npm's claude.cmd takes over this batch, which is fine as it is the last step.
            L("\"%CLAUDEGO_CLAUDE%\" %CLAUDEGO_FLAGS% %*");
            L("exit /b %ERRORLEVEL%");
            L(":nosettings");
            L(">&2 echo claudego: no OpenCode Go key saved yet. Open the ClaudeGo app and paste your key.");
            L("exit /b 1");
            return s.ToString();
        }

        static string BashQuote(string s) { return "'" + s.Replace("'", "'\\''") + "'"; }

        public string BashScript()
        {
            var s = new StringBuilder();
            Action<string> L = line => s.Append(line).Append('\n');
            L("#!/usr/bin/env bash");
            L("# claudego - Claude Code on your OpenCode Go subscription (opencode.ai/go), no proxy needed.");
            L("# " + Marker + " " + Program.Version + " (" + Program.RepoUrl + "). Reinstall from the app to update.");
            L("# Settings (key + models): profile.env in the config dir below - edit them in the ClaudeGo app.");
            L("# One-off model override:  CLAUDEGO_MODEL=glm-5.3 claudego");
            // claude.exe needs a Windows path for CLAUDE_CONFIG_DIR; bash needs a POSIX path to read profile.env.
            if (HomeIsProfile) L("claudego_dir_win=\"${USERPROFILE:-$(cygpath -w \"$HOME\" 2>/dev/null)}\\\\.claude-go\"");
            else L("claudego_dir_win=" + BashQuote(ConfigDir));
            L("if command -v cygpath >/dev/null 2>&1; then claudego_dir=\"$(cygpath -u \"$claudego_dir_win\")\"; else claudego_dir=\"$HOME/.claude-go\"; fi");
            L("claudego_env=\"$claudego_dir/profile.env\"");
            L("if [ ! -f \"$claudego_env\" ]; then");
            L("  echo \"claudego: no OpenCode Go key saved yet. Open the ClaudeGo app and paste your key.\" >&2");
            L("  exit 1");
            L("fi");
            L("claudego_override=\"${CLAUDEGO_MODEL:-}\"");
            L("set -a");
            L(". <(tr -d '\\r' < \"$claudego_env\")");
            L("set +a");
            L("[ -n \"$claudego_override\" ] && GO_MODEL=\"$claudego_override\"");
            L("if [ -z \"${GO_API_KEY:-}\" ]; then");
            L("  echo \"claudego: no OpenCode Go key saved yet. Open the ClaudeGo app and paste your key.\" >&2");
            L("  exit 1");
            L("fi");
            L("export CLAUDE_CONFIG_DIR=\"$claudego_dir_win\"");
            L("unset ANTHROPIC_API_KEY");
            L("export ANTHROPIC_BASE_URL=\"" + Backend.BaseUrl + "\"");
            L("export ANTHROPIC_AUTH_TOKEN=\"$GO_API_KEY\"");
            L("export ANTHROPIC_MODEL=\"$GO_MODEL\"");
            L("export ANTHROPIC_DEFAULT_OPUS_MODEL=\"$GO_MODEL\"");
            L("export ANTHROPIC_DEFAULT_SONNET_MODEL=\"$GO_SONNET\"");
            L("export ANTHROPIC_DEFAULT_HAIKU_MODEL=\"$GO_HAIKU\"");
            L("export CLAUDE_CODE_SUBAGENT_MODEL=\"$GO_SUBAGENT\"");
            L("claudego_flags=()");
            L("[ \"${GO_SKIP_PERMISSIONS:-0}\" = \"1\" ] && claudego_flags+=(--dangerously-skip-permissions)");
            L("if ! command -v claude >/dev/null 2>&1; then");
            L("  echo \"claudego: Claude Code (the claude command) was not found.\" >&2");
            L("  echo \"Install it first: " + SetupUrl + "\" >&2");
            L("  exit 1");
            L("fi");
            // Terminal title on stderr and only for a terminal: stdout may be piped (claudego -p ... | jq).
            L("if [ -t 2 ]; then printf '\\033]0;claudego\\007' >&2; fi");
            L("exec claude \"${claudego_flags[@]}\" \"$@\"");
            return s.ToString();
        }

        // ---- PATH + shortcut ---------------------------------------------------------------------

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam,
            uint flags, uint timeout, out UIntPtr result);

        /// <summary>Appends dir to HKCU\Environment\Path (REG_EXPAND_SZ) if missing and broadcasts the change.</summary>
        static bool AddToUserPath(string dir)
        {
            if (IsOnPath(dir)) return false;
            using (var k = Registry.CurrentUser.CreateSubKey("Environment"))
            {
                string cur = k.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
                string next = cur.TrimEnd(';');
                next = next.Length == 0 ? dir : next + ";" + dir;
                k.SetValue("Path", next, RegistryValueKind.ExpandString);
            }
            UIntPtr res;
            SendMessageTimeout((IntPtr)0xffff, 0x001A /*WM_SETTINGCHANGE*/, UIntPtr.Zero, "Environment",
                0x0002 /*SMTO_ABORTIFHUNG*/, 5000, out res);
            return true;
        }

        static bool CreateShortcut(string exePath)
        {
            string dir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(exePath)) return false;
            string lnk = Path.Combine(dir, "ClaudeGo.lnk");
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return false;
            object shell = Activator.CreateInstance(t);
            try
            {
                object sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                try
                {
                    Type st = sc.GetType();
                    st.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { exePath });
                    st.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(exePath) });
                    st.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { "Claude Code on your OpenCode Go subscription" });
                    st.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { exePath + ",0" });
                    st.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
                }
                finally { Marshal.FinalReleaseComObject(sc); }
            }
            finally { Marshal.FinalReleaseComObject(shell); }
            return File.Exists(lnk);
        }

        // ---- launch --------------------------------------------------------------------------------

        /// <summary>Opens claudego in a new Windows Terminal tab, or a new console window without wt.</summary>
        public void Launch()
        {
            string home = Home.TrimEnd('\\');
            // wt splits and re-quotes its own arguments, and cmd /k strips quotes around a path that holds
            // & ( ) @ ^ | < >. So wt only gets a plain path: the real one, or its 8.3 short form.
            string wtCmd = PlainPath(CmdPath) ? CmdPath : ShortPath(CmdPath);
            if (wtCmd != null && PlainPath(wtCmd) && home.IndexOf(';') < 0)
            {
                try
                {
                    var psi = new ProcessStartInfo("wt.exe",
                        "new-tab --title claudego -d \"" + home + "\" cmd /k \"" + wtCmd + "\"");
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                    return;
                }
                catch (Win32Exception) { }
                catch (FileNotFoundException) { }
            }
            // cmd /s /k ""path"": cmd removes the outer pair of quotes and keeps the inner pair, whatever the path holds.
            var c = new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe", "/s /k \"\"" + CmdPath + "\"\"");
            c.UseShellExecute = true;
            c.WorkingDirectory = home;
            Process.Start(c);
        }

        static bool PlainPath(string p) { return p.IndexOfAny("&()@^|<>;%!\"".ToCharArray()) < 0; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetShortPathName(string longPath, StringBuilder shortPath, uint size);

        static string ShortPath(string p)
        {
            var sb = new StringBuilder(1024);
            uint n = GetShortPathName(p, sb, (uint)sb.Capacity);
            return n > 0 && n < sb.Capacity ? sb.ToString() : null;
        }

        // ---- --install-test ------------------------------------------------------------------------

        /// <summary>Installs into a scratch home (no PATH / Start-menu changes) and writes a report there.</summary>
        public static int RunTest(string home)
        {
            var inst = new Installer(home, true);
            var sb = new StringBuilder();
            int code = 0;
            try
            {
                var r = inst.Install(true, System.Windows.Forms.Application.ExecutablePath);
                sb.AppendLine("ClaudeGo " + Program.Version + " install test into " + home);
                sb.AppendLine("Result: " + Backend.Json.Serialize(r));
                sb.AppendLine("State:  " + Backend.Json.Serialize(inst.State()));
                sb.AppendLine();
                sb.AppendLine("Files:");
                ListTree(home, home, sb);
            }
            catch (Exception e) { sb.AppendLine("ERROR: " + e); code = 1; }
            File.WriteAllText(Path.Combine(home, "install-test.txt"), sb.ToString(), new UTF8Encoding(false));
            return code;
        }

        static void ListTree(string root, string dir, StringBuilder sb)
        {
            foreach (var f in Directory.GetFileSystemEntries(dir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var attr = File.GetAttributes(f);
                bool isDir = (attr & FileAttributes.Directory) != 0, reparse = (attr & FileAttributes.ReparsePoint) != 0;
                sb.AppendLine("  " + f.Substring(root.Length) + (isDir ? "\\" : "") + (reparse ? "  [junction]" : ""));
                if (isDir && !reparse) ListTree(root, f, sb);   // never walk into a junction
            }
        }
    }
}
