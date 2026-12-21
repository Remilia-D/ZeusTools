using System;

namespace ZeusTweaker
{
    public enum PlayerFeatureState
    {
        Enabled, Disabled, Value, Partial, Unknown, Unsupported
    }

    /// <summary>A read-only observation of applied game files, never a pending target.</summary>
    public sealed class PlayerFeatureStatus
    {
        public string StableKey { get; private set; }
        public string DisplayName { get; private set; }
        public string Group { get; private set; }
        public string ParentKey { get; private set; }
        public string StateText { get; private set; }
        public PlayerFeatureState State { get; private set; }
        public bool IsEnabled { get; private set; }

        internal PlayerFeatureStatus(FeatureNavigationEntry entry, PlayerFeatureState state, string text, bool? enabled = null)
        {
            StableKey = entry.StableKey; DisplayName = entry.DisplayName;
            Group = entry.Kind == "Localization" ? "汉化与修复" : entry.Kind == "Custom" ? "自定义编辑" : "修改与扩展";
            ParentKey = entry.ParentKey; State = state; StateText = text ?? String.Empty;
            IsEnabled = enabled ?? (state == PlayerFeatureState.Enabled || state == PlayerFeatureState.Value || state == PlayerFeatureState.Partial);
        }
    }
}
