using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ZeusTweaker
{
    // Presentation aliases expand into existing physical features before planning.
    internal static class ExecutableFeatureGroupRules
    {
        internal const string FoodId = "housing-supply-food";
        internal const string AllHousingId = "all-housing-supply";
        internal const string AllFastId = "all-industry-fast";
        internal const string AllInputId = "all-industry-input";

        internal static bool IsGroupId(string id)
        {
            return id == FoodId || id == AllHousingId || id == AllFastId || id == AllInputId || id == WalkerSpeedPatchCatalog.Id;
        }

        internal static IList<string> TargetIds(string id)
        {
            if (id == AnnualTradePatchCatalog.QuantityId)
                return new[] { AnnualTradePatchCatalog.QuantityId, AnnualTradePatchCatalog.UnlimitedId };
            if (id == WalkerSpeedPatchCatalog.Id) return WalkerSpeedPatchCatalog.Options.Select(x=>x.Id).ToArray();
            if (id == FoodId)
                return new[] { HousingSupplyPatchCatalog.WheatId, HousingSupplyPatchCatalog.OnionId,
                    HousingSupplyPatchCatalog.CarrotId, HousingSupplyPatchCatalog.CheeseId,
                    HousingSupplyPatchCatalog.MeatId, HousingSupplyPatchCatalog.UrchinId,
                    HousingSupplyPatchCatalog.FishId, HousingSupplyPatchCatalog.OrangesId };
            if (id == AllHousingId) return HousingSupplyPatchCatalog.Options.Select(x => x.Id).ToList();
            if (id == AllFastId || id == AllInputId)
                return IndustrySupplyPatchCatalog.Options.Where(x => x.Id.StartsWith(
                    id == AllFastId ? "production-fast-" : "industry-input-", StringComparison.Ordinal))
                    .Select(x => x.Id).ToList();
            return new[] { id };
        }

        internal static ExecutablePatchState StateFor(string id, ExecutablePatchInspection inspection)
        {
            bool applied = false;
            foreach (string target in TargetIds(id))
            {
                ExecutablePatchState state = inspection.StateFor(target);
                if (state != ExecutablePatchState.Original && state != ExecutablePatchState.Applied) return state;
                applied |= state == ExecutablePatchState.Applied;
            }
            return applied ? ExecutablePatchState.Applied : ExecutablePatchState.Original;
        }

        internal static string VariantFor(string id, ExecutablePatchInspection inspection)
        {
            return TargetIds(id).All(x => inspection.StateFor(x) == ExecutablePatchState.Applied) ? "enabled" : null;
        }

        internal static bool IsMixed(string id, ExecutablePatchInspection inspection)
        {
            return TargetIds(id).Any(x => inspection.StateFor(x) == ExecutablePatchState.Applied) &&
                TargetIds(id).Any(x => inspection.StateFor(x) == ExecutablePatchState.Original);
        }

        internal static Dictionary<string, string> ExpandTargets(IDictionary<string, string> targets)
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (targets == null) return result;
            // Broad defaults first; explicit child choices take precedence.
            foreach (string group in new[] { AllHousingId, AllFastId, AllInputId, FoodId, WalkerSpeedPatchCatalog.Id })
            {
                string value;
                if (!targets.TryGetValue(group, out value)) continue;
                if (value != "enabled" && value != "original")
                    throw new InvalidDataException("功能组只支持开启或关闭：" + group);
                foreach (string target in TargetIds(group)) result[target] = value;
            }
            foreach (KeyValuePair<string, string> pair in targets)
                if (!IsGroupId(pair.Key)) result[pair.Key] = pair.Value;
            string quantity;
            if (result.TryGetValue(AnnualTradePatchCatalog.QuantityId, out quantity))
            {
                if (quantity == "unlimited")
                {
                    string reset;
                    if (targets.TryGetValue(AnnualTradePatchCatalog.UnlimitedId, out reset) && reset != "enabled")
                        throw new InvalidDataException("年度贸易无限档与关闭无限功能的意图冲突。");
                    result[AnnualTradePatchCatalog.QuantityId] = "original";
                    result[AnnualTradePatchCatalog.UnlimitedId] = "enabled";
                }
                else if (!result.ContainsKey(AnnualTradePatchCatalog.UnlimitedId))
                    result[AnnualTradePatchCatalog.UnlimitedId] = "original";
            }
            return result;
        }
    }
}
