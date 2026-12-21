using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    internal static class RoamingDistancePatchCatalog
    {
        internal const string CityServiceId = "city-service-roam-distance";
        internal const string MarketDeliveryId = "market-delivery-roam-distance";

        internal static bool IsCandidateId(string id)
        {
            return id == CityServiceId || id == MarketDeliveryId;
        }

        internal static IEnumerable<ExecutablePatchDefinition> CreateDefinitions(GameVersionFamily family)
        {
            if (family != GameVersionFamily.EngGog && family != GameVersionFamily.ChineseCompact)
                throw new ArgumentException("此版本未登记巡游路程修改。", "family");

            // Each registered updater writes a word to Figure+0x42. Only its imm16
            // changes; return conditions, movement, service delivery and directed tasks stay intact.
            return new[]
            {
                CreateFeature(CityServiceId, "城市服务巡游路程",
                    new RoamLimitSite(0xAF590, 3072), // Tax collector (7)
                    new RoamLimitSite(0xAF96D, 3840), // Maintenance man (8)
                    new RoamLimitSite(0xB43B0, 3072), // Culture services (16/17/18/72/73/74/75)
                    new RoamLimitSite(0xB78C7, 2304), // Physician (32)
                    new RoamLimitSite(0xC0BE7, 2304), // Water carrier (60)
                    new RoamLimitSite(0xC0D2F, 3840)), // Watchman (61)
                CreateFeature(MarketDeliveryId, "市场配送巡游路程",
                    new RoamLimitSite(0xB6747, 3840)) // Peddler (26), excludes buyers and deliverymen
            };
        }

        private static ExecutablePatchDefinition CreateFeature(string id, string name, params RoamLimitSite[] sites)
        {
            return ExecutablePatchDefinition.CreateVariantComposite(id, name, false, "2",
                CreateVariant("original", "原版", 1, sites),
                CreateVariant("2", "2 倍", 2, sites),
                CreateVariant("3", "3 倍", 3, sites));
        }

        private static ExecutablePatchVariant CreateVariant(string id, string label, int multiplier,
            IEnumerable<RoamLimitSite> sites)
        {
            return ExecutablePatchVariant.Create(id, label, sites.Select(site =>
                ExecutablePatchRange.Create(site.FileOffset, BitConverter.GetBytes(site.OriginalLimit),
                    BitConverter.GetBytes(checked((ushort)(site.OriginalLimit * multiplier))))).ToArray());
        }

        private sealed class RoamLimitSite
        {
            internal readonly int FileOffset;
            internal readonly ushort OriginalLimit;

            internal RoamLimitSite(int fileOffset, ushort originalLimit)
            {
                FileOffset = fileOffset;
                OriginalLimit = originalLimit;
            }
        }
    }
}
