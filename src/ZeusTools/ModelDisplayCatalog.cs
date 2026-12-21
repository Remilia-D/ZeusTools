using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace ZeusTweaker
{
    /// <summary>
    /// A display-only name. OriginalId and search text never replace a Model address.
    /// </summary>
    public sealed class ModelDisplayLabel
    {
        private readonly ReadOnlyCollection<string> searchAliases;

        public string Kind { get; private set; }
        public string Key { get; private set; }
        public string ChineseName { get; private set; }
        public string EnglishName { get; private set; }
        public string OriginalId { get; private set; }
        public string ChineseEnglish { get; private set; }
        public string DisplayText { get; private set; }
        public string SearchText { get; private set; }
        public string DisplaySource { get; private set; }
        public string TranslationStatus { get; private set; }
        public string Note { get; private set; }
        public ReadOnlyCollection<string> SearchAliases { get { return searchAliases; } }

        internal ModelDisplayLabel(string kind, string key, string chineseName, string englishName,
            string originalId, IEnumerable<string> aliases, string displaySource,
            string translationStatus, string note)
        {
            Kind = kind ?? String.Empty;
            Key = key ?? String.Empty;
            ChineseName = chineseName ?? String.Empty;
            EnglishName = englishName ?? String.Empty;
            OriginalId = originalId ?? String.Empty;
            DisplaySource = displaySource ?? String.Empty;
            TranslationStatus = translationStatus ?? String.Empty;
            Note = note ?? String.Empty;
            searchAliases = new ReadOnlyCollection<string>((aliases ?? Enumerable.Empty<string>())
                .Where(value => !String.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).ToList());

            if (!String.IsNullOrWhiteSpace(ChineseName) && !String.IsNullOrWhiteSpace(EnglishName))
                ChineseEnglish = ChineseName + " / " + EnglishName;
            else if (!String.IsNullOrWhiteSpace(ChineseName))
                ChineseEnglish = ChineseName;
            else if (!String.IsNullOrWhiteSpace(EnglishName))
                ChineseEnglish = EnglishName;
            else
                ChineseEnglish = OriginalId;

            bool translated = !String.IsNullOrWhiteSpace(ChineseName);
            if (translated)
            {
                DisplayText = ChineseEnglish;
                if (!String.IsNullOrWhiteSpace(OriginalId) &&
                    !ContainsName(ChineseEnglish, OriginalId)) DisplayText += " [" + OriginalId + "]";
            }
            else
            {
                DisplayText = ChineseEnglish;
                if (!String.IsNullOrWhiteSpace(OriginalId) &&
                    !String.Equals(ChineseEnglish, OriginalId, StringComparison.OrdinalIgnoreCase))
                    DisplayText += " [" + OriginalId + "]";
                DisplayText += "（译名待确认）";
            }

            List<string> searchable = new List<string>();
            AddSearchValue(searchable, ChineseName);
            AddSearchValue(searchable, EnglishName);
            AddSearchValue(searchable, OriginalId);
            AddSearchValue(searchable, Key);
            AddSearchValue(searchable, DisplaySource);
            foreach (string alias in searchAliases) AddSearchValue(searchable, alias);
            SearchText = String.Join(" ", searchable.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        }

        public bool MatchesSearch(string query)
        {
            if (String.IsNullOrWhiteSpace(query)) return true;
            return SearchText.IndexOf(query.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal ModelDisplayLabel WithSearchAlias(string alias)
        {
            if (String.IsNullOrWhiteSpace(alias) || MatchesSearch(alias)) return this;
            List<string> aliases = new List<string>(searchAliases);
            aliases.Add(alias);
            return new ModelDisplayLabel(Kind, Key, ChineseName, EnglishName, OriginalId,
                aliases, DisplaySource, TranslationStatus, Note);
        }

        private static void AddSearchValue(ICollection<string> values, string value)
        {
            if (!String.IsNullOrWhiteSpace(value)) values.Add(value.Trim());
        }

        private static bool ContainsName(string display, string name)
        {
            return String.Equals(display, name, StringComparison.OrdinalIgnoreCase) ||
                display.IndexOf("[" + name + "]", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    /// <summary>
    /// Immutable display translations for the static Model and figure inventories.
    /// The catalog changes labels and search only; stable addresses stay with their source rows.
    /// </summary>
    public sealed class ModelDisplayCatalog
    {
        private readonly Dictionary<string, ModelDisplayLabel> labelsByKey;
        private readonly Dictionary<string, ModelDisplayLabel> objectLabelsByAddress;
        private readonly ReadOnlyCollection<ModelDisplayLabel> labels;

        public string CatalogVersion { get; private set; }
        public ReadOnlyCollection<ModelDisplayLabel> Labels { get { return labels; } }

        private ModelDisplayCatalog(string catalogVersion, IList<ModelDisplayLabel> values)
        {
            CatalogVersion = catalogVersion;
            labels = new ReadOnlyCollection<ModelDisplayLabel>(new List<ModelDisplayLabel>(values));
            labelsByKey = new Dictionary<string, ModelDisplayLabel>(StringComparer.OrdinalIgnoreCase);
            objectLabelsByAddress = new Dictionary<string, ModelDisplayLabel>(StringComparer.OrdinalIgnoreCase);
            foreach (ModelDisplayLabel label in values)
            {
                string key = DictionaryKey(label.Kind, label.Key);
                if (labelsByKey.ContainsKey(key))
                    throw new InvalidDataException("双语显示目录包含重复映射：" + key);
                labelsByKey.Add(key, label);
                if (label.Kind == "object")
                {
                    int first = label.Key.IndexOf('|');
                    int second = first < 0 ? -1 : label.Key.IndexOf('|', first + 1);
                    if (second < 0) continue;
                    string address = label.Key.Substring(0, first) + label.Key.Substring(second);
                    if (objectLabelsByAddress.ContainsKey(address)) objectLabelsByAddress[address] = null;
                    else objectLabelsByAddress.Add(address, label);
                }
            }
        }

        public static ModelDisplayCatalog LoadEmbedded()
        {
            return LoadJson(EmbeddedApplicationData.ReadText(EmbeddedApplicationData.ModelBilingualLabelsResource));
        }

        internal static ModelDisplayCatalog LoadJson(string json)
        {
            if (String.IsNullOrWhiteSpace(json)) throw new InvalidDataException("双语显示目录为空。");
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = 10 * 1024 * 1024;
            Dictionary<string, object> root = serializer.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("双语显示目录格式无效。");

            string version = ReadString(root, "catalog_version");
            object rawEntries;
            object[] rawLabels = root.TryGetValue("entries", out rawEntries) ? rawEntries as object[] : null;
            if (String.IsNullOrWhiteSpace(version) || rawLabels == null || rawLabels.Length == 0)
                throw new InvalidDataException("双语显示目录缺少版本或映射记录。");

            List<ModelDisplayLabel> parsed = new List<ModelDisplayLabel>(rawLabels.Length);
            foreach (object rawLabel in rawLabels)
            {
                Dictionary<string, object> row = rawLabel as Dictionary<string, object>;
                if (row == null) throw new InvalidDataException("双语显示目录包含无效映射记录。");
                string kind = ReadString(row, "kind");
                string key = ReadString(row, "key");
                string originalId = ReadString(row, "original_id");
                string source = ReadString(row, "display_source");
                string status = ReadString(row, "translation_status");
                if (String.IsNullOrWhiteSpace(kind) || String.IsNullOrWhiteSpace(key) ||
                    String.IsNullOrWhiteSpace(originalId) || String.IsNullOrWhiteSpace(source) ||
                    String.IsNullOrWhiteSpace(status))
                    throw new InvalidDataException("双语显示映射必须保留类别、稳定键、原标识、来源和译名状态。");

                parsed.Add(new ModelDisplayLabel(kind, key, ReadString(row, "chinese_name"),
                    ReadString(row, "english_name"), originalId, ReadStringArray(row, "search_aliases"),
                    source, status, ReadString(row, "note")));
            }
            return new ModelDisplayCatalog(version, parsed);
        }

        public ModelDisplayLabel GetObjectLabel(ModelFieldSchemaEntry entry)
        {
            if (entry == null) throw new ArgumentNullException("entry");
            string key = CreateObjectKey(entry.Section, entry.RowCategory, entry.ObjectName, entry.OccurrenceIndex);
            ModelDisplayLabel found;
            if (labelsByKey.TryGetValue(DictionaryKey("object", key), out found))
                return found.WithSearchAlias(entry.StableAddress);
            if (TryGetObjectLabel(entry.Section, entry.ObjectName, entry.OccurrenceIndex, out found))
                return found.WithSearchAlias(entry.StableAddress);

            string originalId = entry.ObjectName ?? String.Empty;
            if (entry.OccurrenceIndex > 0) originalId += "#" + entry.OccurrenceIndex.ToString(CultureInfo.InvariantCulture);
            return CreateFallback("object", key, originalId, entry.StableAddress);
        }

        internal bool TryGetObjectLabel(string section, string objectName, int occurrenceIndex,
            out ModelDisplayLabel label)
        {
            string address = (section ?? String.Empty) + "|" + (objectName ?? String.Empty) + "#" +
                occurrenceIndex.ToString(CultureInfo.InvariantCulture);
            return objectLabelsByAddress.TryGetValue(address, out label) && label != null;
        }

        public ModelDisplayLabel GetFieldLabel(ModelFieldSchemaEntry entry)
        {
            if (entry == null) throw new ArgumentNullException("entry");
            string scopedKey = (entry.Section ?? String.Empty) + "|" + (entry.Field ?? String.Empty);
            ModelDisplayLabel found;
            if (labelsByKey.TryGetValue(DictionaryKey("field", scopedKey), out found))
                return found.WithSearchAlias(entry.StableAddress);
            if (labelsByKey.TryGetValue(DictionaryKey("field", "*|" + (entry.Field ?? String.Empty)), out found))
                return found.WithSearchAlias(entry.StableAddress);
            return CreateFallback("field", scopedKey, entry.Field, entry.StableAddress);
        }

        public ModelDisplayLabel GetCategoryLabel(string rowCategory)
        {
            string key = rowCategory ?? String.Empty;
            ModelDisplayLabel found;
            if (labelsByKey.TryGetValue(DictionaryKey("category", key), out found)) return found;
            return CreateFallback("category", key, key, String.Empty);
        }

        public ModelDisplayLabel GetDifficultyLabel(string difficultyId)
        {
            string rawId = difficultyId ?? String.Empty;
            string key = CanonicalDifficultyId(rawId);
            ModelDisplayLabel found;
            if (labelsByKey.TryGetValue(DictionaryKey("difficulty", key), out found)) return found;
            if (labelsByKey.TryGetValue(DictionaryKey("difficulty", rawId), out found)) return found;
            return CreateFallback("difficulty", rawId, rawId, String.Empty);
        }

        public ModelDisplayLabel GetUiLabel(string uiId)
        {
            string key = uiId ?? String.Empty;
            ModelDisplayLabel found;
            if (labelsByKey.TryGetValue(DictionaryKey("ui", key), out found)) return found;
            return CreateFallback("ui", key, key, String.Empty);
        }

        public bool TryGetLabel(string kind, string key, out ModelDisplayLabel label)
        {
            return labelsByKey.TryGetValue(DictionaryKey(kind, key), out label);
        }

        public static string CreateObjectKey(string section, string rowCategory, string objectName, int occurrenceIndex)
        {
            return (section ?? String.Empty) + "|" + (rowCategory ?? String.Empty) + "|" +
                (objectName ?? String.Empty) + "#" + occurrenceIndex.ToString(CultureInfo.InvariantCulture);
        }

        private static string CanonicalDifficultyId(string difficultyId)
        {
            if (String.Equals(difficultyId, "Impossible", StringComparison.OrdinalIgnoreCase)) return "VeryHard";
            if (String.Equals(difficultyId, "Very Easy", StringComparison.OrdinalIgnoreCase)) return "VeryEasy";
            return difficultyId ?? String.Empty;
        }

        private static ModelDisplayLabel CreateFallback(string kind, string key, string originalId, string stableAddress)
        {
            List<string> aliases = new List<string>();
            if (!String.IsNullOrWhiteSpace(stableAddress)) aliases.Add(stableAddress);
            return new ModelDisplayLabel(kind, key, String.Empty, String.Empty, originalId,
                aliases, "原始字段/对象标识回退", "pending", "未登记译名时保留原标识；不推导或重写稳定地址。");
        }

        private static string DictionaryKey(string kind, string key)
        {
            return (kind ?? String.Empty).Trim() + "|" + (key ?? String.Empty).Trim();
        }

        private static string ReadString(IDictionary<string, object> value, string key)
        {
            object item;
            if (!value.TryGetValue(key, out item) || item == null) return String.Empty;
            string text = item as string;
            if (text == null) throw new InvalidDataException("双语显示目录字段不是文本：" + key);
            return text;
        }

        private static IEnumerable<string> ReadStringArray(IDictionary<string, object> value, string key)
        {
            object item;
            if (!value.TryGetValue(key, out item) || item == null) return Enumerable.Empty<string>();
            object[] values = item as object[];
            if (values == null) throw new InvalidDataException("双语显示目录搜索别名不是数组：" + key);
            List<string> result = new List<string>();
            foreach (object candidate in values)
            {
                string text = candidate as string;
                if (text == null) throw new InvalidDataException("双语显示目录包含无效搜索别名：" + key);
                result.Add(text);
            }
            return result;
        }
    }
}
