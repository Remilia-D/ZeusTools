using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ZeusTweaker
{
    internal sealed class UnifiedPendingPlan
    {
        internal bool CanApply { get; set; }
        internal string Description { get; set; }
        internal ReadOnlyCollection<string> Changes { get; set; }
        internal ReadOnlyCollection<string> Warnings { get; set; }
        internal ReadOnlyCollection<string> Conflicts { get; set; }
        internal ReadOnlyCollection<string> ChangedFiles { get; set; }
        internal int SettingCount { get; set; }
        internal long Revision { get; set; }
        internal UnifiedPendingChanges Owner;
        internal UnifiedInstallPlan Installation;
        internal ModelEditBatchService ModelService;
        internal ModelEditBatchPlan ModelPlan;
        internal string ExecutableFingerprint;
        internal bool Consumed;
        internal bool Verified;
        internal byte[] ExecutableOutput;
        internal readonly List<GameFileChangeSnapshot> FileChanges = new List<GameFileChangeSnapshot>();
    }

    internal sealed class UnifiedPendingProfileRow
    {
        internal string Key { get; set; }
        internal string DisplayName { get; set; }
        internal string CurrentValue { get; set; }
        internal string ExistingTarget { get; set; }
        internal string ProfileTarget { get; set; }
        internal bool IsConflict { get; set; }
    }

    internal sealed class UnifiedPendingProfile
    {
        internal string Name { get; set; }
        internal ReadOnlyCollection<UnifiedPendingProfileRow> Rows { get; set; }
        internal ReadOnlyCollection<string> Issues { get; set; }
        internal bool CanStage { get { return Issues.Count == 0; } }
        internal long Revision;
        internal UnifiedPendingChanges Owner;
        internal readonly Dictionary<string, int> ModelTargets = new Dictionary<string, int>(StringComparer.Ordinal);
        internal readonly HashSet<string> ExplicitModelKeys = new HashSet<string>(StringComparer.Ordinal);
        internal readonly Dictionary<string, string> ExecutableTargets = new Dictionary<string, string>(StringComparer.Ordinal);
    }
}
