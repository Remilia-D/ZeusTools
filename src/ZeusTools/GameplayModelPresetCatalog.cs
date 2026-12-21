using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ZeusTweaker
{
    // The public control combines existing recipes. Physical field identities,
    // profile values and the original per-field restore rules stay unchanged.
    internal static class GameplayModelPresetCatalog
    {
        internal const string EliteGroup = "elite-population";

        internal static ReadOnlyCollection<ModelQuickToggleUiGroup> BuildGroups(
            IEnumerable<ModelQuickToggleDefinition> definitions)
        {
            return new ReadOnlyCollection<ModelQuickToggleUiGroup>(
                ModelEditorUiCatalog.BuildQuickToggleGroups(definitions)
                    .Where(group => group.Id != "horse-storage" && group.Id != "armor-storage").ToList());
        }

        internal static string[] DefinitionIds(string definitionId)
        {
            if (definitionId != "elite-population-2x" && definitionId != "elite-population-4x")
                return new[] { definitionId };
            string tier = definitionId.Substring(EliteGroup.Length);
            return new[] { definitionId, "horse-storage" + tier, "armor-storage" + tier };
        }

        internal static IList<ModelQuickToggleState> ReadStates(ModelQuickToggleUiGroup group,
            IDictionary<string, ModelQuickToggleState> states)
        {
            return group.Options.Select(option => ReadState(option, states)).ToList();
        }

        private static ModelQuickToggleState ReadState(ModelQuickToggleUiOption option,
            IDictionary<string, ModelQuickToggleState> states)
        {
            string[] ids = DefinitionIds(option.Definition.Id);
            if (ids.Length == 1) return states[ids[0]];
            var members = ids.Where(states.ContainsKey).Select(id => states[id]).ToList();
            bool available = members.Count == ids.Length && members.All(state => state.Available);
            bool enabled = available && members.All(state => state.Enabled);
            bool original = available && members.All(state => state.StatusText == "已关闭（原版值）");
            string text = !available ? "不可用：未完整读取人口和军事物资储量。" :
                enabled ? "已开启" : original ? "已关闭（原版值）" : "自定义/混合值";
            return new ModelQuickToggleState(option.Definition, available, enabled, text);
        }

        internal static IDictionary<string, int> BuildTargets(ModelQuickToggleService quick,
            string definitionId, bool enabled)
        {
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            // Calculate and validate every component before publishing a single
            // memory update, so failures cannot leave a partly staged selection.
            foreach (string id in DefinitionIds(definitionId))
                foreach (var target in quick.GetPendingTargets(id, enabled))
                {
                    int existing;
                    if (result.TryGetValue(target.Key, out existing) && existing != target.Value)
                        throw new InvalidOperationException("联动档位包含冲突的目标数值。");
                    result[target.Key] = target.Value;
                }
            return result;
        }
    }
}
