using System;
using System.Linq;
using System.Collections.Generic;

namespace ZeusTweaker
{
    internal static class RetiredMarketPatchCatalog
    {
        internal const string StockId = "market-stall-stock", CargoId = "market-assistant-load-compatibility";
        internal const string ChariotId = "market-chariot-purchase-repair", RepairVariant = "repair", StandaloneVariant = "chariot";
        internal const string RecoveryNotice = "旧版市场补丁按已登记字节清理；旧档位不自动转换为新四档。";
        internal static readonly string[] Ids = { StockId, ChariotId, CargoId };
        internal static bool IsCandidateId(string id) { return Ids.Contains(id); }
        internal static bool HasApplied(ExecutablePatchInspection inspection)
        { return Ids.Any(id => inspection.StateFor(id) == ExecutablePatchState.Applied); }

        internal static bool HasLegacy(ExecutablePatchInspection inspection)
        { return Ids.Any(id=>inspection.StateFor(id)==ExecutablePatchState.Applied && !MarketStockGeneration3.IsCurrent(inspection.VariantFor(id))); }

        internal static void NormalizeTargets(IDictionary<string, string> targets)
        {
            foreach (string id in targets.Keys.Where(IsCandidateId).ToArray())
            {
                string target = targets[id];
                if (id != ChariotId && MarketStockGeneration3.IsCurrent(target)) continue;
                bool alias = new[] { "original", "enabled", "disabled", "true", "false" }.Contains(target);
                bool tier = id == StockId ? new[] { "repair", "2", "3", "4" }.Contains(target) :
                    id == CargoId && new[] { "1", "2", "3", "chariot" }.Contains(target);
                if (!alias && !tier) throw new ArgumentException("旧市场方案含未知档位：" + id + "=" + target);
                targets[id] = "original";
            }
        }
        internal static void CompleteTargets(IDictionary<string, string> targets, ExecutablePatchInspection inspection)
        {
            bool requested = targets.Keys.Any(IsCandidateId);
            NormalizeTargets(targets);
            string stock;
            bool explicitStock=targets.TryGetValue(StockId,out stock);
            string active=inspection.StateFor(StockId)==ExecutablePatchState.Applied?inspection.VariantFor(StockId):"original";
            if(!explicitStock && !requested && MarketStockGeneration3.IsCurrent(active))return;
            if(explicitStock && MarketStockGeneration3.IsCurrent(stock)) {
                string suppliedCore;
                if(targets.TryGetValue(CargoId,out suppliedCore) && MarketStockGeneration3.IsCurrent(suppliedCore) && suppliedCore!=stock)
                    throw new ArgumentException("市场备货档位与采购记录档位不一致。");
                targets[CargoId]=stock;targets[ChariotId]="original";return;
            }
            if(!explicitStock && requested && MarketStockGeneration3.IsCurrent(active)) {
                string core;
                if(targets.TryGetValue(CargoId,out core) && core==active){targets[StockId]=active;targets[ChariotId]="original";return;}
            }
            if(requested || HasApplied(inspection))foreach(string id in Ids)targets[id]="original";
        }
    }
}
