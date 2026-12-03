// AoQ Mod Manager v2: update engine contract (WP1; implemented in Registry/ + Install/, WP6; consumed by Home pages
// WP5 (Mods badges, detail buttons, MODDED "| N updates", Updates tab badge) and the host (menu-open check, WP2)).
// Spec 6 and 7. Every operation is asynchronous (coroutines/UnityWebRequest on the main thread), reports through
// callbacks, never blocks a frame and never throws to the caller.
using System;
using System.Collections.Generic;

namespace AoQModManager.Services
{
    internal enum SourceState { Unknown, Ok, Offline, Error, NeedsNewerManager }

    internal sealed class SourceStatus
    {
        internal string Url;
        internal string Name;
        internal SourceState State;
        internal string Message;              // error text / "cached from <time>"
        internal DateTime? FetchedUtc;
        internal DateTime? CachedUtc;         // when offline: age of the cached copy
    }

    internal sealed class UpdateInfo
    {
        internal string Id;                   // registry id
        internal string Name;
        internal string Guid;                 // plugin GUID when known
        internal string InstalledVersion;
        internal string NewVersion;
        internal long SizeBytes;
        internal string Changelog;            // rich text, sanitized
        internal bool Disabled;               // installed but disabled
        internal bool IsManager;              // self-update
    }

    internal sealed class CatalogMod
    {
        internal string Id;
        internal string Name;
        internal string Summary;
        internal string Description;
        internal List<string> Authors = new List<string>();
        internal List<string> Tags = new List<string>();
        internal string Source;               // source URL it comes from (pinned/first)
        internal string SourceName;
        internal string Guid;
        internal string LatestVersion;
        internal List<string> Versions = new List<string>();   // newest first, compatible with this build
        internal bool Compatible = true;      // this game build matches
        internal bool Private;                // legacy registry "private" flag: ignored by the UI
        internal string IconUrl;
        internal List<string> Screenshots = new List<string>();
        internal string GitHubUrl;
        internal List<string> Dependencies = new List<string>();   // "id range"
    }

    internal sealed class PendingTransaction
    {
        internal string TxId;
        internal string Summary;              // "Update SomeMod 1.0.0 -> 1.1.0, install X"
        internal DateTime CreatedUtc;
        internal bool Ready;                  // fully downloaded + verified; applied at next launch
        internal List<string> ModIds = new List<string>();   // registry ids this transaction installs or updates
    }

    internal sealed class OpResult
    {
        internal bool Ok;
        internal string Message;              // footer/toast text
        internal string TxId;                 // staged transaction, if any
        internal bool NeedsRestart;
        internal static OpResult Success(string msg, string tx = null) => new OpResult { Ok = true, Message = msg, TxId = tx, NeedsRestart = tx != null };
        internal static OpResult Failure(string msg) => new OpResult { Ok = false, Message = msg };
    }

    internal sealed class ApplyReport
    {
        internal int Applied, Failed, RolledBack;
        internal List<string> Lines = new List<string>();
        internal DateTime WhenUtc;
    }

    internal interface IUpdateService
    {
        bool IsChecking { get; }
        DateTime? LastCheckUtc { get; }
        IReadOnlyList<SourceStatus> Sources { get; }
        IReadOnlyList<UpdateInfo> Updates { get; }
        IReadOnlyList<CatalogMod> Catalog { get; }
        IReadOnlyList<PendingTransaction> Pending { get; }
        ApplyReport LastApply { get; }
        /// Bumped whenever any of the lists above changes.
        int Revision { get; }
        event Action Changed;

        CatalogMod FindMod(string registryId);
        CatalogMod FindByGuid(string pluginGuid);
        UpdateInfo FindUpdate(string registryIdOrGuid);

        /// force = ignore Updates.MinCheckIntervalMinutes ("Check now").
        void CheckNow(bool force);
        /// The host calls this on every menu open (spec 1.1 step 5); honours CheckOnMenuOpen + min interval.
        void NotifyMenuOpened();

        void Install(string registryId, string version, Action<OpResult> done);   // version null = latest compatible
        void Update(string registryId, Action<OpResult> done);
        void UpdateAll(Action<OpResult> done);
        void Uninstall(string registryId, Action<OpResult> done);
        void CancelPending(string txId, Action<OpResult> done);

        bool CanRestart { get; }
        /// spec 7.4: Steam relaunch when SteamAppId/SteamGameId is set, else the exe; suppressed in test builds.
        void RestartNow();
    }
}
