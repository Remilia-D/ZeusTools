using System;
using System.Collections.Generic;

namespace ZeusTweaker
{
    // Shared plan routing for the public logistics controls and their hidden
    // in-flight compatibility component. Stable IDs also serve profile imports.
    internal static class LogisticsFeatureRules
    {
        internal static bool IsCandidateId(string id)
        {
            return RetiredMarketPatchCatalog.IsCandidateId(id) || StorageLogisticsPatchCatalog.IsCandidateId(id) ||
                TradeLogisticsPatchCatalog.IsCandidateId(id) ||
                SanctuaryPrayerPatchCatalog.IsCandidateId(id);
        }

        internal static void CompleteTargets(IDictionary<string, string> targets,
            ExecutablePatchInspection inspection)
        {
            RetiredMarketPatchCatalog.CompleteTargets(targets, inspection);
        }
    }
}
