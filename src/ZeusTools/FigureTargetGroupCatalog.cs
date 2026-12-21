using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ZeusTweaker
{
    public sealed class FigureTargetGroupDefinition
    {
        public string Id { get; private set; }
        public string Name { get; private set; }

        internal FigureTargetGroupDefinition(string id, string name)
        {
            Id = id;
            Name = name;
        }

        public override string ToString() { return Name; }
    }

    /// <summary>
    /// Conservative grouping for the statically identified figure rows. These
    /// labels describe selectable records; they never grant write capability.
    /// </summary>
    public static class FigureTargetGroupCatalog
    {
        public const string DefaultSimpleTargetGroupId = "player-main";
        public const string PlayerCombatGroupId = "player-combat";

        private static readonly ReadOnlyCollection<FigureTargetGroupDefinition> groups =
            new ReadOnlyCollection<FigureTargetGroupDefinition>(new List<FigureTargetGroupDefinition>
            {
                new FigureTargetGroupDefinition("player-main", "玩家主力（共用记录）"),
                new FigureTargetGroupDefinition("guards", "守卫"),
                new FigureTargetGroupDefinition("player-warships", "玩家战船"),
                new FigureTargetGroupDefinition("enemy-units", "敌军（族群/兵种）"),
                new FigureTargetGroupDefinition("service-staff", "生产、运输与服务人员"),
                new FigureTargetGroupDefinition("advanced-only", "高级对象（英雄/神祇/怪物/动物等）")
            });

        public static ReadOnlyCollection<FigureTargetGroupDefinition> Groups { get { return groups; } }

        public static string GetGroupId(string rowCategory)
        {
            switch (rowCategory ?? String.Empty)
            {
                case "player-main-shared": return "player-main";
                case "guard": return "guards";
                case "player-warship": return "player-warships";
                case "enemy-unit": return "enemy-units";
                case "production-transport-service": return "service-staff";
                case "city-service-speed-only":
                case "civilian-watercraft": return "service-staff";
                case "generic-scenario-role":
                case "animal": return "advanced-only";
                default: return String.Empty;
            }
        }

        public static string GetDisplayName(string rowCategory)
        {
            string groupId = GetGroupId(rowCategory);
            foreach (FigureTargetGroupDefinition group in groups)
                if (String.Equals(group.Id, groupId, StringComparison.Ordinal)) return group.Name;
            return String.Empty;
        }

        public static bool IsAdvancedOnly(string rowCategory)
        {
            return String.Equals(GetGroupId(rowCategory), "advanced-only", StringComparison.Ordinal);
        }

        public static bool IsSelectableFigureCategory(string rowCategory)
        {
            return !String.IsNullOrEmpty(GetGroupId(rowCategory));
        }

        public static bool IsSimpleTargetGroup(string groupId)
        {
            return !String.Equals(groupId, "advanced-only", StringComparison.Ordinal) &&
                !String.IsNullOrEmpty(groupId);
        }

        public static bool CanUseSimplePreset(string rowCategory, string presetId)
        {
            string groupId = GetGroupId(rowCategory);
            if (String.IsNullOrEmpty(groupId)) return false;
            if (String.Equals(groupId, "advanced-only", StringComparison.Ordinal)) return false;
            if (IsMilitaryMaximumPreset(presetId)) return IsPlayerCombatGroup(groupId);
            if (String.Equals(presetId, "figure-service-speed", StringComparison.Ordinal))
                return String.Equals(groupId, "service-staff", StringComparison.Ordinal);
            if (String.Equals(groupId, "service-staff", StringComparison.Ordinal)) return false;
            return String.Equals(presetId, "figure-high-health", StringComparison.Ordinal) ||
                String.Equals(presetId, "figure-high-attack", StringComparison.Ordinal) ||
                String.Equals(presetId, "figure-high-defense", StringComparison.Ordinal) ||
                String.Equals(presetId, "figure-high-speed", StringComparison.Ordinal) ||
                String.Equals(presetId, "figure-high-missile-rate", StringComparison.Ordinal);
        }

        public static bool IsKnownFigureField(string field)
        {
            switch (field ?? String.Empty)
            {
                case "HitPoints":
                case "Attack":
                case "Armor":
                case "MissileArmor":
                case "MissileAttack":
                case "MissileRange":
                case "MissileRate":
                case "Speed":
                case "Frequency":
                case "DefensiveMorale":
                case "SpecialChance":
                case "SpecialRange": return true;
                default: return false;
            }
        }

        public static bool IsCombatPreset(string presetId)
        {
            return String.Equals(presetId, "figure-high-health", StringComparison.Ordinal) ||
                String.Equals(presetId, "figure-high-attack", StringComparison.Ordinal) ||
                String.Equals(presetId, "figure-high-defense", StringComparison.Ordinal) ||
                String.Equals(presetId, "figure-high-speed", StringComparison.Ordinal) ||
                String.Equals(presetId, "figure-high-missile-rate", StringComparison.Ordinal) ||
                String.Equals(presetId, "figure-service-speed", StringComparison.Ordinal) ||
                IsMilitaryMaximumPreset(presetId);
        }

        public static bool IsMilitaryMaximumPreset(string presetId)
        {
            return String.Equals(presetId, "military-max-health", StringComparison.Ordinal) ||
                String.Equals(presetId, "military-max-attack", StringComparison.Ordinal) ||
                String.Equals(presetId, "military-max-defense", StringComparison.Ordinal) ||
                String.Equals(presetId, "military-max-speed", StringComparison.Ordinal) ||
                String.Equals(presetId, "military-max-missile-range-32", StringComparison.Ordinal) ||
                String.Equals(presetId, "military-max-missile-rate-50", StringComparison.Ordinal);
        }

        public static bool IsPlayerCombatGroup(string groupId)
        {
            return String.Equals(groupId, "player-main", StringComparison.Ordinal) ||
                String.Equals(groupId, "guards", StringComparison.Ordinal) ||
                String.Equals(groupId, "player-warships", StringComparison.Ordinal);
        }
    }
}
