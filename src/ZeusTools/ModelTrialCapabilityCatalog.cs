using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ZeusTweaker
{
    /// <summary>
    /// A schema-backed editing candidate. Its presence permits Int32 input for a
    /// mapped field, but carries no claim that the value has been tested in game.
    /// </summary>
    public sealed class ModelTrialCapability
    {
        internal ModelFieldSchemaEntry Entry { get; private set; }
        public string CapabilityId { get; private set; }
        public string StableAddress { get; private set; }
        public bool TrialAvailable { get { return true; } }
        public string CandidateInputConstraint { get; private set; }
        public int MinimumValue { get; private set; }
        public int MaximumValue { get; private set; }
        public int BaselineValue { get; private set; }

        internal ModelTrialCapability(ModelFieldSchemaEntry entry, string existingCapabilityId, SHA256 sha)
        {
            if (entry == null) throw new ArgumentNullException("entry");
            if (!entry.IsKnownField || !entry.IsCapabilityEligible)
                throw new InvalidDataException("只有静态结构中已映射且明确可编辑的字段才能生成试用能力：" + entry.StableAddress);
            int baseline;
            if (!Int32.TryParse(entry.BaselineText, NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out baseline))
                throw new InvalidDataException("可编辑字段的静态基准值不是 Int32：" + entry.StableAddress);

            Entry = entry;
            StableAddress = entry.StableAddress;
            CapabilityId = String.IsNullOrEmpty(existingCapabilityId)
                ? "model-trial-" + StableAddressHash(StableAddress, sha)
                : existingCapabilityId;
            CandidateInputConstraint = ModelTrialCapabilityCatalog.SignedIntegerConstraint;
            MinimumValue = Int32.MinValue;
            MaximumValue = Int32.MaxValue;
            BaselineValue = baseline;
        }

        private static string StableAddressHash(string value, SHA256 sha)
        {
            byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(value));
            const string digits = "0123456789abcdef";
            char[] result = new char[bytes.Length * 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                result[i * 2] = digits[bytes[i] >> 4];
                result[i * 2 + 1] = digits[bytes[i] & 15];
            }
            return new string(result);
        }

    }

    /// <summary>
    /// Stable trial candidates generated only from the checked-in Model schema.
    /// The separate catalog keeps trial availability distinct from gameplay evidence.
    /// </summary>
    public sealed class ModelTrialCapabilityCatalog
    {
        public const string SignedIntegerConstraint = "Int32 有符号整数（格式约束；不代表游戏稳定范围）";

        public ReadOnlyCollection<ModelTrialCapability> Capabilities { get; private set; }
        public int TrialAvailableCount { get { return Capabilities.Count; } }
        private readonly Dictionary<string, ModelTrialCapability> byAddress;
        private readonly Dictionary<string, ModelTrialCapability> byCapabilityId;

        internal ModelTrialCapabilityCatalog(ModelFieldSchema schema, ModelCapabilityCatalog evidenceCatalog)
        {
            if (schema == null) throw new ArgumentNullException("schema");
            if (evidenceCatalog == null) throw new ArgumentNullException("evidenceCatalog");

            List<ModelTrialCapability> candidates = new List<ModelTrialCapability>();
            byAddress = new Dictionary<string, ModelTrialCapability>(StringComparer.OrdinalIgnoreCase);
            byCapabilityId = new Dictionary<string, ModelTrialCapability>(StringComparer.Ordinal);
            // One owner-scoped hash instance; ComputeHash resets it for each address.
            using (SHA256 sha = SHA256.Create())
            {
                foreach (ModelFieldSchemaEntry entry in schema.Entries)
                {
                    if (!entry.IsKnownField || !entry.IsCapabilityEligible) continue;
                    string existingId = null;
                    ModelValidationCapability evidenceCapability = evidenceCatalog.FindByStableAddress(entry.StableAddress);
                    if (evidenceCapability != null) existingId = evidenceCapability.Id;

                    ModelTrialCapability candidate = new ModelTrialCapability(entry, existingId, sha);
                    if (byAddress.ContainsKey(candidate.StableAddress) || byCapabilityId.ContainsKey(candidate.CapabilityId))
                        throw new InvalidDataException("静态结构生成了重复 Model 试用能力：" + candidate.StableAddress);
                    candidates.Add(candidate);
                    byAddress.Add(candidate.StableAddress, candidate);
                    byCapabilityId.Add(candidate.CapabilityId, candidate);
                }
            }
            if (candidates.Count == 0) throw new InvalidDataException("Model 静态结构没有明确可编辑的试用字段。");
            Capabilities = new ReadOnlyCollection<ModelTrialCapability>(candidates);
        }

        public ModelTrialCapability FindByStableAddress(string stableAddress)
        {
            ModelTrialCapability result;
            if (String.IsNullOrEmpty(stableAddress) || !byAddress.TryGetValue(stableAddress, out result))
                throw new KeyNotFoundException("Model 试用能力目录中没有字段地址：" + stableAddress);
            return result;
        }

        public bool TryFindByStableAddress(string stableAddress, out ModelTrialCapability capability)
        {
            return byAddress.TryGetValue(stableAddress ?? String.Empty, out capability);
        }

        public ModelTrialCapability FindByCapabilityId(string capabilityId)
        {
            ModelTrialCapability result;
            if (String.IsNullOrEmpty(capabilityId) || !byCapabilityId.TryGetValue(capabilityId, out result))
                throw new KeyNotFoundException("Model 试用能力目录中没有字段 ID：" + capabilityId);
            return result;
        }

        internal IEnumerable<ModelTrialCapability> ForFile(string relativePath)
        {
            return Capabilities.Where(item => String.Equals(item.Entry.ModelRelativePath, relativePath,
                StringComparison.OrdinalIgnoreCase));
        }
    }
}
