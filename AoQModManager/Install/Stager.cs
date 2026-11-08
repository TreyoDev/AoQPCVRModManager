// AoQ Mod Manager v2: staging writer (WP6, spec 7.2 steps 3-4). Verifies downloads (size, SHA-256) on a worker
// thread, extracts zips under PathPolicy, builds the ops and writes manifest.json last (a transaction exists only
// once its manifest exists). Also stages non-download transactions (Manage Mods moves from WP5, rollbacks, the shim
// self-update) and lists/cancels pending ones.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AoQModManager.Registry;
using AoQModManager.Services;
using AoQModManager.Shared;

namespace AoQModManager.Install
{
    internal sealed class StagedArtifact
    {
        internal RegArtifact A;
        internal string PartPath;
        internal int Index;
    }

    internal sealed class StageStep
    {
        internal PlanStep Step;
        internal InstalledMod Inst;          // inventory entry (null = not installed)
        internal string InstallDir;
        internal string MainKind;            // plugin / patcher / manager / asset
        internal bool EnabledAfter;          // plugin will load after apply (verify entry)
        internal string FlatHash;            // v1 flat install to migrate: sha256 of plugins/<file>
        internal string FlatRoot, FlatPath;
        internal bool Migrate;               // flat install or a folder shared with other plugins: move to InstallDir
        internal readonly List<StagedArtifact> Artifacts = new List<StagedArtifact>();
    }

    internal static class Stager
    {
        internal static string TxDir(string txid) => Engine.Paths.TxDir(txid);

        /// Worker thread: verify every download, lay out files/, build the manifest. Throws with a user-facing message.
        internal static TxManifest Build(string txid, string summary, List<StageStep> steps)
        {
            string txDir = TxDir(txid);
            var m = new TxManifest { TxId = txid, Created = StagingIO.Iso(DateTime.UtcNow), Summary = summary, Kind = "install" };
            foreach (var s in steps)
            {
                var ps = s.Step;
                if (ps.Action == StepAction.Enable)
                {
                    m.Ops.Add(new TxOp { Op = "enable", Id = ps.Id, Path = DisabledRel(s.Inst) });
                    continue;
                }
                var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool flatDisabledStays = s.Inst != null && s.Inst.Disabled && s.Migrate && !ps.AlsoEnable;
                foreach (var sa in s.Artifacts)
                {
                    var a = sa.A;
                    long len = File.Exists(sa.PartPath) ? new FileInfo(sa.PartPath).Length : -1;
                    if (len < 0) throw new IOException("download missing: " + sa.PartPath);
                    if (a.Size > 0 && len != a.Size) throw new IOException("size mismatch for " + Label(a) + ": the list says " + a.Size + " bytes, got " + len);
                    string sha = Hash.Sha256File(sa.PartPath);
                    if (!Hash.HexEquals(sha, a.Sha256))
                    {
                        Downloader.TryDelete(sa.PartPath);
                        throw new IOException("SHA-256 mismatch for " + Label(a) + ": expected " + a.Sha256.Substring(0, 12) + "..., got " +
                                              sha.Substring(0, 12) + "... (the source changed the file without updating the list)");
                    }
                    string bin = Path.Combine(Path.Combine(txDir, "dl"), sa.Index + ".bin");
                    File.Move(sa.PartPath, bin);

                    string root, prefix = "";
                    switch (a.Kind)
                    {
                        case ArtifactKinds.Patcher: root = PathPolicy.RootPatchers; prefix = s.InstallDir + "/"; break;
                        case ArtifactKinds.Manager: root = PathPolicy.RootManager; break;
                        default:
                            if (flatDisabledStays) { root = PathPolicy.RootDisabled; prefix = s.InstallDir + "/"; }
                            else root = PathPolicy.RootModPrefix + ps.Id;
                            break;
                    }
                    string extRoot = root.StartsWith(PathPolicy.RootModPrefix) ? PathPolicy.RootPlugins : root;
                    string filesBase = "files/" + sa.Index + "/";
                    if (!a.IsZip)
                    {
                        string rel = PathPolicy.CheckTarget(extRoot, a.Path, out string err);
                        if (rel == null) throw new IOException(Label(a) + ": " + err);
                        string to = prefix + rel;
                        if (!targets.Add(root + "|" + to)) throw new IOException("two artifacts write " + to);
                        string dest = Path.Combine(txDir, (filesBase + rel).Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        File.Move(bin, dest);
                        m.Ops.Add(new TxOp { Op = "put", From = filesBase + rel, Root = root, To = to, Sha256 = sha, For = ps.Id });
                    }
                    else
                    {
                        int count = 0; long unpacked = 0;
                        using (var z = ZipReader.Open(bin))
                        {
                            var files = z.Entries.Where(e => !e.IsDirectory).ToList();
                            if (files.Count > PathPolicy.MaxZipEntries) throw new IOException(Label(a) + ": more than " + PathPolicy.MaxZipEntries + " files in the zip");
                            foreach (var e in files)
                            {
                                string rel = PathPolicy.MapZipEntry(e.Name, a.Strip, extRoot, out string err);
                                if (err != null) throw new IOException(Label(a) + ": " + err);
                                if (rel == null) continue;      // outside the strip prefix (readme at the zip root, ...)
                                unpacked += e.UncompressedSize;
                                if (unpacked > PathPolicy.MaxUnpackedBytes) throw new IOException(Label(a) + ": unpacks to more than 128 MB");
                                string to = prefix + rel;
                                if (!targets.Add(root + "|" + to)) throw new IOException("two files write " + to);
                                string dest = Path.Combine(txDir, (filesBase + rel).Replace('/', Path.DirectorySeparatorChar));
                                z.ExtractToFile(e, dest, PathPolicy.MaxUnpackedBytes);
                                m.Ops.Add(new TxOp { Op = "put", From = filesBase + rel, Root = root, To = to, Sha256 = Hash.Sha256File(dest), For = ps.Id });
                                count++;
                            }
                        }
                        File.Delete(bin);
                        if (count == 0) throw new IOException(Label(a) + ": the zip has no files" + (string.IsNullOrEmpty(a.Strip) ? "" : " under " + a.Strip));
                    }
                }

                // files of the previous registry install that the new release no longer has
                if (Engine.State.Installs.TryGetValue(ps.Id, out var old))
                    foreach (var f in old.Files)
                    {
                        string root = f.Root;
                        if (!targets.Contains(root + "|" + f.Path) && f.Path != null)
                            m.Ops.Add(new TxOp { Op = "delete", Root = root, Path = f.Path, IfSha256 = f.Sha256 });
                    }
                // flat or shared-folder install migrates to its own folder: delete only the old DLL (only if unchanged)
                if (s.FlatPath != null && s.FlatHash != null)
                    m.Ops.Add(new TxOp { Op = "delete", Root = s.FlatRoot, Path = s.FlatPath, IfSha256 = s.FlatHash });
                if (ps.AlsoEnable && s.Inst != null && s.Inst.Folder != "" && !s.Migrate)
                    m.Ops.Add(new TxOp { Op = "enable", Id = ps.Id, Path = s.Inst.Folder });

                m.Records.Add(new TxRecord
                {
                    Id = ps.Id, Guid = s.MainKind == ArtifactKinds.Patcher ? null : ps.Id, Name = ps.Name, Version = ps.Release.Version,
                    Source = ps.Offer.Source.Url, InstallDir = s.MainKind == ArtifactKinds.Manager ? PathPolicy.ManagerDir : s.InstallDir, Kind = s.MainKind,
                });
                if (s.EnabledAfter && (s.MainKind == ArtifactKinds.Plugin || s.MainKind == ArtifactKinds.Manager))
                    m.Verify.Add(new TxVerify { Id = ps.Id, Guid = ps.Id, Version = ps.Release.Version, Manager = s.MainKind == ArtifactKinds.Manager });
            }
            if (m.Ops.Count == 0) throw new IOException("nothing to install");
            m.State = TxStates.Ready;
            m.Save(Engine.Paths.ManifestPath(txid));     // written last: the transaction exists from here on
            return m;
        }

        internal static string DisabledRel(InstalledMod inst)
        {
            if (inst == null) return null;
            if (!string.IsNullOrEmpty(inst.Folder)) return inst.Folder;
            return inst.Location != null ? Path.GetFileName(inst.Location) : null;
        }

        private static string Label(RegArtifact a) => Parser.FileNameOf(a.Url) ?? a.Path ?? a.Kind;

        /// Stages a transaction without downloads (Manage Mods moves, rollback, uninstall). Main thread, small I/O.
        internal static OpResult StageOps(string summary, string kind, List<TxOp> ops, List<string> unrecord = null, List<TxRecord> records = null)
        {
            try
            {
                string txid = StagingIO.NewTxId(DateTime.UtcNow);
                var m = new TxManifest { TxId = txid, Created = StagingIO.Iso(DateTime.UtcNow), Summary = summary, Kind = kind ?? "manage", State = TxStates.Ready };
                m.Ops.AddRange(ops);
                if (unrecord != null) m.Unrecord.AddRange(unrecord);
                if (records != null) m.Records.AddRange(records);
                Directory.CreateDirectory(TxDir(txid));
                m.Save(Engine.Paths.ManifestPath(txid));
                return OpResult.Success(summary + ": applied the next time the game starts", txid);
            }
            catch (Exception e) { return OpResult.Failure("Could not stage '" + summary + "': " + e.Message); }
        }

        /// Copies a file into staging/<txid>/files/ and stages a put (self-heal of the shim).
        internal static OpResult StageFile(string summary, string kind, byte[] data, string root, string to)
        {
            string txid = StagingIO.NewTxId(DateTime.UtcNow);
            try
            {
                string rel = "files/0/" + Path.GetFileName(to);
                string dest = Path.Combine(TxDir(txid), rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.WriteAllBytes(dest, data);
                var m = new TxManifest { TxId = txid, Created = StagingIO.Iso(DateTime.UtcNow), Summary = summary, Kind = kind, State = TxStates.Ready };
                m.Ops.Add(new TxOp { Op = "put", From = rel, Root = root, To = to, Sha256 = Hash.Sha256Hex(data) });
                m.Save(Engine.Paths.ManifestPath(txid));
                return OpResult.Success(summary, txid);
            }
            catch (Exception e)
            {
                try { Directory.Delete(TxDir(txid), true); } catch { }
                return OpResult.Failure("Could not stage '" + summary + "': " + e.Message);
            }
        }

        internal static OpResult StageRollback(string appliedTxId, string summary)
            => StageOps(summary ?? "Roll back " + appliedTxId, "rollback", new List<TxOp> { new TxOp { Op = "rollback", TxId = appliedTxId } });

        /// ready / pending-locked transactions in staging/, oldest first.
        internal static List<TxManifest> ListPending()
        {
            var r = new List<TxManifest>();
            try
            {
                if (!Directory.Exists(Engine.Paths.Staging)) return r;
                foreach (var d in Directory.GetDirectories(Engine.Paths.Staging).OrderBy(Path.GetFileName, StringComparer.Ordinal))
                {
                    var m = TxManifest.Load(Path.Combine(d, "manifest.json"));
                    if (m != null && (m.State == TxStates.Ready || m.State == TxStates.PendingLocked)) r.Add(m);
                }
            }
            catch (Exception e) { Plugin.LogOnce("stager.list", "could not list staging: " + e.Message); }
            return r;
        }

        internal static OpResult Cancel(string txid)
        {
            if (string.IsNullOrEmpty(txid) || txid.IndexOfAny(new[] { '/', '\\', '.' }) >= 0) return OpResult.Failure("bad transaction id");
            string d = TxDir(txid);
            if (!Directory.Exists(d)) return OpResult.Failure("no pending transaction " + txid);
            try
            {
                var m = TxManifest.Load(Path.Combine(d, "manifest.json"));
                File.Delete(Path.Combine(d, "manifest.json"));   // first: without a manifest it is junk
                Directory.Delete(d, true);
                return new OpResult { Ok = true, Message = "Cancelled: " + (m?.Summary ?? txid) };
            }
            catch (Exception e) { return OpResult.Failure("Cancel failed: " + e.Message + " (" + d + ")"); }
        }

        /// Applied transactions that can be rolled back (journal present, not rolled back), newest first.
        internal static List<Journal> Backups()
        {
            var r = new List<Journal>();
            try
            {
                if (!Directory.Exists(Engine.Paths.Backup)) return r;
                foreach (var d in Directory.GetDirectories(Engine.Paths.Backup).OrderByDescending(Path.GetFileName, StringComparer.Ordinal))
                {
                    var j = Journal.Load(Path.Combine(d, "journal.json"));
                    if (j != null && !j.RolledBack && j.Applied != null) r.Add(j);
                }
            }
            catch { }
            return r;
        }
    }
}
