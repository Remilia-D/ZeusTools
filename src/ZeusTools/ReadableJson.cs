using System;
using System.Text;

namespace ZeusTweaker
{
    internal static class ReadableJson
    {
        internal static string Format(string compactJson)
        {
            if (compactJson == null) throw new ArgumentNullException("compactJson");
            StringBuilder output = new StringBuilder();
            int depth = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = 0; i < compactJson.Length; i++)
            {
                char value = compactJson[i];
                if (inString)
                {
                    output.Append(value);
                    if (escaped) escaped = false;
                    else if (value == '\\') escaped = true;
                    else if (value == '"') inString = false;
                    continue;
                }
                if (value == '"') { inString = true; output.Append(value); }
                else if (value == '{' || value == '[')
                {
                    output.Append(value);
                    depth++;
                    if (i + 1 < compactJson.Length && compactJson[i + 1] != '}' && compactJson[i + 1] != ']')
                        AppendIndent(output, depth);
                }
                else if (value == '}' || value == ']')
                {
                    depth--;
                    if (i > 0 && compactJson[i - 1] != '{' && compactJson[i - 1] != '[')
                        AppendIndent(output, depth);
                    output.Append(value);
                }
                else if (value == ',') { output.Append(value); AppendIndent(output, depth); }
                else if (value == ':') output.Append(": ");
                else if (!Char.IsWhiteSpace(value)) output.Append(value);
            }
            output.Append(Environment.NewLine);
            return output.ToString();
        }

        private static void AppendIndent(StringBuilder output, int depth)
        {
            output.Append(Environment.NewLine);
            output.Append(' ', depth * 2);
        }
    }
}
