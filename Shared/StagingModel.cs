// AoQ Mod Manager v2: on-disk records shared by the plugin (writer of staging manifests, reader of results) and the
// Updater core (applies manifests in the preloader) (WP6, spec 2.2 and 7). No UnityEngine/BepInEx references.
//
// BepInEx/AoQModManager/
//   state.json            InstallState: registry installs (id, version, source, installDir, files+sha256), pins, caches
//   staging/<txid>/       dl/*.part (downloads), files/... (verified payload), manifest.json (exists = transaction exists)
//   backup/<txid>/        journal.json + previous files (last 3 applied transactions are kept)
//   history/<txid>.json   manifests after apply (applied / failed / rolled back), newest 20 kept
//   pending-verify.json   plugin/manager updates the plugin checks at Start (spec 7.5)
//   boot-ok.json          written by the manager at Start: { "version": "2.0.0" }
//   last-apply.json       summary of the last preloader run that did something
//   updater.log           core log (256 KB, rotated once)
//
// Manifest ops (root names: PathPolicy.Root*):
//   put      { from: "files/X.dll", root, to, sha256 }            staged file -> root/to (existing file backed up)
//   delete   { root, path, ifSha256? }                            file or folder -> backup (skipped if missing/changed)
//   move     { root, path, toRoot, to }                           file or folder (Manage Mods enable/disable)
//   enable   { id?, path }  / disable { id?, path }               disabled/<path> <-> plugins/<path>
//   rollback { txid }                                             undo an applied transaction from its backup
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AoQModManager.Shared
{
    internal static class TxStates
    {
        internal const string Ready = "ready", PendingLocked = "pending-locked", Applied = "applied", Failed = "failed",
            RolledBack = "rolled-back", Broken = "broken", Cancelled = "cancelled";
    }

    internal sealed class DataPaths
    {
        internal readonly string BepInEx, Data, Staging, Backup, History, Bin, State, PendingVerify, BootOk, LastApply, Log, Lock;
        internal DataPaths(string bepinexRoot)
        {
            BepInEx = bepinexRoot;
            Data = Path.Combine(bepinexRoot, PathPolicy.DataDir);
            Staging = Path.Combine(Data, "staging");
            Backup = Path.Combine(Data, "backup");
            History = Path.Combine(Data, "history");
            Bin = Path.Combine(Data, "bin");
            State = Path.Combine(Data, "state.json");
            PendingVerify = Path.Combine(Data, "pending-verify.json");
            BootOk = Path.Combine(Data, "boot-ok.json");
            LastApply = Path.Combine(Data, "last-apply.json");
            Log = Path.Combine(Data, "updater.log");
            Lock = Path.Combine(Data, "apply.lock");
        }
        internal string TxDir(string txid) => Path.Combine(Staging, txid);
        internal string ManifestPath(string txid) => Path.Combine(TxDir(txid), "manifest.json");
    }

    internal static class StagingIO
    {
        internal static string Iso(DateTime utc) => utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        internal static DateTime ParseIso(string s, DateTime def)
            => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : def;

        private static readonly Random rng = new Random();
        /// yyyyMMdd-HHmmss-<4 hex> (sortable by time).
        internal static string NewTxId(DateTime utc)
        {
            int r; lock (rng) r = rng.Next(0, 0x10000);
            return utc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + r.ToString("x4");
        }

        /// Write to path.tmp, then replace path (never leaves a half-written file under the real name).
        internal static void AtomicWrite(string path, string text)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                try { File.Replace(tmp, path, null); return; }
                catch { File.Delete(path); }
            }
            File.Move(tmp, path);
        }

        internal static void WriteJson(string path, object value) => AtomicWrite(path, Json.Write(value, "  "));

        internal static Dictionary<string, object> ReadJson(string path)
        {
            try { return File.Exists(path) ? Json.ParseObject(File.ReadAllText(path)) : null; }
            catch { return null; }
        }

        internal static List<string> Strings(List<object> a)
        {
            var r = new List<string>();
            if (a != null) foreach (var o in a) if (o is string s) r.Add(s);
            return r;
        }
        internal static List<object> Objs<T>(IEnumerable<T> items, Func<T, object> f)
        {
            var r = new List<object>();
            if (items != null) foreach (var i in items) r.Add(f(i));
            return r;
        }
        internal static void Put(Dictionary<string, object> d, string k, object v) { if (v != null) d[k] = v; }
    }

    // ---------------- manifest ----------------

    internal sealed class TxOp
    {
        internal string Op, From, Root, To, Path, ToRoot, Sha256, IfSha256, Id, TxId, For;
        internal Dictionary<string, object> ToDict()
        {
            var d = new Dictionary<string, object> { ["op"] = Op };
            StagingIO.Put(d, "from", From); StagingIO.Put(d, "root", Root); StagingIO.Put(d, "to", To); StagingIO.Put(d, "path", Path);
            StagingIO.Put(d, "toRoot", ToRoot); StagingIO.Put(d, "sha256", Sha256); StagingIO.Put(d, "ifSha256", IfSha256);
            StagingIO.Put(d, "id", Id); StagingIO.Put(d, "txid", TxId); StagingIO.Put(d, "for", For);
            return d;
        }
        internal static TxOp FromDict(Dictionary<string, object> d) => d == null ? null : new TxOp
        {
            Op = Json.GetString(d, "op"), From = Json.GetString(d, "from"), Root = Json.GetString(d, "root"), To = Json.GetString(d, "to"),
            Path = Json.GetString(d, "path"), ToRoot = Json.GetString(d, "toRoot"), Sha256 = Json.GetString(d, "sha256"),
            IfSha256 = Json.GetString(d, "ifSha256"), Id = Json.GetString(d, "id"), TxId = Json.GetString(d, "txid"), For = Json.GetString(d, "for"),
        };
        public override string ToString() => Op + " " + (Root ?? "") + ":" + (To ?? Path ?? Id ?? TxId ?? "");
    }

    internal sealed class TxRecord
    {
        internal string Id, Guid, Name, Version, Source, InstallDir, Kind;
        internal Dictionary<string, object> ToDict()
        {
            var d = new Dictionary<string, object> { ["id"] = Id };
            StagingIO.Put(d, "guid", Guid); StagingIO.Put(d, "name", Name); StagingIO.Put(d, "version", Version);
            StagingIO.Put(d, "source", Source); StagingIO.Put(d, "installDir", InstallDir); StagingIO.Put(d, "kind", Kind);
            return d;
        }
        internal static TxRecord FromDict(Dictionary<string, object> d) => d == null ? null : new TxRecord
        {
            Id = Json.GetString(d, "id"), Guid = Json.GetString(d, "guid"), Name = Json.GetString(d, "name"), Version = Json.GetString(d, "version"),
            Source = Json.GetString(d, "source"), InstallDir = Json.GetString(d, "installDir"), Kind = Json.GetString(d, "kind"),
        };
    }

    internal sealed class TxVerify
    {
        internal string Id, Guid, Version; internal bool Manager;
        internal Dictionary<string, object> ToDict()
        {
            var d = new Dictionary<string, object> { ["id"] = Id, ["version"] = Version };
            StagingIO.Put(d, "guid", Guid); if (Manager) d["manager"] = true;
            return d;
        }
        internal static TxVerify FromDict(Dictionary<string, object> d) => d == null ? null : new TxVerify
        { Id = Json.GetString(d, "id"), Guid = Json.GetString(d, "guid"), Version = Json.GetString(d, "version"), Manager = Json.GetBool(d, "manager") };
    }

    internal sealed class TxManifest
    {
        internal int Schema = 1;
        internal string TxId, Created, State = TxStates.Ready, Summary, Reason, Kind = "install";
        internal List<TxOp> Ops = new List<TxOp>();
        internal List<TxVerify> Verify = new List<TxVerify>();
        internal List<TxRecord> Records = new List<TxRecord>();
        internal List<string> Unrecord = new List<string>();
        internal int Attempts;

        internal Dictionary<string, object> ToDict()
        {
            var d = new Dictionary<string, object>
            {
                ["schema"] = Schema, ["txid"] = TxId, ["created"] = Created, ["state"] = State, ["kind"] = Kind,
                ["summary"] = Summary ?? "", ["ops"] = StagingIO.Objs(Ops, o => o.ToDict()),
                ["verify"] = StagingIO.Objs(Verify, v => v.ToDict()), ["records"] = StagingIO.Objs(Records, r => r.ToDict()),
                ["unrecord"] = StagingIO.Objs(Unrecord, s => s),
            };
            if (Records.Count == 1) d["record"] = Records[0].ToDict();
            StagingIO.Put(d, "reason", Reason);
            if (Attempts > 0) d["attempts"] = Attempts;
            return d;
        }

        internal static TxManifest FromDict(Dictionary<string, object> d)
        {
            if (d == null) return null;
            var m = new TxManifest
            {
                Schema = Json.GetInt(d, "schema", 1), TxId = Json.GetString(d, "txid"), Created = Json.GetString(d, "created"),
                State = Json.GetString(d, "state", TxStates.Ready), Summary = Json.GetString(d, "summary", ""), Reason = Json.GetString(d, "reason"),
                Kind = Json.GetString(d, "kind", "install"), Attempts = Json.GetInt(d, "attempts"),
            };
            foreach (var o in Json.GetArray(d, "ops") ?? new List<object>()) { var op = TxOp.FromDict(o as Dictionary<string, object>); if (op != null) m.Ops.Add(op); }
            foreach (var o in Json.GetArray(d, "verify") ?? new List<object>()) { var v = TxVerify.FromDict(o as Dictionary<string, object>); if (v != null) m.Verify.Add(v); }
            var recs = Json.GetArray(d, "records");
            if (recs != null) { foreach (var o in recs) { var r = TxRecord.FromDict(o as Dictionary<string, object>); if (r != null) m.Records.Add(r); } }
            else { var r = TxRecord.FromDict(Json.GetObject(d, "record")); if (r != null) m.Records.Add(r); }
            m.Unrecord = StagingIO.Strings(Json.GetArray(d, "unrecord"));
            return m;
        }

        internal static TxManifest Load(string path) => FromDict(StagingIO.ReadJson(path));
        internal void Save(string path) => StagingIO.WriteJson(path, ToDict());
        internal DateTime CreatedUtc => StagingIO.ParseIso(Created, DateTime.MinValue);
    }

    // ---------------- state.json ----------------

    internal sealed class FileRecord
    {
        internal string Root, Path, Sha256;
        internal Dictionary<string, object> ToDict() { var d = new Dictionary<string, object> { ["root"] = Root, ["path"] = Path }; StagingIO.Put(d, "sha256", Sha256); return d; }
        internal static FileRecord FromDict(Dictionary<string, object> d) => d == null ? null : new FileRecord
        { Root = Json.GetString(d, "root"), Path = Json.GetString(d, "path"), Sha256 = Json.GetString(d, "sha256") };
    }

    internal sealed class InstallRecord
    {
        internal string Id, Guid, Name, Version, Source, InstallDir, Kind, TxId, Installed;
        internal List<FileRecord> Files = new List<FileRecord>();

        internal Dictionary<string, object> ToDict()
        {
            var d = new Dictionary<string, object> { ["id"] = Id };
            StagingIO.Put(d, "guid", Guid); StagingIO.Put(d, "name", Name); StagingIO.Put(d, "version", Version); StagingIO.Put(d, "source", Source);
            StagingIO.Put(d, "installDir", InstallDir); StagingIO.Put(d, "kind", Kind); StagingIO.Put(d, "txid", TxId); StagingIO.Put(d, "installed", Installed);
            d["files"] = StagingIO.Objs(Files, f => f.ToDict());
            return d;
        }
        internal static InstallRecord FromDict(Dictionary<string, object> d)
        {
            if (d == null) return null;
            var r = new InstallRecord
            {
                Id = Json.GetString(d, "id"), Guid = Json.GetString(d, "guid"), Name = Json.GetString(d, "name"), Version = Json.GetString(d, "version"),
                Source = Json.GetString(d, "source"), InstallDir = Json.GetString(d, "installDir"), Kind = Json.GetString(d, "kind"),
                TxId = Json.GetString(d, "txid"), Installed = Json.GetString(d, "installed"),
            };
            foreach (var o in Json.GetArray(d, "files") ?? new List<object>()) { var f = FileRecord.FromDict(o as Dictionary<string, object>); if (f != null) r.Files.Add(f); }
            return r;
        }
        internal InstallRecord Clone() => FromDict(ToDict());
    }

    internal sealed class InstallState
    {
        internal int Schema = 1;
        internal string DisabledFolder = "disabledPlugins";
        internal readonly Dictionary<string, InstallRecord> Installs = new Dictionary<string, InstallRecord>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, string> Pins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // GameBuild cache (spec 6.5): Assembly-CSharp.dll hash keyed by size + mtime
        internal long GameAsmSize; internal long GameAsmMtime; internal string GameAsmSha256;

        internal static InstallState Load(string path)
        {
            var s = new InstallState();
            var d = StagingIO.ReadJson(path);
            if (d == null) return s;
            s.Schema = Json.GetInt(d, "schema", 1);
            s.DisabledFolder = Json.GetString(d, "disabledFolder", s.DisabledFolder);
            var inst = Json.GetObject(d, "installs");
            if (inst != null) foreach (var kv in inst) { var r = InstallRecord.FromDict(kv.Value as Dictionary<string, object>); if (r != null) { r.Id = r.Id ?? kv.Key; s.Installs[kv.Key] = r; } }
            var pins = Json.GetObject(d, "pins");
            if (pins != null) foreach (var kv in pins) if (kv.Value is string v) s.Pins[kv.Key] = v;
            var gb = Json.GetObject(d, "gameAssembly");
            if (gb != null) { s.GameAsmSize = Json.GetLong(gb, "size"); s.GameAsmMtime = Json.GetLong(gb, "mtime"); s.GameAsmSha256 = Json.GetString(gb, "sha256"); }
            return s;
        }

        internal void Save(string path)
        {
            var inst = new Dictionary<string, object>();
            foreach (var kv in Installs) inst[kv.Key] = kv.Value.ToDict();
            var pins = new Dictionary<string, object>();
            foreach (var kv in Pins) pins[kv.Key] = kv.Value;
            var d = new Dictionary<string, object> { ["schema"] = Schema, ["disabledFolder"] = DisabledFolder, ["installs"] = inst, ["pins"] = pins };
            if (GameAsmSha256 != null) d["gameAssembly"] = new Dictionary<string, object> { ["size"] = GameAsmSize, ["mtime"] = GameAsmMtime, ["sha256"] = GameAsmSha256 };
            StagingIO.WriteJson(path, d);
        }

        internal InstallRecord FindByGuid(string guid)
        {
            if (guid == null) return null;
            foreach (var r in Installs.Values) if (string.Equals(r.Guid ?? r.Id, guid, StringComparison.OrdinalIgnoreCase)) return r;
            return null;
        }
    }

    // ---------------- pending-verify.json, boot-ok.json ----------------

    internal sealed class VerifyEntry
    {
        internal string Id, Guid, Version, TxId; internal bool Manager; internal int Launches;
        internal Dictionary<string, object> ToDict()
        {
            var d = new Dictionary<string, object> { ["id"] = Id, ["version"] = Version, ["txid"] = TxId, ["launches"] = Launches };
            StagingIO.Put(d, "guid", Guid); if (Manager) d["manager"] = true;
            return d;
        }
        internal static VerifyEntry FromDict(Dictionary<string, object> d) => d == null ? null : new VerifyEntry
        {
            Id = Json.GetString(d, "id"), Guid = Json.GetString(d, "guid"), Version = Json.GetString(d, "version"), TxId = Json.GetString(d, "txid"),
            Manager = Json.GetBool(d, "manager"), Launches = Json.GetInt(d, "launches"),
        };

        internal static List<VerifyEntry> LoadAll(string path)
        {
            var r = new List<VerifyEntry>();
            var d = StagingIO.ReadJson(path);
            foreach (var o in Json.GetArray(d, "pending") ?? new List<object>()) { var v = FromDict(o as Dictionary<string, object>); if (v != null) r.Add(v); }
            return r;
        }
        internal static void SaveAll(string path, List<VerifyEntry> list)
        {
            if (list.Count == 0) { try { if (File.Exists(path)) File.Delete(path); } catch { } return; }
            StagingIO.WriteJson(path, new Dictionary<string, object> { ["schema"] = 1, ["pending"] = StagingIO.Objs(list, v => v.ToDict()) });
        }
    }

    // ---------------- last-apply.json ----------------

    internal sealed class ApplyTxResult
    {
        internal string TxId, Summary, State, Reason;
        internal Dictionary<string, object> ToDict()
        {
            var d = new Dictionary<string, object> { ["txid"] = TxId, ["summary"] = Summary ?? "", ["state"] = State };
            StagingIO.Put(d, "reason", Reason);
            return d;
        }
        internal static ApplyTxResult FromDict(Dictionary<string, object> d) => d == null ? null : new ApplyTxResult
        { TxId = Json.GetString(d, "txid"), Summary = Json.GetString(d, "summary"), State = Json.GetString(d, "state"), Reason = Json.GetString(d, "reason") };
    }

    internal sealed class LastApply
    {
        internal string When;
        internal int Applied, Failed, RolledBack, PendingLocked, Broken;
        internal int Mods;            // mods changed by the applied transactions (records + uninstalls)
        internal bool Seen;
        internal List<string> Lines = new List<string>();
        internal List<ApplyTxResult> Results = new List<ApplyTxResult>();

        internal Dictionary<string, object> ToDict() => new Dictionary<string, object>
        {
            ["schema"] = 1, ["when"] = When, ["applied"] = Applied, ["mods"] = Mods, ["failed"] = Failed, ["rolledBack"] = RolledBack,
            ["pendingLocked"] = PendingLocked, ["broken"] = Broken, ["seen"] = Seen,
            ["lines"] = StagingIO.Objs(Lines, s => s), ["results"] = StagingIO.Objs(Results, r => r.ToDict()),
        };
        internal static LastApply Load(string path)
        {
            var d = StagingIO.ReadJson(path);
            if (d == null) return null;
            var l = new LastApply
            {
                When = Json.GetString(d, "when"), Applied = Json.GetInt(d, "applied"), Mods = Json.GetInt(d, "mods"), Failed = Json.GetInt(d, "failed"),
                RolledBack = Json.GetInt(d, "rolledBack"), PendingLocked = Json.GetInt(d, "pendingLocked"), Broken = Json.GetInt(d, "broken"),
                Seen = Json.GetBool(d, "seen"), Lines = StagingIO.Strings(Json.GetArray(d, "lines")),
            };
            foreach (var o in Json.GetArray(d, "results") ?? new List<object>()) { var r = ApplyTxResult.FromDict(o as Dictionary<string, object>); if (r != null) l.Results.Add(r); }
            return l;
        }
        internal void Save(string path) => StagingIO.WriteJson(path, ToDict());
    }

    // ---------------- backup journal ----------------

    /// One reversible step of an applied transaction. Paths are relative to the BepInEx root ('/' separators).
    internal sealed class JournalEntry
    {
        internal string T;        // "put" (Target replaced/created; Bak = previous file in the backup dir or null; Aside = renamed-aside original)
                                  // "del" (Target moved to Bak) | "mv" (From moved to To)
        internal string Target, Bak, Aside, From, To;
        internal Dictionary<string, object> ToDict()
        {
            var d = new Dictionary<string, object> { ["t"] = T };
            StagingIO.Put(d, "target", Target); StagingIO.Put(d, "bak", Bak); StagingIO.Put(d, "aside", Aside); StagingIO.Put(d, "from", From); StagingIO.Put(d, "to", To);
            return d;
        }
        internal static JournalEntry FromDict(Dictionary<string, object> d) => d == null ? null : new JournalEntry
        { T = Json.GetString(d, "t"), Target = Json.GetString(d, "target"), Bak = Json.GetString(d, "bak"), Aside = Json.GetString(d, "aside"), From = Json.GetString(d, "from"), To = Json.GetString(d, "to") };
    }

    internal sealed class Journal
    {
        internal string TxId, Summary, Applied;
        internal bool RolledBack;
        internal readonly List<JournalEntry> Entries = new List<JournalEntry>();
        /// state.json records before the transaction (null value = there was none): restored by a rollback.
        internal readonly Dictionary<string, InstallRecord> Previous = new Dictionary<string, InstallRecord>(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> PreviousMissing = new List<string>();

        internal Dictionary<string, object> ToDict()
        {
            var prev = new Dictionary<string, object>();
            foreach (var kv in Previous) prev[kv.Key] = kv.Value.ToDict();
            return new Dictionary<string, object>
            {
                ["txid"] = TxId, ["summary"] = Summary ?? "", ["applied"] = Applied, ["rolledBack"] = RolledBack,
                ["entries"] = StagingIO.Objs(Entries, e => e.ToDict()), ["previous"] = prev, ["previousMissing"] = StagingIO.Objs(PreviousMissing, s => s),
            };
        }
        internal static Journal Load(string path)
        {
            var d = StagingIO.ReadJson(path);
            if (d == null) return null;
            var j = new Journal { TxId = Json.GetString(d, "txid"), Summary = Json.GetString(d, "summary"), Applied = Json.GetString(d, "applied"), RolledBack = Json.GetBool(d, "rolledBack") };
            foreach (var o in Json.GetArray(d, "entries") ?? new List<object>()) { var e = JournalEntry.FromDict(o as Dictionary<string, object>); if (e != null) j.Entries.Add(e); }
            var prev = Json.GetObject(d, "previous");
            if (prev != null) foreach (var kv in prev) { var r = InstallRecord.FromDict(kv.Value as Dictionary<string, object>); if (r != null) j.Previous[kv.Key] = r; }
            j.PreviousMissing.AddRange(StagingIO.Strings(Json.GetArray(d, "previousMissing")));
            return j;
        }
        internal void Save(string path) => StagingIO.WriteJson(path, ToDict());
    }
}
