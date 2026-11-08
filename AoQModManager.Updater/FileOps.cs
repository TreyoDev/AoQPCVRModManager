// AoQ Mod Manager v2 Updater core: file moves with retry (WP6, spec 7.3/7.4). A slow-exiting previous game process can
// hold files for a few seconds: every move/delete is retried within a shared budget (10 s per preloader run).
using System;
using System.IO;
using System.Threading;

namespace AoQModManager.Updater
{
    /// A file could not be moved/renamed after the retry budget (loaded patcher, other process): pending-locked.
    internal sealed class LockedException : IOException
    {
        internal readonly string FilePath;
        internal LockedException(string path, Exception inner) : base("file is locked: " + path + " (" + inner.Message + ")", inner) { FilePath = path; }
    }

    internal sealed class FileOps
    {
        private int budgetMs;
        internal FileOps(int retryBudgetMs) { budgetMs = retryBudgetMs; }

        /// Test seam (unit tests): paths for which every write operation fails as if locked.
        internal static Func<string, bool> SimulateLocked;

        private void Retry(string path, Action a)
        {
            while (true)
            {
                try
                {
                    if (SimulateLocked != null && SimulateLocked(path)) throw new IOException("simulated lock");
                    a();
                    return;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    if (e is FileNotFoundException || e is DirectoryNotFoundException) throw;
                    if (budgetMs <= 0) throw new LockedException(path, e);
                    Thread.Sleep(250);
                    budgetMs -= 250;
                }
            }
        }

        internal static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);

        internal void Move(string from, string to)
        {
            EnsureParent(to);
            if (Directory.Exists(from)) Retry(from, () => Directory.Move(from, to));
            else Retry(from, () => File.Move(from, to));
        }

        internal void Delete(string p)
        {
            if (Directory.Exists(p)) Retry(p, () => Directory.Delete(p, true));
            else if (File.Exists(p)) Retry(p, () => File.Delete(p));
        }

        internal void Copy(string from, string to)
        {
            if (Directory.Exists(from)) { CopyDir(from, to); return; }
            EnsureParent(to);
            Retry(to, () => File.Copy(from, to, true));
        }

        private void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) Copy(f, Path.Combine(to, Path.GetFileName(f)));
            foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
        }

        internal static void Touch(string p)
        {
            try
            {
                var now = DateTime.UtcNow;
                if (File.Exists(p)) File.SetLastWriteTimeUtc(p, now);
                else if (Directory.Exists(p)) foreach (var f in Directory.GetFiles(p, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, now);
            }
            catch { }
        }

        internal static void EnsureParent(string p)
        {
            string d = Path.GetDirectoryName(p);
            if (!string.IsNullOrEmpty(d)) Directory.CreateDirectory(d);
        }

        internal static void TryDelete(string p)
        {
            try { if (Directory.Exists(p)) Directory.Delete(p, true); else if (File.Exists(p)) File.Delete(p); } catch { }
        }
    }
}
