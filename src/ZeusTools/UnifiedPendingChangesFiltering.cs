using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    internal sealed partial class UnifiedPendingChanges
    {
        // Only observed, supported values qualify. Unknown state is never treated as off.
        // Aggregate controls remain discoverable when at least one member is off.
        internal bool IsFeatureDisabled(string key)
        {
            if (String.IsNullOrEmpty(key)) return false;
            lock (gate)
            {
                string field = InstallationKey(key);
                if (field != null)
                {
                    if (observedInstallation == null || (field == "DDraw" && !ddrawKnown)) return false;
                    object actual = InstallationValue(observedInstallation, field);
                    return actual is bool ? !(bool)actual : actual is int ? (int)actual == 0 : actual == null;
                }
                ExecutableFeatureUiDefinition exe = ExecutableFeatureUiPresentation.Find(key);
                if (exe != null)
                    return FeatureTargetKeys(exe).Any(id => observedExecutable.ContainsKey(id) && observedExecutable[id] == "original");
                if (model == null) return false;
                if (key.StartsWith("custom:", StringComparison.Ordinal))
                {
                    var observed = model.ObservedValues;
                    return model.Capabilities.Any(item => item.Section == key.Substring(7) &&
                        observed.ContainsKey(item.Id) && observed[item.Id] == item.BaselineValue);
                }
                if (quick == null) return false;
                if (key == "model:" + GameplayModelPresetCatalog.EliteGroup)
                {
                    var elite = ReadEliteStates();
                    return elite.All(item => item.Available) && !elite.Any(item => item.Enabled);
                }
                var ids = new HashSet<string>(ModelDefinitionsForKey(key), StringComparer.Ordinal);
                if (cachedActualModelStates == null) cachedActualModelStates = Quick.ReadCachedStates(false);
                return cachedActualModelStates.Any(item => ids.Contains(item.Definition.Id) && item.Available && !item.Enabled);
            }
        }
    }
}
