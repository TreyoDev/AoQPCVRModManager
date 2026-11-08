// WP6: Updater core against a fake BepInEx tree (spec 7.3, 7.5, 7.7): apply, backup + rollback, re-hash failure,
// junk cleanup, pending-locked + rename-aside for loaded patchers, undo on error, mod:<id> resolution (disabled mods
// stay disabled), manager auto rollback after 2 launches, path escapes, enable/disable/move, config never overwritten.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AoQModManager.Shared;
using AoQModManager.Updater;

namespace MMUnit
{
    internal sealed class FakeTree
    {
        internal readonly string Root;
        internal readonly DataPaths P;
        internal readonly List<string> Log = new List<string>();
        private int seq;

        internal FakeTree()
        {
            Root = Path.Combine(Tmp.NewDir(), "BepInEx");
            foreach (var d in new[] { "plugins", "patchers", "config", "disabledPlugins" }) Directory.CreateDirectory(Path.Combine(Root, d));
            P = new DataPaths(Root);
            Core.RetryBudgetMs = 0;
        }

        internal string Abs(string rel) => Path.Combine(Root, rel.Replace('/', Path.DirectorySeparatorChar));
        internal void Write(string rel, string text) { Directory.CreateDirectory(Path.GetDirectoryName(Abs(rel))); File.WriteAllText(Abs(rel), text); }
        internal string Read(string rel) => File.Exists(Abs(rel)) ? File.ReadAllText(Abs(rel)) : null;
        internal bool Exists(string rel) => File.Exists(Abs(rel)) || Directory.Exists(Abs(rel));

        internal string NextTx() => "20260101-0000" + (seq++).ToString("00") + "-abcd";

        /// Stages a transaction: files (staged name -> content) are written under files/, ops reference them.
        internal TxManifest Stage(string summary, IEnumerable<TxOp> ops, Dictionary<string, string> files = null, IEnumerable<TxRecord> records = null,
            IEnumerable<TxVerify> verify = null, string txid = null)
        {
            var m = new TxManifest { TxId = txid ?? NextTx(), Created = StagingIO.Iso(DateTime.UtcNow), Summary = summary };
            string dir = P.TxDir(m.TxId);
            if (files != null)
                foreach (var kv in files)
                {
                    string f = Path.Combine(dir, kv.Key.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(f));
                    File.WriteAllText(f, kv.Value);
                }
            m.Ops.AddRange(ops);
            if (records != null) m.Records.AddRange(records);
            if (verify != null) m.Verify.AddRange(verify);
            Directory.CreateDirectory(dir);
            m.Save(P.ManifestPath(m.TxId));
            return m;
        }

        internal static TxOp Put(string from, string root, string to, string content) => new TxOp { Op = "put", From = from, Root = root, To = to, Sha256 = Hash.Sha256Hex(content) };

        internal void Apply() => Core.Apply(Root, (msg, lvl) => Log.Add(lvl + " " + msg));
        internal LastApply Last => LastApply.Load(P.LastApply);
        internal InstallState State => InstallState.Load(P.State);
        internal string HistoryState(string txid) => TxManifest.Load(Path.Combine(P.History, txid + ".json"))?.State;
    }

    internal static class UpdaterCoreTests
    {
        private static TxRecord Rec(string id, string ver, string dir) => new TxRecord { Id = id, Guid = id, Version = ver, InstallDir = dir, Kind = "plugin", Source = "https://a.example/r.json" };

        [Test] static void NothingToApply()
        {
            var t = new FakeTree();
            t.Apply();
            Assert.True(t.Log.Any(l => l.Contains("nothing to apply")), string.Join("|", t.Log.ToArray()));
            Assert.Null(t.Last, "no last-apply.json when nothing happened");
            Assert.False(File.Exists(t.P.Lock), "lock released");
        }

        [Test] static void InstallUpdateRollback()
        {
            var t = new FakeTree();
            var m1 = t.Stage("Install A 1.0.0", new[] { FakeTree.Put("files/0/A.dll", "mod:a.mod", "A.dll", "v1") },
                new Dictionary<string, string> { ["files/0/A.dll"] = "v1" }, new[] { Rec("a.mod", "1.0.0", "ModA") },
                new[] { new TxVerify { Id = "a.mod", Guid = "a.mod", Version = "1.0.0" } });
            t.Apply();
            Assert.Equal("v1", t.Read("plugins/ModA/A.dll"));
            Assert.Equal(TxStates.Applied, t.HistoryState(m1.TxId));
            Assert.False(Directory.Exists(t.P.TxDir(m1.TxId)), "staging removed");
            var rec = t.State.Installs["a.mod"];
            Assert.Equal("1.0.0", rec.Version); Assert.Equal("ModA", rec.InstallDir);
            Assert.Equal(1, rec.Files.Count); Assert.Equal(Hash.Sha256Hex("v1"), rec.Files[0].Sha256);
            Assert.Equal(1, t.Last.Applied);
            Assert.Equal(1, t.Last.Mods);
            Assert.Equal(1, VerifyEntry.LoadAll(t.P.PendingVerify).Count);

            var m2 = t.Stage("Update A 1.0.0 -> 1.1.0", new[] { FakeTree.Put("files/0/A.dll", "mod:a.mod", "A.dll", "v2") },
                new Dictionary<string, string> { ["files/0/A.dll"] = "v2" }, new[] { Rec("a.mod", "1.1.0", "ModA") });
            t.Apply();
            Assert.Equal("v2", t.Read("plugins/ModA/A.dll"));
            Assert.Equal("1.1.0", t.State.Installs["a.mod"].Version);
            Assert.True(File.Exists(Path.Combine(Path.Combine(t.P.Backup, m2.TxId), "journal.json")), "journal");

            var rb = t.Stage("Roll back A", new[] { new TxOp { Op = "rollback", TxId = m2.TxId } });
            t.Apply();
            Assert.Equal(TxStates.Applied, t.HistoryState(rb.TxId));
            Assert.Equal("v1", t.Read("plugins/ModA/A.dll"), "previous file restored");
            Assert.Equal("1.0.0", t.State.Installs["a.mod"].Version, "previous record restored");
            var again = t.Stage("Roll back A again", new[] { new TxOp { Op = "rollback", TxId = m2.TxId } });
            t.Apply();
            Assert.Equal(TxStates.Failed, t.HistoryState(again.TxId), "a rollback runs once");

            var rbInstall = t.Stage("Roll back the install", new[] { new TxOp { Op = "rollback", TxId = m1.TxId } });
            t.Apply();
            Assert.False(t.Exists("plugins/ModA/A.dll"), "created file removed by rollback");
            Assert.False(t.State.Installs.ContainsKey("a.mod"), "record removed");
        }

        [Test] static void StagedFileChangedFailsUntouched()
        {
            var t = new FakeTree();
            t.Write("plugins/ModA/A.dll", "old");
            var m = t.Stage("Update A", new[] { FakeTree.Put("files/0/A.dll", "plugins", "ModA/A.dll", "new") },
                new Dictionary<string, string> { ["files/0/A.dll"] = "tampered" });
            t.Apply();
            Assert.Equal(TxStates.Failed, t.HistoryState(m.TxId));
            Assert.Equal("old", t.Read("plugins/ModA/A.dll"));
            Assert.Equal(1, t.Last.Failed);
            Assert.True(t.Last.Lines[0].Contains("staged file changed"), t.Last.Lines[0]);
        }

        [Test] static void JunkAndEscapesAndUnknownOps()
        {
            var t = new FakeTree();
            Directory.CreateDirectory(Path.Combine(t.P.TxDir("20260101-000000-junk"), "dl"));
            File.WriteAllText(Path.Combine(Path.Combine(t.P.TxDir("20260101-000000-junk"), "dl"), "0.part"), "half");
            var esc = t.Stage("Escape", new[] { FakeTree.Put("files/0/x.dll", "plugins", "../patchers/x.dll", "x") }, new Dictionary<string, string> { ["files/0/x.dll"] = "x" });
            var ext = t.Stage("Exe", new[] { FakeTree.Put("files/0/x.exe", "plugins", "x.exe", "x") }, new Dictionary<string, string> { ["files/0/x.exe"] = "x" });
            var unk = t.Stage("Unknown", new[] { new TxOp { Op = "chmod", Root = "plugins", Path = "x" } });
            var badRoot = t.Stage("Root", new[] { FakeTree.Put("files/0/x.dll", "../..", "x.dll", "x") }, new Dictionary<string, string> { ["files/0/x.dll"] = "x" });
            t.Apply();
            Assert.False(Directory.Exists(t.P.TxDir("20260101-000000-junk")), "junk without manifest removed");
            foreach (var m in new[] { esc, ext, unk, badRoot }) Assert.Equal(TxStates.Failed, t.HistoryState(m.TxId), m.Summary);
            Assert.False(t.Exists("patchers/x.dll"));
            Assert.Equal(4, t.Last.Failed);
        }

        [Test] static void LoadedPatcherPendingLockedThenRenamedAside()
        {
            var t = new FakeTree();
            t.Write("patchers/AoQModManager/AoQModManager.Preloader.dll", "shim1");
            string target = t.Abs("patchers/AoQModManager/AoQModManager.Preloader.dll");
            var m = t.Stage("Update the preloader", new[] { FakeTree.Put("files/0/p.dll", "patchers", "AoQModManager/AoQModManager.Preloader.dll", "shim2") },
                new Dictionary<string, string> { ["files/0/p.dll"] = "shim2" });
            FileOps.SimulateLocked = p => string.Equals(Path.GetFullPath(p), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase);
            try { t.Apply(); } finally { FileOps.SimulateLocked = null; }
            Assert.Equal("shim1", t.Read("patchers/AoQModManager/AoQModManager.Preloader.dll"), "untouched while locked");
            var staged = TxManifest.Load(t.P.ManifestPath(m.TxId));
            Assert.Equal(TxStates.PendingLocked, staged.State);
            Assert.Equal(1, t.Last.PendingLocked);
            Assert.True(File.Exists(Path.Combine(t.P.TxDir(m.TxId), "files/0/p.dll".Replace('/', Path.DirectorySeparatorChar))), "staged file kept for the retry");

            t.Apply();   // next launch: rename works
            Assert.Equal("shim2", t.Read("patchers/AoQModManager/AoQModManager.Preloader.dll"));
            Assert.Equal("shim1", t.Read("patchers/AoQModManager/AoQModManager.Preloader.dll.old-" + m.TxId), "loaded file renamed aside");
            t.Apply();   // a later launch deletes the leftover
            Assert.False(t.Exists("patchers/AoQModManager/AoQModManager.Preloader.dll.old-" + m.TxId));
        }

        [Test] static void CleanupAsideKeepsUserBackups()
        {
            var t = new FakeTree();
            t.Write("plugins/X/X.dll.old-working", "user backup");
            t.Write("plugins/MyMod.old-1.2.dll", "user backup 2");
            t.Write("patchers/P/P.dll.old-20261108-010203-0a1f", "ours");
            t.Apply();
            Assert.True(t.Exists("plugins/X/X.dll.old-working"), "user's .old-working kept");
            Assert.True(t.Exists("plugins/MyMod.old-1.2.dll"), "user's .old-1.2.dll kept");
            Assert.False(t.Exists("patchers/P/P.dll.old-20261108-010203-0a1f"), "our .old-<txid> deleted");
        }

        [Test] static void ErrorMidTransactionRestoresEarlierOps()
        {
            var t = new FakeTree();
            t.Write("plugins/A/A.dll", "a-old");
            t.Write("plugins/B/B.dll", "b-old");
            var m = t.Stage("Update A and B", new[]
            {
                FakeTree.Put("files/0/A.dll", "plugins", "A/A.dll", "a-new"),
                FakeTree.Put("files/1/B.dll", "plugins", "B/B.dll", "b-new"),
            }, new Dictionary<string, string> { ["files/0/A.dll"] = "a-new", ["files/1/B.dll"] = "b-new" });
            string b = t.Abs("plugins/B/B.dll");
            FileOps.SimulateLocked = p => string.Equals(Path.GetFullPath(p), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            try { t.Apply(); } finally { FileOps.SimulateLocked = null; }
            Assert.Equal("a-old", t.Read("plugins/A/A.dll"), "first op undone");
            Assert.Equal("b-old", t.Read("plugins/B/B.dll"));
            Assert.Equal(TxStates.PendingLocked, TxManifest.Load(t.P.ManifestPath(m.TxId)).State);
            t.Apply();
            Assert.Equal("a-new", t.Read("plugins/A/A.dll"));
            Assert.Equal("b-new", t.Read("plugins/B/B.dll"));
        }

        [Test] static void DisabledModReceivesUpdateAndStaysDisabled()
        {
            var t = new FakeTree();
            t.Write("disabledPlugins/ModA/A.dll", "v1");
            var m = t.Stage("Update A", new[] { FakeTree.Put("files/0/A.dll", "mod:a.mod", "A.dll", "v2") },
                new Dictionary<string, string> { ["files/0/A.dll"] = "v2" }, new[] { Rec("a.mod", "1.1.0", "ModA") });
            t.Apply();
            Assert.Equal("v2", t.Read("disabledPlugins/ModA/A.dll"));
            Assert.False(t.Exists("plugins/ModA"), "still disabled");
        }

        [Test] static void EnableDisableMoveAndFlatMigration()
        {
            var t = new FakeTree();
            t.Write("disabledPlugins/Dep/Dep.dll", "dep");
            t.Write("plugins/Flat.dll", "flat-v1");
            t.Write("plugins/Other/O.dll", "o");
            var m = t.Stage("Mixed", new[]
            {
                new TxOp { Op = "enable", Id = "dep", Path = "Dep" },
                new TxOp { Op = "delete", Root = "plugins", Path = "Flat.dll", IfSha256 = Hash.Sha256Hex("flat-v1") },
                FakeTree.Put("files/0/Flat.dll", "plugins", "Flat/Flat.dll", "flat-v2"),
                new TxOp { Op = "move", Root = "plugins", Path = "Other", ToRoot = "disabled", To = "Other" },
                new TxOp { Op = "delete", Root = "plugins", Path = "Missing.dll" },
            }, new Dictionary<string, string> { ["files/0/Flat.dll"] = "flat-v2" });
            t.Apply();
            Assert.Equal(TxStates.Applied, t.HistoryState(m.TxId), string.Join("|", t.Log.ToArray()));
            Assert.Equal("dep", t.Read("plugins/Dep/Dep.dll"));
            Assert.False(t.Exists("plugins/Flat.dll"), "flat v1 file removed");
            Assert.Equal("flat-v2", t.Read("plugins/Flat/Flat.dll"));
            Assert.Equal("o", t.Read("disabledPlugins/Other/O.dll"));

            t.Write("plugins/Changed.dll", "user edited");
            var keep = t.Stage("Delete if unchanged", new[] { new TxOp { Op = "delete", Root = "plugins", Path = "Changed.dll", IfSha256 = Hash.Sha256Hex("original") } });
            t.Apply();
            Assert.Equal("user edited", t.Read("plugins/Changed.dll"), "ifSha256 mismatch skips the delete");

            var rb = t.Stage("Undo mixed", new[] { new TxOp { Op = "rollback", TxId = m.TxId } });
            t.Apply();
            Assert.Equal(TxStates.Applied, t.HistoryState(rb.TxId), string.Join("|", t.Log.ToArray()));
            Assert.Equal("dep", t.Read("disabledPlugins/Dep/Dep.dll"));
            Assert.Equal("flat-v1", t.Read("plugins/Flat.dll"));
            Assert.Equal("o", t.Read("plugins/Other/O.dll"));
        }

        [Test] static void ConfigNeverOverwritten()
        {
            var t = new FakeTree();
            t.Write("config/a.cfg", "user");
            t.Stage("Configs", new[]
            {
                FakeTree.Put("files/0/a.cfg", "config", "a.cfg", "default"),
                FakeTree.Put("files/1/b.cfg", "config", "b.cfg", "default-b"),
            }, new Dictionary<string, string> { ["files/0/a.cfg"] = "default", ["files/1/b.cfg"] = "default-b" });
            t.Apply();
            Assert.Equal("user", t.Read("config/a.cfg"));
            Assert.Equal("default-b", t.Read("config/b.cfg"));
        }

        [Test] static void ManagerAutoRollbackAfterTwoLaunches()
        {
            var t = new FakeTree();
            t.Write("plugins/AoQModManager/AoQModManager.dll", "mgr-2.0.0");
            var m = t.Stage("Update AoQ Mod Manager 2.0.0 -> 2.0.1", new[] { FakeTree.Put("files/0/AoQModManager.dll", "manager", "AoQModManager.dll", "mgr-2.0.1-broken") },
                new Dictionary<string, string> { ["files/0/AoQModManager.dll"] = "mgr-2.0.1-broken" },
                new[] { new TxRecord { Id = "aoq.modManager", Guid = "aoq.modManager", Version = "2.0.1", Kind = "manager", InstallDir = "AoQModManager" } },
                new[] { new TxVerify { Id = "aoq.modManager", Guid = "aoq.modManager", Version = "2.0.1", Manager = true } });
            StagingIO.WriteJson(t.P.BootOk, new Dictionary<string, object> { ["version"] = "2.0.0" });
            t.Apply();                                   // launch 1: applied, the broken manager boots (no boot-ok)
            Assert.Equal("mgr-2.0.1-broken", t.Read("plugins/AoQModManager/AoQModManager.dll"));
            Assert.Equal(1, VerifyEntry.LoadAll(t.P.PendingVerify).Single().Launches);
            t.Apply();                                   // launch 2: still no boot-ok for 2.0.1
            Assert.Equal(2, VerifyEntry.LoadAll(t.P.PendingVerify).Single().Launches);
            Assert.Equal("mgr-2.0.1-broken", t.Read("plugins/AoQModManager/AoQModManager.dll"));
            t.Apply();                                   // launch 3: rolled back automatically
            Assert.Equal("mgr-2.0.0", t.Read("plugins/AoQModManager/AoQModManager.dll"));
            Assert.Equal(0, VerifyEntry.LoadAll(t.P.PendingVerify).Count);
            Assert.Equal(1, t.Last.RolledBack);
            Assert.Equal(0, t.Last.Applied, "the automatic rollback is not reported as an update");
            Assert.True(t.Last.Lines.Any(l => l.Contains("rolled back automatically")));
            t.Apply();
            Assert.Equal("mgr-2.0.0", t.Read("plugins/AoQModManager/AoQModManager.dll"), "once");
        }

        [Test] static void ManagerBootOkClearsVerify()
        {
            var t = new FakeTree();
            t.Stage("Update manager", new[] { FakeTree.Put("files/0/AoQModManager.dll", "manager", "AoQModManager.dll", "mgr-2.0.1") },
                new Dictionary<string, string> { ["files/0/AoQModManager.dll"] = "mgr-2.0.1" }, null,
                new[] { new TxVerify { Id = "aoq.modManager", Guid = "aoq.modManager", Version = "2.0.1", Manager = true } });
            t.Apply();
            StagingIO.WriteJson(t.P.BootOk, new Dictionary<string, object> { ["version"] = "2.0.1" });
            t.Apply();
            Assert.Equal(0, VerifyEntry.LoadAll(t.P.PendingVerify).Count);
            Assert.Equal("mgr-2.0.1", t.Read("plugins/AoQModManager/AoQModManager.dll"));
        }

        [Test] static void BackupsPrunedToThree()
        {
            var t = new FakeTree();
            for (int i = 0; i < 5; i++)
            {
                t.Write("plugins/A/A.dll", "v" + i);
                t.Stage("u" + i, new[] { FakeTree.Put("files/0/A.dll", "plugins", "A/A.dll", "n" + i) }, new Dictionary<string, string> { ["files/0/A.dll"] = "n" + i });
                t.Apply();
            }
            Assert.Equal(3, Directory.GetDirectories(t.P.Backup).Length);
        }

        [Test] static void ManifestRoundTrip()
        {
            var m = new TxManifest { TxId = "t", Created = "c", Summary = "s" };
            m.Ops.Add(new TxOp { Op = "put", From = "files/a", Root = "mod:x", To = "a.dll", Sha256 = Reg.ShaA, For = "x" });
            m.Records.Add(new TxRecord { Id = "x", Version = "1.0.0" });
            m.Unrecord.Add("y");
            var back = TxManifest.FromDict(Json.ParseObject(Json.Write(m.ToDict())));
            Assert.Equal("mod:x", back.Ops[0].Root);
            Assert.Equal("x", back.Records.Single().Id);
            Assert.Equal("y", back.Unrecord.Single());
            Assert.True(StagingIO.NewTxId(new DateTime(2026, 11, 7, 15, 30, 12, DateTimeKind.Utc)).StartsWith("20261107-153012-"));
        }
    }
}
