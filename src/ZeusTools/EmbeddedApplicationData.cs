using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;

namespace ZeusTweaker
{
    /// <summary>
    /// Reads immutable application data directly from the running assembly.
    /// Release builds embed these documents so normal operation has no adjacent
    /// JSON or extraction-directory dependency.
    /// </summary>
    internal static class EmbeddedApplicationData
    {
        internal const string ModelCapabilitiesResource = "ZeusTweaker.model-capabilities.json";
        internal const string ModelFieldSchemaResource = "ZeusTweaker.model-field-schema.json";
        internal const string FigureFieldSchemaResource = "ZeusTweaker.figure-field-schema.json";
        internal const string VersionIdentitiesResource = "ZeusTweaker.version-identities.json";
        internal const string ModelBilingualLabelsResource = "ZeusTweaker.model-bilingual-labels.json";
        internal const string ApplicationIconResource = "ZeusTweaker.Poseidon.ico";

        internal static Icon ReadApplicationIcon()
        {
            using (Stream stream = typeof(EmbeddedApplicationData).Assembly.GetManifestResourceStream(ApplicationIconResource))
            {
                if (stream == null) throw new InvalidDataException("缺少应用内嵌图标。");
                using (Icon icon = new Icon(stream)) return (Icon)icon.Clone();
            }
        }

        internal static string ReadText(string resourceName)
        {
            return ReadText(typeof(EmbeddedApplicationData).Assembly, resourceName);
        }

        internal static string ReadText(Assembly assembly, string resourceName)
        {
            if (assembly == null) throw new ArgumentNullException("assembly");
            if (String.IsNullOrWhiteSpace(resourceName)) throw new ArgumentException("必须指定内嵌资源名。", "resourceName");
            byte[] raw = CompressedTextResources.ReadBytes(assembly, resourceName);
            using (Stream stream = new MemoryStream(raw, false))
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
                return reader.ReadToEnd();
        }
    }
}
