using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    internal static class GameplayRulePatchCatalog
    {
        internal const string TradePortCountId = "trade-port-count";
        internal const string HeroHallRequirementsId = "hero-hall-requirements";

        internal static bool IsCandidateId(string id)
        {
            return id == TradePortCountId || id == HeroHallRequirementsId ||
                ConvenienceRulePatchCatalog.IsCandidateId(id) || SacrificeCompetitionPatchCatalog.IsCandidateId(id) ||
                BatchBComponentRules.IsCandidateId(id) || WorldRulePatchCatalog.IsCandidateId(id) ||
                ResourceRequestPatchCatalog.IsCandidateId(id) || PlaguePreventionPatchCatalog.IsCandidateId(id) || WalkerSpeedPatchCatalog.IsCandidateId(id) ||
                EnemyInvasionPatchCatalog.IsCandidateId(id) || AutomaticDefensePatchCatalog.IsCandidateId(id);
        }

        internal static IEnumerable<ExecutablePatchDefinition> CreateDefinitions(GameVersionFamily family)
        {
            if (family != GameVersionFamily.EngGog && family != GameVersionFamily.ChineseCompact)
                throw new ArgumentException("此版本未登记贸易港和英雄府邸修改。");
            return new[]
            {
                CreateToggle(TradePortCountId, "解除贸易港上限", 0x994BB,
                    new byte[] { 0x7C, 0x16 }, new byte[] { 0xEB, 0x16 }),
                CreateToggle(HeroHallRequirementsId, "无视英雄府邸要求", 0xFBB0D,
                    new byte[] { 0x88, 0x5E, 0x12 }, new byte[] { 0x90, 0x90, 0x90 })
            }.Concat(ConvenienceRulePatchCatalog.CreateDefinitions(family))
                .Concat(SacrificeCompetitionPatchCatalog.CreateDefinitions(family))
                .Concat(HousingSupplyPatchCatalog.CreateDefinitions(family))
                .Concat(IndustrySupplyPatchCatalog.CreateDefinitions(family))
                .Concat(WorldRulePatchCatalog.CreateDefinitions(family))
                .Concat(ResourceRequestPatchCatalog.CreateDefinitions(family))
                .Concat(PlaguePreventionPatchCatalog.CreateDefinitions(family))
                .Concat(WalkerSpeedPatchCatalog.CreateDefinitions(family))
                .Concat(EnemyInvasionPatchCatalog.CreateDefinitions(family))
                .Concat(AutomaticDefensePatchCatalog.CreateDefinitions(family));
        }

        private static ExecutablePatchDefinition CreateToggle(string id, string name, int offset,
            byte[] original, byte[] enabled)
        {
            return ExecutablePatchDefinition.CreateVariantComposite(id, name, false, "enabled",
                ExecutablePatchVariant.Create("original", "原版",
                    ExecutablePatchRange.Create(offset, original, original)),
                ExecutablePatchVariant.Create("enabled", "已开启",
                    ExecutablePatchRange.Create(offset, original, enabled)));
        }
    }
}
