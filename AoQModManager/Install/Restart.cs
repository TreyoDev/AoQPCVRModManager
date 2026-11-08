// AoQ Mod Manager v2: "Restart now" (WP6, spec 7.4 + user decision 3). Never forced; offered after staging.
// Steam launch (SteamAppId/SteamGameId in the environment): relaunch through steam://rungameid/<id>; otherwise the
// game exe with the original arguments. A small relaunch.cmd (UTF-8, chcp 65001) waits until this process has exited (max ~60 s), then starts the game; it runs
// hidden with every DOORSTOP_* variable removed (an inherited Doorstop marker would start the game without BepInEx).
// Test builds: relaunch suppressed, quit only (dev.sh boots the instance again).
using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using AoQModManager.Registry;
using UnityEngine;

namespace AoQModManager.Install
{
    internal static class Restart
    {
        internal static void Now()
        {
#if AOQMM_TESTBUILD
            Plugin.Log.LogWarning("TEST BUILD: relaunch suppressed, quitting only (Restart now)");
            Application.Quit();
            return;
#else
            string cmd = WriteScript(out string how);
            var psi = new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Path.GetDirectoryName(cmd),
            };
            foreach (var k in psi.EnvironmentVariables.Keys.Cast<string>().ToList())
                if (k.StartsWith("DOORSTOP_", StringComparison.OrdinalIgnoreCase)) psi.EnvironmentVariables.Remove(k);
            Process.Start(psi);
            Plugin.Log.LogInfo("Restart now: relaunching via " + how + ", quitting");
            Application.Quit();
#endif
        }

        internal static string SteamId()
        {
            foreach (var k in new[] { "SteamGameId", "SteamAppId" })
            {
                string v = Environment.GetEnvironmentVariable(k);
                if (!string.IsNullOrEmpty(v) && v.All(char.IsDigit) && v != "0") return v;
            }
            return null;
        }

        internal static string ExePath()
        {
            // <game>/AttackOnQuest_Data -> <game>/AttackOnQuest.exe
            string data = Application.dataPath;
            string dir = Path.GetDirectoryName(data);
            string name = Path.GetFileName(data);
            if (name.EndsWith("_Data")) name = name.Substring(0, name.Length - 5);
            string exe = Path.Combine(dir, name + ".exe");
            if (File.Exists(exe)) return exe;
            try { return Process.GetCurrentProcess().MainModule.FileName; } catch { return exe; }
        }

        internal static string WriteScript(out string how)
        {
            string path = Path.Combine(Engine.Paths.Data, "relaunch.cmd");
            int pid = 0;
            try { pid = Process.GetCurrentProcess().Id; } catch { }
            var sb = new StringBuilder();
            sb.Append("@echo off\r\n");
            sb.Append("chcp 65001 >nul\r\n");          // the rest of the file is UTF-8 (non-ASCII game paths)
            // wait until this game process has exited (Steam ignores a launch while the game still runs), max ~60 s
            sb.Append("set /a n=0\r\n");
            sb.Append(":wait\r\n");
            sb.Append("ping -n 2 127.0.0.1 >nul\r\n");
            if (pid > 0)
            {
                sb.Append("set /a n+=1\r\n");
                sb.Append("if %n% geq 60 goto go\r\n");
                sb.Append("tasklist /FI \"PID eq " + pid + "\" /NH 2>nul | find \" " + pid + " \" >nul && goto wait\r\n");
            }
            sb.Append(":go\r\n");
            sb.Append("ping -n 2 127.0.0.1 >nul\r\n");
            string steam = SteamId();
            if (steam != null)
            {
                how = "steam://rungameid/" + steam;
                sb.Append("start \"\" \"steam://rungameid/" + steam + "\"\r\n");
            }
            else
            {
                string exe = ExePath();
                how = exe;
                var args = Environment.GetCommandLineArgs().Skip(1).Select(Quote);
                sb.Append("cd /d " + Quote(Path.GetDirectoryName(exe), force: true) + "\r\n");
                sb.Append("start \"\" " + Quote(exe, force: true) + " " + string.Join(" ", args.ToArray()) + "\r\n");
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            return path;
        }

        /// One cmd.exe argument. Inside double quotes carets are literal, so a quoted argument only doubles %; an
        /// unquoted one has no special characters at all (anything special forces quotes).
        private static string Quote(string a) => Quote(a, false);
        private static string Quote(string a, bool force)
        {
            if (a == null) return "\"\"";
            a = a.Replace("\"", "").Replace("%", "%%");
            bool special = a.Length == 0 || a.IndexOfAny(new[] { ' ', '\t', '&', '|', '<', '>', '^', '(', ')', ',', ';', '=', '!' }) >= 0;
            return force || special ? "\"" + a + "\"" : a;
        }
    }
}
