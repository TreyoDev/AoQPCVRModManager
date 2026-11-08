// AoQ Mod Manager v2: the Updater core (WP6, spec 1.1 step 1, 7.3, 7.5, 7.7). Loaded from bytes by the preloader shim
// (AoQModManager.Preloader) before any plugin is loaded, so nothing it replaces is locked except loaded patchers.
//
// Frozen entry point (the shim calls it by reflection; never change the signature):
//     AoQModManager.Updater.Core.Apply(string bepinexRoot, Action<string,int> log)     level 0 info, 1 warning, 2 error
//
// Apply: take apply.lock, delete *.old-* leftovers, count manager launches (auto rollback after 2 failed boots), drop
// junk staging (no manifest), apply every ready / pending-locked manifest oldest first (re-validate + re-hash, backup,
// atomic moves, rename-aside for loaded patchers, undo on error, "broken" only if the undo fails too), update
// state.json / pending-verify.json, write last-apply.json, prune backups (last 3) and history (last 20).
// Everything is caught: the worst case is the game booting with the old files and the staging left in place.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AoQModManager.Shared;

namespace AoQModManager.Updater
{
    public static class Core
    {
        public const int LevelInfo = 0, LevelWarning = 1, LevelError = 2;
        public static string Version => BuildInfo.Version;

        /// Retry budget for locked files per run (spec 7.4: a slow-exiting previous process). Unit tests lower it.
        internal static int RetryBudgetMs = 10000;
        internal const string ManagerId = "aoq.modManager";

        public static void Apply(string bepinexRoot, Action<string, int> log)
        {
            Applier a = null;
            try
            {
                a = new Applier(bepinexRoot, log);
                a.Run();
            }
            catch (Exception e)
            {
                try { log?.Invoke("apply failed, the game starts with the files it has: " + e, LevelError); } catch { }
                try { a?.FileLog("CRASH " + e); } catch { }
            }
            finally { try { a?.Dispose(); } catch { } }
        }
    }

    internal sealed class Applier : IDisposable
    {
        private readonly DataPaths P;
        private readonly Action<string, int> log;
        private readonly FileOps fs;
        private InstallState state;
        private List<VerifyEntry> pending;
        private readonly LastApply last = new LastApply();
        private bool changed;     // write last-apply.json
        private FileStream lockStream;
        private StreamWriter fileLog;

        internal Applier(string bepinexRoot, Action<string, int> log)
        {
            P = new DataPaths(Path.GetFullPath(bepinexRoot));
            this.log = log;
            fs = new FileOps(Core.RetryBudgetMs);
        }

        public void Dispose()
        {
            try { fileLog?.Dispose(); } catch { }
            try { lockStream?.Dispose(); } catch { }
            try { if (lockStream != null) File.Delete(P.Lock); } catch { }
        }

        // ---------------- logging ----------------

        internal void FileLog(string line)
        {
            try
            {
                if (fileLog == null)
                {
                    Directory.CreateDirectory(P.Data);
                    if (File.Exists(P.Log) && new FileInfo(P.Log).Length > 256 * 1024)
                    {
                        FileOps.TryDelete(P.Log + ".1");
                        File.Move(P.Log, P.Log + ".1");
                    }
                    fileLog = new StreamWriter(P.Log, true) { AutoFlush = true };
                }
                fileLog.WriteLine(StagingIO.Iso(DateTime.UtcNow) + " " + line);
            }
            catch { }
        }

        private void Log(string msg, int level = Core.LevelInfo)
        {
            FileLog((level == Core.LevelError ? "ERROR " : level == Core.LevelWarning ? "WARN " : "") + msg);
            try { log?.Invoke(msg, level); } catch { }
        }

        private void Line(string s) { last.Lines.Add(s); changed = true; }

        // ---------------- run ----------------

        internal void Run()
        {
            if (!Directory.Exists(P.BepInEx)) { Log("BepInEx folder not found: " + P.BepInEx, Core.LevelError); return; }
            Directory.CreateDirectory(P.Data);
            if (!TakeLock()) { Log("another apply is running (apply.lock), skipped", Core.LevelWarning); return; }

            state = InstallState.Load(P.State);
            pending = VerifyEntry.LoadAll(P.PendingVerify);
            int pendingBefore = pending.Count;

            CleanupAside();
            bool watchRan = ManagerWatch();
            var todo = CollectManifests();

            if (todo.Count == 0)
            {
                Log("AoQMM.Updater " + Core.Version + ": nothing to apply");
                if (watchRan) state.Save(P.State);     // an automatic manager rollback restored install records
            }
            else
            {
                Log("AoQMM.Updater " + Core.Version + ": " + todo.Count + " transaction(s) to apply");
                foreach (var m in todo) RunTransaction(m);
                state.Save(P.State);
            }

            if (pending.Count > 0 || pendingBefore > 0) VerifyEntry.SaveAll(P.PendingVerify, pending);
            PruneBackups();
            PruneHistory();

            if (changed)
            {
                last.When = StagingIO.Iso(DateTime.UtcNow);
                last.Seen = false;
                last.Save(P.LastApply);
                Log("summary: applied " + last.Applied + ", failed " + last.Failed + ", rolled back " + last.RolledBack +
                    ", waiting (locked) " + last.PendingLocked + (last.Broken > 0 ? ", BROKEN " + last.Broken : ""),
                    last.Broken > 0 || last.Failed > 0 ? Core.LevelWarning : Core.LevelInfo);
            }
        }

        private bool TakeLock()
        {
            for (int i = 0; i < 40; i++)
            {
                try { lockStream = new FileStream(P.Lock, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); return true; }
                catch (IOException) { System.Threading.Thread.Sleep(250); }
            }
            return false;
        }

        private static readonly System.Text.RegularExpressions.Regex AsideName =
            new System.Text.RegularExpressions.Regex(@"\.old-\d{8}-\d{6}-[0-9a-f]{4}$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// *.old-<txid> files renamed aside on an earlier launch (loaded patchers) can be deleted now.
        private void CleanupAside()
        {
            foreach (var root in new[] { Path.Combine(P.BepInEx, "patchers"), Path.Combine(P.BepInEx, "plugins") })
            {
                if (!Directory.Exists(root)) continue;
                string[] files;
                try { files = Directory.GetFiles(root, "*.old-*", SearchOption.AllDirectories); } catch { continue; }
                foreach (var f in files)
                {
                    // only our own "<name>.old-<txid>" files (txid = yyyyMMdd-HHmmss-xxxx); a user's "X.dll.old-working" stays
                    if (!AsideName.IsMatch(Path.GetFileName(f))) continue;
                    try { File.Delete(f); FileLog("deleted leftover " + Rel(f)); }
                    catch (Exception e) { FileLog("could not delete leftover " + Rel(f) + ": " + e.Message); }
                }
            }
        }

        /// spec 7.5: the manager writes boot-ok.json at Start. Without it for the new version after 2 launches, roll back.
        private bool ManagerWatch()
        {
            bool ran = false;
            string okVersion = Json.GetString(StagingIO.ReadJson(P.BootOk), "version");
            foreach (var e in pending.Where(x => x.Manager).ToList())
            {
                if (okVersion != null && okVersion == e.Version) { pending.Remove(e); continue; }
                if (e.Launches < 2) { e.Launches++; FileLog("manager " + e.Version + " not confirmed yet (launch " + e.Launches + ")"); continue; }
                pending.Remove(e);
                Log("AoQ Mod Manager " + e.Version + " did not start in 2 launches: rolling it back automatically", Core.LevelWarning);
                var m = new TxManifest
                {
                    TxId = StagingIO.NewTxId(DateTime.UtcNow), Created = StagingIO.Iso(DateTime.UtcNow), Kind = "rollback",
                    Summary = "Automatic rollback of AoQ Mod Manager " + e.Version,
                };
                m.Ops.Add(new TxOp { Op = "rollback", TxId = e.TxId });
                string st = RunTransaction(m, auto: true);
                ran = true;
                if (st == TxStates.Applied)
                {
                    last.RolledBack++;
                    Line("AoQ Mod Manager " + e.Version + " did not start twice and was rolled back automatically");
                }
            }
            return ran;
        }

        private List<TxManifest> CollectManifests()
        {
            var r = new List<TxManifest>();
            if (!Directory.Exists(P.Staging)) return r;
            foreach (var dir in Directory.GetDirectories(P.Staging).OrderBy(d => Path.GetFileName(d), StringComparer.Ordinal))
            {
                string mp = Path.Combine(dir, "manifest.json");
                if (!File.Exists(mp))
                {
                    FileOps.TryDelete(dir);
                    FileLog("removed unfinished staging " + Path.GetFileName(dir) + " (no manifest)");
                    continue;
                }
                var m = TxManifest.Load(mp);
                if (m == null || string.IsNullOrEmpty(m.TxId) || m.TxId != Path.GetFileName(dir))
                {
                    Log("unreadable staging manifest " + Path.GetFileName(dir) + ", removed", Core.LevelWarning);
                    Archive(m ?? new TxManifest { TxId = Path.GetFileName(dir), State = TxStates.Failed, Reason = "unreadable manifest" }, dir);
                    continue;
                }
                if (m.State == TxStates.Ready || m.State == TxStates.PendingLocked) r.Add(m);
                else Archive(m, dir);
            }
            return r;
        }

        private void Archive(TxManifest m, string stagingDir)
        {
            try
            {
                Directory.CreateDirectory(P.History);
                m.Save(Path.Combine(P.History, (m.TxId ?? Path.GetFileName(stagingDir)) + ".json"));
            }
            catch (Exception e) { FileLog("history write failed: " + e.Message); }
            FileOps.TryDelete(stagingDir);
        }

        // ---------------- one transaction ----------------

        private sealed class Planned
        {
            internal TxOp Op;
            internal string Source, Target, Target2;   // full paths
            internal bool Skip;
        }

        /// Returns the final state of the transaction.
        private string RunTransaction(TxManifest m, bool auto = false)
        {
            string txDir = P.TxDir(m.TxId);
            var res = new ApplyTxResult { TxId = m.TxId, Summary = m.Summary };
            last.Results.Add(res);
            changed = true;
            var plan = new List<Planned>();
            string err = Validate(m, txDir, plan);
            if (err != null)
            {
                m.State = TxStates.Failed; m.Reason = err;
                res.State = m.State; res.Reason = err;
                last.Failed++;
                Line("Failed: " + m.Summary + ": " + err);
                Log("transaction " + m.TxId + " (" + m.Summary + ") failed validation, nothing touched: " + err, Core.LevelWarning);
                if (!auto) Archive(m, txDir);
                return m.State;
            }

            string bakDir = Path.Combine(P.Backup, m.TxId);
            var j = new Journal { TxId = m.TxId, Summary = m.Summary };
            var touchedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in m.Records) if (r.Id != null) touchedIds.Add(r.Id);
            foreach (var id in m.Unrecord) touchedIds.Add(id);
            foreach (var id in touchedIds)
                if (state.Installs.TryGetValue(id, out var prev)) j.Previous[id] = prev.Clone(); else j.PreviousMissing.Add(id);
            var rollbackRecords = new List<Journal>();

            int n = 0;
            try
            {
                foreach (var p in plan)
                {
                    n++;
                    if (p.Skip) continue;
                    switch (p.Op.Op)
                    {
                        case "put": DoPut(p, j, bakDir, n, m.TxId); break;
                        case "delete": DoRemove(p.Target, j, bakDir, n, m.TxId); break;
                        case "move": case "enable": case "disable": DoMove(p.Target, p.Target2, j); break;
                        case "rollback": rollbackRecords.Add(DoRollback(p.Op.TxId, j, bakDir, ref n, m.TxId)); break;
                    }
                    SaveJournal(j, bakDir);
                }
            }
            catch (Exception e)
            {
                bool locked = e is LockedException;
                string why = locked ? e.Message : e.GetType().Name + ": " + e.Message;
                Log("transaction " + m.TxId + " (" + m.Summary + ") " + (locked ? "waits for a locked file" : "failed") + ": " + why + "; restoring", Core.LevelWarning);
                string undoErr = Undo(j);
                if (undoErr == null) FileOps.TryDelete(bakDir);   // kept for manual recovery when broken
                if (undoErr != null)
                {
                    m.State = TxStates.Broken; m.Reason = why + "; restore failed: " + undoErr;
                    last.Broken++;
                    Line("BROKEN: " + m.Summary + ": " + m.Reason);
                    Log("transaction " + m.TxId + " could not be restored. Files: " + string.Join(", ", j.Entries.Select(x => x.Target ?? x.From).ToArray()), Core.LevelError);
                }
                else if (locked && !auto)
                {
                    m.State = TxStates.PendingLocked; m.Reason = why; m.Attempts++;
                    last.PendingLocked++;
                    Line("Waiting for a restart: " + m.Summary + " (" + Path.GetFileName(((LockedException)e).FilePath) + " is in use)");
                    res.State = m.State; res.Reason = why;
                    try { m.Save(P.ManifestPath(m.TxId)); } catch { }
                    return m.State;
                }
                else
                {
                    m.State = TxStates.Failed; m.Reason = why;
                    last.Failed++;
                    Line("Failed: " + m.Summary + ": " + why);
                }
                res.State = m.State; res.Reason = m.Reason;
                if (!auto) Archive(m, txDir);
                return m.State;
            }

            // success: records, verification, journal, history
            string now = StagingIO.Iso(DateTime.UtcNow);
            foreach (var jr in rollbackRecords) RestoreRecords(jr);
            foreach (var id in m.Unrecord) state.Installs.Remove(id);
            foreach (var r in m.Records)
            {
                if (string.IsNullOrEmpty(r.Id)) continue;
                var rec = new InstallRecord
                {
                    Id = r.Id, Guid = r.Guid, Name = r.Name, Version = r.Version, Source = r.Source, InstallDir = r.InstallDir,
                    Kind = r.Kind, TxId = m.TxId, Installed = now,
                };
                foreach (var p in plan)
                    if (p.Op.Op == "put" && !p.Skip && (p.Op.For == null ? m.Records.Count == 1 : string.Equals(p.Op.For, r.Id, StringComparison.OrdinalIgnoreCase)))
                        rec.Files.Add(new FileRecord { Root = p.Op.Root, Path = p.Op.To, Sha256 = p.Op.Sha256 });
                state.Installs[r.Id] = rec;
            }
            foreach (var v in m.Verify)
            {
                pending.RemoveAll(x => string.Equals(x.Guid ?? x.Id, v.Guid ?? v.Id, StringComparison.OrdinalIgnoreCase));
                pending.Add(new VerifyEntry { Id = v.Id, Guid = v.Guid ?? v.Id, Version = v.Version, TxId = m.TxId, Manager = v.Manager, Launches = v.Manager ? 1 : 0 });
            }
            j.Applied = now;
            if (j.Entries.Count > 0) SaveJournal(j, bakDir);
            m.State = TxStates.Applied; m.Reason = null;
            res.State = m.State;
            if (!auto) { last.Applied++; last.Mods += Math.Max(1, m.Records.Count + m.Unrecord.Count); }
            if (!auto) Line("Applied: " + m.Summary);
            Log("applied " + m.TxId + ": " + m.Summary + " (" + j.Entries.Count + " file operation(s))");
            Archive(m, txDir);
            return m.State;
        }

        private void SaveJournal(Journal j, string bakDir)
        {
            Directory.CreateDirectory(bakDir);
            j.Save(Path.Combine(bakDir, "journal.json"));
        }

        private string Validate(TxManifest m, string txDir, List<Planned> plan)
        {
            if (m.Schema > 1) return "manifest schema " + m.Schema + " needs a newer Updater";
            if (m.Ops.Count == 0) return "no operations";
            foreach (var op in m.Ops)
            {
                var p = new Planned { Op = op };
                string err;
                switch (op.Op)
                {
                    case "put":
                    {
                        string from = PathPolicy.NormalizeRelative(op.From, out err);
                        if (from == null || !from.StartsWith("files/")) return "bad staged file name " + op.From;
                        p.Source = PathPolicy.SafeCombine(txDir, from, out err);
                        if (p.Source == null) return err;
                        if (!File.Exists(p.Source)) return "staged file missing: " + from;
                        if (!Hash.IsSha256Hex(op.Sha256)) return "no sha256 for " + from;
                        string actual = Hash.TrySha256File(p.Source);
                        if (!Hash.HexEquals(actual, op.Sha256))
                            return "staged file changed: " + from + " (expected " + Short(op.Sha256) + ", got " + Short(actual) + ")";
                        p.Target = Resolve(op.Root, op.To, m, true, out err);
                        if (p.Target == null) return err;
                        if (op.Root == PathPolicy.RootConfig && File.Exists(p.Target)) p.Skip = true;   // configs are never overwritten
                        break;
                    }
                    case "delete":
                        p.Target = Resolve(op.Root, op.Path, m, false, out err);
                        if (p.Target == null) return err;
                        if (!FileOps.Exists(p.Target)) p.Skip = true;
                        else if (op.IfSha256 != null && File.Exists(p.Target) && !Hash.HexEquals(Hash.TrySha256File(p.Target), op.IfSha256)) p.Skip = true;
                        break;
                    case "move":
                        p.Target = Resolve(op.Root, op.Path, m, false, out err);
                        if (p.Target == null) return err;
                        p.Target2 = Resolve(op.ToRoot, op.To ?? op.Path, m, false, out err);
                        if (p.Target2 == null) return err;
                        if (!FileOps.Exists(p.Target)) return "nothing to move at " + Rel(p.Target);
                        if (FileOps.Exists(p.Target2)) return "target already exists: " + Rel(p.Target2);
                        break;
                    case "enable":
                    case "disable":
                    {
                        string rel = op.Path ?? FindInstallDir(op.Id, m);
                        if (rel == null) return op.Op + ": no path for " + op.Id;
                        string fromRoot = op.Op == "enable" ? PathPolicy.RootDisabled : PathPolicy.RootPlugins;
                        string toRoot = op.Op == "enable" ? PathPolicy.RootPlugins : PathPolicy.RootDisabled;
                        p.Target = Resolve(fromRoot, rel, m, false, out err);
                        if (p.Target == null) return err;
                        p.Target2 = Resolve(toRoot, rel, m, false, out err);
                        if (p.Target2 == null) return err;
                        if (!FileOps.Exists(p.Target)) { if (FileOps.Exists(p.Target2)) p.Skip = true; else return op.Op + ": " + rel + " not found"; }
                        else if (FileOps.Exists(p.Target2)) return op.Op + ": " + Rel(p.Target2) + " already exists";
                        break;
                    }
                    case "rollback":
                    {
                        if (string.IsNullOrEmpty(op.TxId) || op.TxId.IndexOfAny(new[] { '/', '\\', '.' }) >= 0) return "rollback: bad txid";
                        var j = Journal.Load(Path.Combine(Path.Combine(P.Backup, op.TxId), "journal.json"));
                        if (j == null) return "rollback: no backup of " + op.TxId;
                        if (j.RolledBack) return "rollback: " + op.TxId + " was already rolled back";
                        foreach (var e in j.Entries)
                        {
                            if (e.Bak != null && !FileOps.Exists(Abs(e.Bak))) return "rollback: backup file missing: " + e.Bak;
                            foreach (var rel in new[] { e.Target, e.From, e.To, e.Bak })
                                if (rel != null && !PathPolicy.IsInside(P.BepInEx, Abs(rel))) return "rollback: path outside BepInEx: " + rel;
                        }
                        break;
                    }
                    default:
                        return "unknown operation '" + op.Op + "'";
                }
                plan.Add(p);
            }
            return null;
        }

        private string FindInstallDir(string id, TxManifest m)
        {
            if (id == null) return null;
            foreach (var r in m.Records) if (string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase) && r.InstallDir != null) return r.InstallDir;
            if (state.Installs.TryGetValue(id, out var rec) && rec.InstallDir != null) return rec.InstallDir;
            var g = state.FindByGuid(id);
            return g?.InstallDir;
        }

        /// root + relative path -> full path, under PathPolicy (file targets also get the extension check).
        private string Resolve(string root, string rel, TxManifest m, bool fileTarget, out string err)
        {
            err = null;
            string baseDir;
            string checkRoot = root;
            if (root != null && root.StartsWith(PathPolicy.RootModPrefix))
            {
                string id = root.Substring(PathPolicy.RootModPrefix.Length);
                string dir = FindInstallDir(id, m);
                if (dir == null || !PathPolicy.IsSafeDirName(dir, out err)) { err = "no install folder for " + id + (err != null ? " (" + err + ")" : ""); return null; }
                string plug = Path.Combine(Path.Combine(P.BepInEx, "plugins"), dir);
                string dis = Path.Combine(PathPolicy.RootDir(P.BepInEx, PathPolicy.RootDisabled, state.DisabledFolder), dir);
                // spec 7.2: resolved at apply time; a mod disabled after staging receives the update and stays disabled
                baseDir = Directory.Exists(dis) && !Directory.Exists(plug) ? dis : plug;
                checkRoot = PathPolicy.RootPlugins;
            }
            else
            {
                baseDir = PathPolicy.RootDir(P.BepInEx, root, state.DisabledFolder);
                if (baseDir == null) { err = "unknown root '" + root + "'"; return null; }
            }
            if (fileTarget && PathPolicy.CheckTarget(checkRoot, rel, out err) == null) return null;
            return PathPolicy.SafeCombine(baseDir, rel, out err);
        }

        // ---------------- operations ----------------

        private string BakPath(string bakDir, int n, string target) => Path.Combine(Path.Combine(bakDir, "files"), n.ToString("000") + "_" + Path.GetFileName(target));

        private void DoPut(Planned p, Journal j, string bakDir, int n, string txid)
        {
            var e = new JournalEntry { T = "put", Target = Rel(p.Target), From = Rel(p.Source) };   // From: undo returns the file to staging
            if (FileOps.Exists(p.Target))
            {
                string bak = BakPath(bakDir, n, p.Target);
                if (PathPolicy.IsLoadedPatcherTarget(P.BepInEx, p.Target))
                {
                    fs.Copy(p.Target, bak);
                    string aside = p.Target + ".old-" + txid;
                    e.Bak = Rel(bak);
                    fs.Move(p.Target, aside);          // LockedException -> pending-locked
                    e.Aside = Rel(aside);
                }
                else
                {
                    fs.Move(p.Target, bak);
                    e.Bak = Rel(bak);
                }
            }
            j.Entries.Add(e);
            fs.Move(p.Source, p.Target);
            FileOps.Touch(p.Target);                     // BepInEx's type cache keys on the mtime
        }

        /// Moves a file/folder into the backup (rename-aside + copy for loaded patchers).
        private void DoRemove(string target, Journal j, string bakDir, int n, string txid)
        {
            string bak = BakPath(bakDir, n, target);
            var e = new JournalEntry { T = "del", Target = Rel(target), Bak = Rel(bak) };
            if (PathPolicy.IsLoadedPatcherTarget(P.BepInEx, target) && File.Exists(target))
            {
                fs.Copy(target, bak);
                string aside = target + ".old-" + txid;
                fs.Move(target, aside);
                e.Aside = Rel(aside);
            }
            else fs.Move(target, bak);
            j.Entries.Add(e);
        }

        private void DoMove(string from, string to, Journal j)
        {
            fs.Move(from, to);
            j.Entries.Add(new JournalEntry { T = "mv", From = Rel(from), To = Rel(to) });
            FileOps.Touch(to);
        }

        /// Undo an applied transaction from its backup; the steps are journaled in the current transaction (j).
        private Journal DoRollback(string oldTx, Journal j, string bakDir, ref int n, string txid)
        {
            var old = Journal.Load(Path.Combine(Path.Combine(P.Backup, oldTx), "journal.json"));
            for (int i = old.Entries.Count - 1; i >= 0; i--)
            {
                var e = old.Entries[i];
                n++;
                switch (e.T)
                {
                    case "put":
                    case "del":
                    {
                        string target = Abs(e.Target);
                        if (e.T == "put" && FileOps.Exists(target)) DoRemove(target, j, bakDir, n, txid);
                        else if (e.T == "del" && FileOps.Exists(target)) DoRemove(target, j, bakDir, n, txid);
                        if (e.Bak != null)
                        {
                            fs.Copy(Abs(e.Bak), target);
                            j.Entries.Add(new JournalEntry { T = "put", Target = e.Target });
                            FileOps.Touch(target);
                        }
                        break;
                    }
                    case "mv":
                        if (FileOps.Exists(Abs(e.To)) && !FileOps.Exists(Abs(e.From))) DoMove(Abs(e.To), Abs(e.From), j);
                        break;
                }
            }
            old.RolledBack = true;
            try { old.Save(Path.Combine(Path.Combine(P.Backup, oldTx), "journal.json")); } catch { }
            pending.RemoveAll(x => x.TxId == oldTx);
            return old;
        }

        private void RestoreRecords(Journal old)
        {
            foreach (var kv in old.Previous) state.Installs[kv.Key] = kv.Value.Clone();
            foreach (var id in old.PreviousMissing) state.Installs.Remove(id);
        }

        /// Reverses j. Returns null when everything was restored, else the error text.
        private string Undo(Journal j)
        {
            var errors = new List<string>();
            var undoFs = new FileOps(Core.RetryBudgetMs);
            for (int i = j.Entries.Count - 1; i >= 0; i--)
            {
                var e = j.Entries[i];
                try
                {
                    switch (e.T)
                    {
                        case "put":
                        {
                            string t = Abs(e.Target);
                            if (FileOps.Exists(t))
                            {
                                if (e.From != null && !FileOps.Exists(Abs(e.From))) undoFs.Move(t, Abs(e.From));   // back to staging (pending-locked retry)
                                else undoFs.Delete(t);
                            }
                            if (e.Aside != null && FileOps.Exists(Abs(e.Aside))) undoFs.Move(Abs(e.Aside), t);
                            else if (e.Bak != null) undoFs.Move(Abs(e.Bak), t);
                            break;
                        }
                        case "del":
                        {
                            string t = Abs(e.Target);
                            if (e.Aside != null && FileOps.Exists(Abs(e.Aside))) { undoFs.Move(Abs(e.Aside), t); FileOps.TryDelete(Abs(e.Bak)); }
                            else undoFs.Move(Abs(e.Bak), t);
                            break;
                        }
                        case "mv":
                            undoFs.Move(Abs(e.To), Abs(e.From));
                            break;
                    }
                }
                catch (Exception ex) { errors.Add((e.Target ?? e.From) + ": " + ex.Message); }
            }
            return errors.Count == 0 ? null : string.Join("; ", errors.ToArray());
        }

        // ---------------- pruning ----------------

        private void PruneBackups()
        {
            try
            {
                if (!Directory.Exists(P.Backup)) return;
                var keep = new HashSet<string>(pending.Select(x => x.TxId).Where(x => x != null));
                var dirs = Directory.GetDirectories(P.Backup).OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal).ToList();
                int kept = 0;
                foreach (var d in dirs)
                {
                    string name = Path.GetFileName(d);
                    if (name.StartsWith("v1-")) continue;            // v1 DLL cleanup copies (WP5), never pruned here
                    if (keep.Contains(name)) continue;
                    if (kept < 3) { kept++; continue; }
                    FileOps.TryDelete(d);
                }
            }
            catch (Exception e) { FileLog("backup prune: " + e.Message); }
        }

        private void PruneHistory()
        {
            try
            {
                if (!Directory.Exists(P.History)) return;
                foreach (var f in Directory.GetFiles(P.History, "*.json").OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(20))
                    FileOps.TryDelete(f);
            }
            catch { }
        }

        // ---------------- paths ----------------

        private string Rel(string full)
        {
            string r = P.BepInEx.TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
            return full.StartsWith(r, StringComparison.OrdinalIgnoreCase) ? full.Substring(r.Length).Replace('\\', '/') : full;
        }

        private string Abs(string rel) => Path.GetFullPath(Path.Combine(P.BepInEx, rel.Replace('/', Path.DirectorySeparatorChar)));

        private static string Short(string h) => string.IsNullOrEmpty(h) ? "none" : h.Substring(0, Math.Min(12, h.Length));
    }
}
