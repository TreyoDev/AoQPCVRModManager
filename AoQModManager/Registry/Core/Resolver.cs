// AoQ Mod Manager v2: dependency resolution (WP6, spec 6.7). Unity-free.
// Transitive over the merged catalog with the chosen source per id. Installed and satisfying: skip. Installed but too
// old: its update joins the plan. Disabled dependency: an enable step (confirm says so). Missing everywhere: blocked,
// naming the id. Conflicts and cycles: blocked. requires.manager above the running manager: "Update AoQ Mod Manager
// first". Steps are ordered dependencies first.
using System;
using System.Collections.Generic;
using System.Linq;
using AoQModManager.Shared;

namespace AoQModManager.Registry
{
    internal sealed class InstalledInfo
    {
        internal string Id;
        internal SemVer Version;
        internal bool Disabled;
        internal string Source;        // install source (state.json), null = manual
    }

    internal sealed class ResolveContext
    {
        internal Catalog Catalog;
        internal Func<string, InstalledInfo> Installed = _ => null;
        internal Func<string, string> Pin = _ => null;
        internal string BuildId = Compat.PublicUnknown;
        internal bool Beta;
        internal SemVer ManagerVersion;
        internal SemVer BepInExVersion;
    }

    internal enum StepAction { Install, Update, Downgrade, Reinstall, Enable }

    internal sealed class PlanStep
    {
        internal string Id, Name;
        internal StepAction Action;
        internal Offer Offer;
        internal RegRelease Release;
        internal PlatformRelease Platform;
        internal InstalledInfo Installed;
        internal bool Incompatible;
        internal bool AlsoEnable;      // a disabled dependency that also gets updated
        internal string RequestedBy;   // null = the mod the user asked for
        internal long Size => Platform?.TotalSize ?? 0;
        public override string ToString()
            => Action + " " + Id + (Release != null ? " " + Release.Version : "") + (Installed?.Version != null ? " (installed " + Installed.Version + ")" : "");
    }

    internal sealed class Plan
    {
        internal readonly List<PlanStep> Steps = new List<PlanStep>();
        internal readonly List<string> Errors = new List<string>();
        internal readonly List<string> Confirms = new List<string>();    // must be confirmed by the user before staging
        internal bool NeedsManagerUpdate;
        internal bool Ok => Errors.Count == 0;
        internal PlanStep Root => Steps.LastOrDefault(s => s.RequestedBy == null);
        internal long TotalSize => Steps.Sum(s => s.Action == StepAction.Enable ? 0 : s.Size);
        internal PlanStep Find(string id) => Steps.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    internal static class Resolver
    {
        /// version: exact release (Versions... / downgrade), null = newest compatible. allowIncompatible: the user is
        /// installing explicitly (a confirm is added); Update All passes false.
        internal static Plan Resolve(ResolveContext ctx, string id, string version, bool allowIncompatible)
        {
            var plan = new Plan();
            Visit(ctx, plan, id, null, version, null, false, allowIncompatible, new List<string>());
            return plan;
        }

        private static void Visit(ResolveContext ctx, Plan plan, string id, string range, string exact, string requestedBy, bool optional,
            bool allowIncompatible, List<string> stack)
        {
            if (stack.Any(s => string.Equals(s, id, StringComparison.OrdinalIgnoreCase)))
            {
                plan.Errors.Add("dependency cycle: " + string.Join(" -> ", stack.Concat(new[] { id }).ToArray()));
                return;
            }
            SemVerRange r = null;
            if (range != null && !SemVerRange.TryParse(range, out r)) { plan.Errors.Add("bad version range '" + range + "' for " + id); return; }

            var planned = plan.Find(id);
            if (planned != null)
            {
                if (r != null && planned.Release != null && !r.IsSatisfiedBy(planned.Release.V, true))
                    plan.Errors.Add(requestedBy + " needs " + id + " " + range + ", but " + planned.Release.Version + " is planned");
                return;
            }

            var inst = ctx.Installed(id);
            bool isRoot = requestedBy == null;
            if (!isRoot && inst != null && inst.Version != null && (r == null || r.IsSatisfiedBy(inst.Version, true)))
            {
                if (inst.Disabled)
                {
                    plan.Steps.Add(new PlanStep { Id = id, Name = id, Action = StepAction.Enable, Installed = inst, RequestedBy = requestedBy });
                    plan.Confirms.Add(id + " is disabled and will be enabled (needed by " + requestedBy + ")");
                }
                return;
            }

            var merged = ctx.Catalog?.Find(id);
            if (merged == null)
            {
                if (optional) return;
                plan.Errors.Add(isRoot ? id + " is not listed by any source" : "missing dependency " + id + (range != null ? " " + range : "") + " (needed by " + requestedBy + ", not in any source)");
                return;
            }
            var offer = Catalog.Choose(merged, inst?.Source, ctx.Pin(id));
            if (offer == null)
            {
                plan.Errors.Add(id + " is no longer listed by its source " + (ctx.Pin(id) ?? inst?.Source) + " (switch the source in its detail view)");
                return;
            }
            string name = offer.Mod.Name ?? id;

            RegRelease rel;
            bool incompatible = false;
            if (exact != null)
            {
                rel = Compat.Find(offer.Mod, exact);
                if (rel == null || rel.For(Compat.Platform) == null) { plan.Errors.Add(name + " " + exact + " is not available for PC VR"); return; }
                incompatible = !Compat.IsCompatible(rel, ctx.BuildId);
            }
            else
            {
                rel = Compat.Pick(offer.Mod, ctx.BuildId, ctx.Beta, true, r);
                if (rel == null)
                {
                    rel = Compat.Pick(offer.Mod, ctx.BuildId, ctx.Beta, false, r);
                    if (rel == null)
                    {
                        if (optional) return;
                        plan.Errors.Add("no release of " + name + (range != null ? " matching " + range : "") + " for PC VR" + (ctx.Beta ? "" : " on the stable channel"));
                        return;
                    }
                    incompatible = true;
                }
            }
            if (incompatible)
            {
                if (!allowIncompatible) { plan.Errors.Add(name + " " + rel.Version + " is not marked for this game build (" + ctx.BuildId + ")"); return; }
                plan.Confirms.Add(name + " " + rel.Version + " is not marked for this game build (" + ctx.BuildId + ")");
            }

            string req = Compat.RequirementsProblem(rel, ctx.ManagerVersion, ctx.BepInExVersion);
            if (req != null)
            {
                if (req.StartsWith("needs AoQ Mod Manager")) { plan.NeedsManagerUpdate = true; plan.Errors.Add("Update AoQ Mod Manager first: " + name + " " + rel.Version + " " + req); }
                else plan.Errors.Add(name + " " + rel.Version + " " + req);
                return;
            }

            var pr = rel.For(Compat.Platform);
            var manual = pr.Artifacts.FirstOrDefault(a => a.IsManual);
            if (manual != null)
            {
                plan.Errors.Add(name + " must be installed manually: " + (manual.Instructions ?? "see its homepage"));
                return;
            }

            StepAction action;
            if (inst == null || inst.Version == null) action = StepAction.Install;
            else
            {
                int c = SemVer.Compare(rel.V, inst.Version);
                action = c > 0 ? StepAction.Update : c < 0 ? StepAction.Downgrade : StepAction.Reinstall;
            }
            if (action == StepAction.Downgrade) plan.Confirms.Add("Install " + name + " " + rel.Version + " over " + inst.Version + "?");

            // conflicts with installed (enabled) mods or other planned steps
            foreach (var cf in pr.Conflicts)
            {
                SemVerRange cr = null;
                if (cf.Version != null) SemVerRange.TryParse(cf.Version, out cr);
                var ci = ctx.Installed(cf.Id);
                if (ci != null && !ci.Disabled && (cr == null || (ci.Version != null && cr.IsSatisfiedBy(ci.Version, true))))
                { plan.Errors.Add(name + " conflicts with " + cf.Id + (ci.Version != null ? " " + ci.Version : "") + " (installed)"); return; }
                var cp = plan.Find(cf.Id);
                if (cp != null && cp.Release != null && (cr == null || cr.IsSatisfiedBy(cp.Release.V, true)))
                { plan.Errors.Add(name + " conflicts with " + cf.Id + " " + cp.Release.Version + " (in this install)"); return; }
            }

            stack.Add(id);
            foreach (var d in pr.Dependencies)
                Visit(ctx, plan, d.Id, d.Version, null, name, d.Optional, false, stack);
            stack.RemoveAt(stack.Count - 1);
            if (!plan.Ok) return;

            plan.Steps.Add(new PlanStep
            {
                Id = id, Name = name, Action = action, Offer = offer, Release = rel, Platform = pr, Installed = inst,
                Incompatible = incompatible, RequestedBy = requestedBy, AlsoEnable = !isRoot && inst != null && inst.Disabled,
            });
            if (!isRoot && inst != null && inst.Disabled) plan.Confirms.Add(id + " is disabled and will be updated and enabled (needed by " + requestedBy + ")");
        }
    }
}
