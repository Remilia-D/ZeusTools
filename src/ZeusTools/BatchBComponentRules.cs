using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace ZeusTweaker
{
    // One physical component per hook; public parameters never own shared code.
    internal static class BatchBComponentRules
    {
        internal static IDictionary<string, string[]> Dependencies
        {
            get
            {
                var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
                result.Add(HousingSupplyPatchCatalog.ComponentId,
                    HousingSupplyPatchCatalog.Options.Select(option => option.Id).ToArray());
                foreach (var pair in IndustrySupplyPatchCatalog.ComponentDependencies)
                    result.Add(pair.Key, pair.Value);
                result.Add(WalkerSpeedPatchCatalog.ComponentId,WalkerSpeedPatchCatalog.Options.Select(x=>x.Id).ToArray());
                return result;
            }
        }

        internal static bool IsComponentId(string id) { return Dependencies.ContainsKey(id); }
        internal static bool IsCandidateId(string id)
        { return WalkerSpeedPatchCatalog.IsCandidateId(id) || HousingSupplyPatchCatalog.IsCandidateId(id) || IndustrySupplyPatchCatalog.IsCandidateId(id) || IsComponentId(id); }

        internal static void CompleteTargets(IDictionary<string, string> targets, ExecutablePatchInspection current)
        {
            foreach (var pair in Dependencies)
            {
                if(pair.Key==WalkerSpeedPatchCatalog.ComponentId && current.RequiresByteLayoutUpgrade(pair.Key))
                {
                    // Any write migrates a complete known old layout to the stateless
                    // component, preserving every independently owned choice.
                    foreach(string id in pair.Value) if(!targets.ContainsKey(id)) targets[id]=current.StateFor(id)==ExecutablePatchState.Applied ? "enabled" : "original";
                }
                bool needed = pair.Value.Any(id => targets.ContainsKey(id)
                    ? targets[id] != "original" : current.StateFor(id) == ExecutablePatchState.Applied);
                string expected = needed ? "enabled" : "original";
                string explicitTarget;
                if (targets.TryGetValue(pair.Key, out explicitTarget) && explicitTarget != expected)
                    throw new InvalidDataException("共享组件目标与物资/行业开关不一致：" + pair.Key);
                targets[pair.Key] = expected;
            }
        }

        internal static bool IsConsistent(IDictionary<string, ExecutablePatchState> states, out string reason)
        {
            foreach (var pair in Dependencies)
            {
                ExecutablePatchState component;
                if (!states.TryGetValue(pair.Key, out component) ||
                    (component != ExecutablePatchState.Original && component != ExecutablePatchState.Applied))
                { reason = "共享组件缺失或损坏：" + pair.Key; return false; }
                bool needed = false;
                foreach (string id in pair.Value)
                {
                    ExecutablePatchState state;
                    if (!states.TryGetValue(id, out state) ||
                        (state != ExecutablePatchState.Original && state != ExecutablePatchState.Applied))
                    { reason = "物资/行业参数缺失或非法：" + id; return false; }
                    needed |= state == ExecutablePatchState.Applied;
                }
                if (needed != (component == ExecutablePatchState.Applied))
                { reason = "物资/行业参数与共享组件不一致：" + pair.Key; return false; }
            }
            reason = null;
            return true;
        }
    }
}
