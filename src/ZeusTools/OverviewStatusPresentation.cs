using System;
using System.Collections.Generic;

namespace ZeusTweaker
{
    internal sealed class OverviewStatusSections
    {
        internal readonly List<string> Information = new List<string>();
        internal readonly List<string> Model = new List<string>();
        internal readonly List<string> Executable = new List<string>();
    }

    internal static class OverviewStatusPresentation
    {
        internal static OverviewStatusSections Split(IEnumerable<string> lines)
        {
            OverviewStatusSections sections = new OverviewStatusSections();
            if (lines == null) return sections;
            foreach (string value in lines)
            {
                string line = (value ?? String.Empty).Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("Model：", StringComparison.Ordinal))
                    sections.Model.Add(line.Substring(6));
                else if (line.StartsWith("Model 自定义数值：", StringComparison.Ordinal))
                    sections.Model.Add(line.Substring(6));
                else if (line.StartsWith("EXE：", StringComparison.Ordinal))
                    sections.Executable.Add(line.Substring(4));
                else sections.Information.Add(line);
            }
            return sections;
        }

        internal static int ResolveColumnCount(int availableWidth, int fontHeight)
        {
            if (availableWidth >= OverviewPagePresentation.Scale(fontHeight, 840)) return 3;
            return availableWidth >= OverviewPagePresentation.Scale(fontHeight, 560) ? 2 : 1;
        }

        internal static int ColumnWidth(int availableWidth, int columnCount)
        {
            int columns = Math.Max(1, Math.Min(3, columnCount));
            return Math.Max(1, (availableWidth - (columns - 1) * 12) / columns);
        }

        internal static int PreferredHeight(int contentHeight, int fontHeight)
        { return Math.Max(1, Math.Min(contentHeight, (int)Math.Ceiling(340 * Math.Max(1, fontHeight) / 19.0))); }
    }
}
