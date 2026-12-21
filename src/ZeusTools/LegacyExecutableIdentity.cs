using System;
using System.Collections.Generic;
using System.Linq;
namespace ZeusTweaker
{
    internal static class LegacyExecutableIdentity
    {
        internal static GameVersionIdentity TryInspect(byte[] bytes, GameVersionIdentityCatalog identities)
        {
            if (bytes == null || bytes.Length != 2527232) return null;
            List<ExecutablePatchDefinition> definitions = new List<ExecutablePatchDefinition>();
            definitions.Add(ExecutablePatchDefinition.Create("sanctuary-count", "旧圣所身份", 0xE5F60,
                PeSectionService.Hex("56 57 33 FF BE D8 5D EF 00"), PeSectionService.Hex("31 C0 C3 90 90 90 90 90 90"), false));
            definitions.AddRange(LegacyProductionIdentityCatalog.CreateDefinitions());
            definitions.AddRange(LegacyStorehouseIdentityCatalog.CreateDefinitions());
            definitions.Add(LegacyGranaryIdentityCatalog.CreateEngDefinition());
            byte[] normalized = (byte[])bytes.Clone();
            bool changed = false;
            foreach (ExecutablePatchDefinition definition in definitions)
            {
                if (definition.Ranges.Any(range => range.FileOffset < 0 || range.FileOffset > bytes.Length - range.Length)) return null;
                bool original = definition.Ranges.All(range => Matches(bytes, range, range.OriginalBytes));
                if (!original && !definition.Variants.Any(variant => variant.Ranges.All(range => Matches(bytes, range, range.PatchedBytes)))) return null;
                changed |= !original;
                foreach (ExecutablePatchRange range in definition.Ranges)
                    Buffer.BlockCopy(range.OriginalBytes, 0, normalized, range.FileOffset, range.Length);
            }
            if (!changed) return null;
            GameVersionIdentity baseline = identities.Find(ModelEditService.Sha256(normalized));
            if (baseline == null || baseline.Family != GameVersionFamily.EngGog) return null;
            return new GameVersionIdentity(ModelEditService.Sha256(bytes), bytes.Length, baseline.Family,
                baseline.Edition + "（已登记旧修改器组合）", baseline.Language, baseline.Resolution,
                baseline.AnimationFrameFix, true, true, "已登记旧组合的 Model 兼容；字段能力与 CAS 仍分别核验",
                "已登记旧代码洞组合；EXE 修改须迁移，Model 可独立使用", baseline.ManifestKey,
                "legacy_tweaker_normalized", identities.ManifestSourceSha256, identities.BuildVerificationSha256, baseline.Sha256);
        }
        private static bool Matches(byte[] bytes, ExecutablePatchRange range, byte[] expected)
        {
            for (int i = 0; i < expected.Length; i++) if (bytes[range.FileOffset + i] != expected[i]) return false;
            return true;
        }
    }
}
