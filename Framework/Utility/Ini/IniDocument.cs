using System;
using System.Collections.Generic;

namespace ObFramework.Utility.Ini
{
    public sealed class IniDocument
    {
        private readonly List<IniSection> _sections = new();
        private readonly Dictionary<string, IniSection> _sectionMap = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyList<IniSection> Sections => _sections;
        public IniDocument(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                throw new ArgumentNullException();
            }

            Parse(raw);
        }

        private void Parse(ReadOnlySpan<char> source)
        {
            if (!source.IsEmpty && source[0] == '\uFEFF')
                source = source[1..];

            int cursor = 0;
            int lineNumber = 0;
            string? currentName = null;
            int bodyStart = 0;
            int bodyStartLine = 0;

            while (cursor < source.Length)
            {
                lineNumber++;
                int lineStart = cursor;
                int relNl = source[cursor..].IndexOfAny('\r', '\n');

                int lineEnd;

                if (relNl < 0)
                {
                    lineEnd = source.Length;
                    cursor = source.Length;
                }
                else
                {
                    lineEnd = cursor + relNl;
                    int step = (source[lineEnd] == '\r' && lineEnd + 1 < source.Length && source[lineEnd + 1] == '\n')
                        ? 2
                        : 1;
                    cursor = lineEnd + step;
                }

                var line = source[lineStart..lineEnd].Trim();
                if (line.IsEmpty || line[0] == ';' || line[0] == '#')
                    continue;

                if (line[0] == '[' && line[^1] == ']')
                {
                    var nameSpan = line[1..^1].Trim();
                    if (nameSpan.IsEmpty || nameSpan.IndexOfAny('[', ']') >= 0)
                        throw new FormatException($"Line {lineNumber}: invalid section name.");
                    
                    if (currentName != null)
                    {
                        if (_sectionMap.ContainsKey(currentName))
                        {
                            throw new FormatException($"Duplicate section '[{currentName}]' at line {lineNumber}.");
                        }
                        AddSection(new IniSection(currentName, source[bodyStart..lineStart], bodyStartLine));
                    }

                    currentName = nameSpan.ToString();
                    bodyStart = cursor;
                    bodyStartLine = lineNumber + 1;
                }
                else if (currentName == null)
                {
                    throw new FormatException($"Line {lineNumber}: key-value pair outside of any section.");
                }
            }

            if (currentName != null)
            {
                if (_sectionMap.ContainsKey(currentName))
                {
                    throw new FormatException($"Duplicate section '[{currentName}]' at line {lineNumber}.");
                }
                AddSection(new IniSection(currentName, source[bodyStart..], bodyStartLine));
            }
        }

        private void AddSection(IniSection section)
        {
            _sectionMap.Add(section.Name, section);
            _sections.Add(section);
        }
    }
}