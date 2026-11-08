// AoQ Mod Manager v2: merging several sources (WP6, spec 6.4). Unity-free.
// Merge key = mod id. Each merged mod keeps every offer in source priority order. A mod updates from the source it
// was installed from, or an explicit pin, or (manual installs) the highest-priority source listing it. The manager
// never silently switches sources (no signing: a source is a trust root).
using System;
using System.Collections.Generic;
using System.Linq;

namespace AoQModManager.Registry
{
    internal sealed class SourceDoc
    {
        internal string Url;
        internal int Priority;          // 0 = highest
        internal RegistryDoc Doc;
        internal string Name => Doc?.DisplayName ?? Url;
    }

    internal sealed class Offer
    {
        internal SourceDoc Source;
        internal RegMod Mod;
        public override string ToString() => Mod.Id + " from " + Source.Name;
    }

    internal sealed class MergedMod
    {
        internal string Id;
        internal readonly List<Offer> Offers = new List<Offer>();
        internal Offer Primary => Offers.Count > 0 ? Offers[0] : null;
        internal Offer FromSource(string url) => url == null ? null : Offers.FirstOrDefault(o => string.Equals(o.Source.Url, url, StringComparison.OrdinalIgnoreCase));
    }

    internal sealed class Catalog
    {
        internal readonly Dictionary<string, MergedMod> Mods = new Dictionary<string, MergedMod>(StringComparer.OrdinalIgnoreCase);
        internal readonly List<GameBuildDef> GameBuilds = new List<GameBuildDef>();
        internal readonly List<SourceDoc> Sources = new List<SourceDoc>();

        internal MergedMod Find(string id) => id != null && Mods.TryGetValue(id, out var m) ? m : null;

        internal static Catalog Merge(IEnumerable<SourceDoc> sources)
        {
            var c = new Catalog();
            var buildIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in sources.Where(x => x?.Doc != null).OrderBy(x => x.Priority))
            {
                c.Sources.Add(s);
                foreach (var b in s.Doc.GameBuilds) if (buildIds.Add(b.Id)) c.GameBuilds.Add(b);   // first source wins per build id
                foreach (var m in s.Doc.Mods)
                {
                    if (!c.Mods.TryGetValue(m.Id, out var mm)) c.Mods[m.Id] = mm = new MergedMod { Id = m.Id };
                    mm.Offers.Add(new Offer { Source = s, Mod = m });
                }
            }
            return c;
        }

        /// pin > install source > highest priority (manual installs / new installs). Null when the install source or
        /// the pinned source does not list the mod any more (no silent switch).
        internal static Offer Choose(MergedMod m, string installSource, string pin)
        {
            if (m == null) return null;
            if (!string.IsNullOrEmpty(pin)) return m.FromSource(pin);
            if (!string.IsNullOrEmpty(installSource)) return m.FromSource(installSource);
            return m.Primary;
        }

        /// "also in homelab (2.1.0)" information for the detail view.
        internal static List<Offer> Others(MergedMod m, Offer chosen) => m == null ? new List<Offer>() : m.Offers.Where(o => o != chosen).ToList();
    }
}
