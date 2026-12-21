using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ZeusTweaker
{
    public sealed class UnifiedTargetState
    {
        public bool Chinese { get; set; }
        public string Resolution { get; set; }
        public bool Animation { get; set; }
        public bool DDraw { get; set; }
        public bool Uncapped { get; set; }
        public bool EntityCapacity { get; set; }
        public int CapacityRevision { get; set; }
        public int EffectiveCapacityRevision { get { return !EntityCapacity ? 0 : CapacityRevision == 0 ? 1 : CapacityRevision; } }
        public bool CustomAdventure { get; set; }
        public bool AnimationFreeze { get; set; }
        public bool KeyboardRemapping { get; set; }
        public bool CityExport { get; set; }
        internal UnifiedTargetState Copy() { return (UnifiedTargetState)MemberwiseClone(); }
    }

    public sealed class UnifiedInstallInspection
    {
        public bool QolNeedsUpgrade { get; internal set; }
        public bool Supported { get; internal set; }
        public string Message { get; internal set; }
        public UnifiedTargetState State { get; internal set; }
        public bool HasInitialBackup { get; internal set; }
        public bool NeedsRecovery { get; internal set; }
        public bool CustomAdventureConfigured { get; internal set; }
        public bool AnimationFreezeConfigured { get; internal set; }
        public bool LegacyFps60 { get; internal set; }
        public bool DDrawKnown { get; internal set; }
        public ReadOnlyCollection<string> Warnings { get; internal set; }
    }

    public sealed class UnifiedInstallPlan
    {
        public bool CanApply { get; internal set; }
        public string Description { get; internal set; }
        public ReadOnlyCollection<string> Warnings { get; internal set; }
        public ReadOnlyCollection<string> Conflicts { get; internal set; }
        public ReadOnlyCollection<string> Changes { get; internal set; }
        internal string Root;
        internal string Operation;
        internal UnifiedTargetState Target;
        internal readonly Dictionary<string, UnifiedFileTransition> Files = new Dictionary<string, UnifiedFileTransition>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, UnifiedCapturedFile> Captured = new Dictionary<string, UnifiedCapturedFile>(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, object> NextState;
        internal bool CaptureInitial;
        internal bool StateChanged;
        internal byte[] ConfigBackup;
        internal readonly List<string> Errors = new List<string>();
    }

    public sealed class UnifiedOperationResult
    {
        public bool Succeeded { get; internal set; }
        public string Message { get; internal set; }
    }

    internal sealed class UnifiedCapturedFile
    {
        internal string Hash;
        internal bool ReadOnly;
        internal int Length;
    }

    internal sealed class UnifiedFileTransition
    {
        internal string Path;
        internal byte[] Before;
        internal byte[] After;
        internal bool BeforeReadOnly;
        internal bool AfterReadOnly;
        internal string Category;
        // Planning already knows this digest; commit still performs its own fresh checks.
        internal string AfterHash;
    }
}
