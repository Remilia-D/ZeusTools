using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ZeusTweaker
{
    internal sealed class ResolutionExecutableCandidateCatalog
    {
        private const string CandidateManifestSha256 =
            "9512be5facc124dda9135be8e98bf6b2df4df508e81c50a3470c50c567b589c1";
        private sealed class ByteRange
        {
            internal int Offset;
            internal byte[] Before;
            internal byte[] After;
        }

        private sealed class Candidate
        {
            internal string Mode;
            internal string Sha256;
            internal List<ByteRange> Ranges;
        }

        internal static readonly IList<string> FixedModes = new List<string>
        {
            "1024x768", "1280x720", "1280x800", "1600x900",
            "1920x1080", "1920x1200", "2560x1440", "2560x1600"
        }.AsReadOnly();

        private readonly string baselineSha256;
        private readonly Dictionary<string, Candidate> candidates;
        private readonly List<Tuple<int, int>> reservedCodeRegions;

        private ResolutionExecutableCandidateCatalog(string baselineSha256, Dictionary<string, Candidate> candidates,
            List<Tuple<int, int>> reservedCodeRegions)
        {
            this.baselineSha256 = baselineSha256;
            this.candidates = candidates;
            this.reservedCodeRegions = reservedCodeRegions;
        }

        internal static ResolutionExecutableCandidateCatalog Load(string manifestPath)
        {
            if (String.IsNullOrWhiteSpace(manifestPath)) throw new ArgumentException("缺少分辨率候选清单路径。");
            byte[] manifestBytes = File.ReadAllBytes(manifestPath);
            if (!String.Equals(ModelEditService.Sha256(manifestBytes), CandidateManifestSha256,
                StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("分辨率候选清单指纹不符；不能加载外部修改的补丁数据。");
            Dictionary<string, object> root = AsObject(new JavaScriptSerializer().DeserializeObject(
                Encoding.UTF8.GetString(manifestBytes)), "root");
            string baseline = AsString(root, "baseline_sha256");
            if (!String.Equals(baseline, ExecutablePatchCatalog.EngGogBaselineSha256,
                StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("分辨率候选清单绑定的 EXE 基准不符。");
            List<Tuple<int, int>> reserved = new List<Tuple<int, int>>();
            foreach (object value in AsArray(root, "reserved_code_regions"))
            {
                Dictionary<string, object> item = AsObject(value, "reserved code region");
                int offset = Convert.ToInt32(item["offset"], CultureInfo.InvariantCulture);
                int length = Convert.ToInt32(item["length"], CultureInfo.InvariantCulture);
                if (offset < 0 || length <= 0 || offset > Int32.MaxValue - length)
                    throw new InvalidDataException("分辨率预留代码区无效。");
                reserved.Add(Tuple.Create(offset, offset + length));
            }
            if (reserved.Count != 4) throw new InvalidDataException("分辨率预留代码区数不符。");
            object[] modes = AsArray(root, "modes");
            if (modes.Length != FixedModes.Count) throw new InvalidDataException("分辨率候选档位数不符。");
            Dictionary<string, Candidate> candidates = new Dictionary<string, Candidate>(StringComparer.Ordinal);
            foreach (object value in modes)
            {
                Dictionary<string, object> item = AsObject(value, "mode");
                string mode = AsString(item, "mode");
                if (!FixedModes.Contains(mode) || candidates.ContainsKey(mode))
                    throw new InvalidDataException("未知或重复的分辨率档位：" + mode);
                string fingerprint = AsString(item, "candidate_sha256");
                if (!IsHex(fingerprint, 64)) throw new InvalidDataException("分辨率候选指纹无效：" + mode);
                List<ByteRange> ranges = new List<ByteRange>();
                int end = -1;
                foreach (object part in AsArray(item, "ranges"))
                {
                    Dictionary<string, object> range = AsObject(part, "range");
                    int offset = Convert.ToInt32(range["offset"], CultureInfo.InvariantCulture);
                    string beforeHex = AsString(range, "before");
                    string afterHex = AsString(range, "after");
                    if (offset < end || offset < 0 || beforeHex.Length == 0 ||
                        beforeHex.Length != afterHex.Length || (beforeHex.Length & 1) != 0 ||
                        !IsHex(beforeHex, beforeHex.Length) || !IsHex(afterHex, afterHex.Length))
                        throw new InvalidDataException("分辨率候选区间无效：" + mode);
                    byte[] before = ParseHex(beforeHex);
                    byte[] after = ParseHex(afterHex);
                    end = checked(offset + before.Length);
                    ranges.Add(new ByteRange { Offset = offset, Before = before, After = after });
                }
                if (ranges.Count == 0) throw new InvalidDataException("分辨率候选没有差分：" + mode);
                candidates.Add(mode, new Candidate { Mode = mode, Sha256 = fingerprint, Ranges = ranges });
            }
            return new ResolutionExecutableCandidateCatalog(baseline, candidates, reserved);
        }

        internal string IdentifyCurrentMode(byte[] current, ExecutablePatchCatalog otherPatches)
        {
            current = ExecutableCompatibilityLayers.StripAll(current).BaseBytes;
            byte[] normalized;
            NormalizeOtherPatches(current, otherPatches, out normalized);
            return IdentifyNormalized(normalized);
        }

        internal byte[] CreateFromCurrent(byte[] current, string mode, ExecutablePatchCatalog otherPatches)
        {
            if (ExecutableCompatibilityLayers.HasAnyAttachedLayer(current))
                return ExecutableCompatibilityLayers.TransformBasePreservingAttachedLayers(current,
                    delegate(byte[] layerFree) { return CreateFromCurrent(layerFree, mode, otherPatches); });
            if (mode != "original" && !candidates.ContainsKey(mode))
                throw new ArgumentException("不支持的固定分辨率：" + mode, "mode");
            byte[] normalized;
            List<ExecutablePatchVariant> enabled = NormalizeOtherPatches(current, otherPatches, out normalized);
            string currentMode = IdentifyNormalized(normalized);
            byte[] baseline = (byte[])normalized.Clone();
            if (currentMode != "original")
            {
                foreach (ByteRange range in candidates[currentMode].Ranges)
                    Buffer.BlockCopy(range.Before, 0, baseline, range.Offset, range.Before.Length);
            }
            byte[] result = mode == "original" ? baseline : CreateCandidate(baseline, mode);
            foreach (ExecutablePatchVariant variant in enabled)
                foreach (ExecutablePatchRange range in variant.Ranges)
                    Buffer.BlockCopy(range.PatchedBytes, 0, result, range.FileOffset, range.PatchedBytes.Length);
            return result;
        }

        private string IdentifyNormalized(byte[] normalized)
        {
            string fingerprint = ModelEditService.Sha256(normalized);
            if (String.Equals(fingerprint, baselineSha256, StringComparison.OrdinalIgnoreCase))
                return "original";
            foreach (Candidate candidate in candidates.Values)
                if (String.Equals(fingerprint, candidate.Sha256, StringComparison.OrdinalIgnoreCase))
                    return candidate.Mode;
            throw new InvalidDataException("EXE 不是 ENG GOG 基准或已登记的分辨率候选组合。");
        }

        private List<ExecutablePatchVariant> NormalizeOtherPatches(byte[] current,
            ExecutablePatchCatalog otherPatches, out byte[] normalized)
        {
            if (current == null || otherPatches == null ||
                !String.Equals(otherPatches.BaselineExecutableSha256, baselineSha256,
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("缺少同一 ENG GOG 基准的 EXE 补丁目录。");
            foreach (ExecutablePatchDefinition definition in otherPatches.Definitions)
                foreach (ExecutablePatchRange range in definition.Ranges)
                {
                    int start = range.FileOffset;
                    int end = checked(start + range.OriginalBytes.Length);
                    if (start < 0 || end > current.Length)
                        throw new InvalidDataException("独立 EXE 补丁区间超出文件。");
                    if (reservedCodeRegions.Any(region => start < region.Item2 && region.Item1 < end) ||
                        candidates.Values.Any(candidate => candidate.Ranges.Any(item =>
                            start < item.Offset + item.Before.Length && item.Offset < end)))
                        throw new InvalidDataException("分辨率与其它 EXE 功能占用区间冲突：" + definition.Id);
                }
            normalized = (byte[])current.Clone();
            List<ExecutablePatchVariant> enabled = new List<ExecutablePatchVariant>();
            foreach (ExecutablePatchDefinition definition in otherPatches.Definitions)
            {
                if (MatchesOriginal(normalized, definition.Ranges)) continue;
                ExecutablePatchVariant selected = null;
                foreach (ExecutablePatchVariant variant in definition.Variants)
                {
                    if (MatchesVariant(normalized, variant.Ranges))
                    {
                        selected = variant;
                        break;
                    }
                }
                if (selected == null)
                    throw new InvalidDataException("独立 EXE 功能部分应用或冲突：" + definition.Id);
                enabled.Add(selected);
                foreach (ExecutablePatchRange range in definition.Ranges)
                    Buffer.BlockCopy(range.OriginalBytes, 0, normalized,
                        range.FileOffset, range.OriginalBytes.Length);
            }
            return enabled;
        }

        private static bool MatchesOriginal(byte[] current, IList<ExecutablePatchRange> ranges)
        {
            foreach (ExecutablePatchRange range in ranges)
                for (int i = 0; i < range.OriginalBytes.Length; i++)
                    if (current[range.FileOffset + i] != range.OriginalBytes[i]) return false;
            return true;
        }

        private static bool MatchesVariant(byte[] current, IList<ExecutablePatchRange> ranges)
        {
            foreach (ExecutablePatchRange range in ranges)
                for (int i = 0; i < range.PatchedBytes.Length; i++)
                    if (current[range.FileOffset + i] != range.PatchedBytes[i]) return false;
            return true;
        }

        internal byte[] CreateCandidate(byte[] baselineExecutable, string mode)
        {
            Candidate candidate;
            if (!candidates.TryGetValue(mode, out candidate))
                throw new ArgumentException("不支持的固定分辨率：" + mode, "mode");
            if (baselineExecutable == null || !String.Equals(
                ModelEditService.Sha256(baselineExecutable), baselineSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("分辨率候选仅适用于登记的 ENG GOG 原版 EXE。禁止套用未知版本。");
            byte[] output = (byte[])baselineExecutable.Clone();
            foreach (ByteRange range in candidate.Ranges)
            {
                if (range.Offset > output.Length - range.Before.Length)
                    throw new InvalidDataException("分辨率候选区间超出 EXE：" + mode);
                for (int i = 0; i < range.Before.Length; i++)
                    if (output[range.Offset + i] != range.Before[i])
                        throw new InvalidDataException("分辨率候选原字节不匹配：" + mode);
                Buffer.BlockCopy(range.After, 0, output, range.Offset, range.After.Length);
            }
            if (!String.Equals(ModelEditService.Sha256(output), candidate.Sha256,
                StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("分辨率候选输出指纹不匹配：" + mode);
            return output;
        }

        private static Dictionary<string, object> AsObject(object value, string name)
        {
            Dictionary<string, object> result = value as Dictionary<string, object>;
            if (result == null) throw new InvalidDataException("分辨率清单对象无效：" + name);
            return result;
        }

        private static object[] AsArray(Dictionary<string, object> parent, string name)
        {
            object value;
            if (!parent.TryGetValue(name, out value) || !(value is object[]))
                throw new InvalidDataException("分辨率清单数组无效：" + name);
            return (object[])value;
        }

        private static string AsString(Dictionary<string, object> parent, string name)
        {
            object value;
            string result = parent.TryGetValue(name, out value) ? value as string : null;
            if (String.IsNullOrEmpty(result)) throw new InvalidDataException("分辨率清单字段无效：" + name);
            return result;
        }

        private static bool IsHex(string value, int length)
        {
            return value != null && value.Length == length && value.All(Uri.IsHexDigit);
        }

        private static byte[] ParseHex(string hex)
        {
            byte[] bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = Byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture);
            return bytes;
        }
    }
}
