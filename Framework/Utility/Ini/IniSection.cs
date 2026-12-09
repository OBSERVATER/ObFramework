using System;
using System.Collections.Generic;

namespace ObFramework.Utility.Ini
{
    public sealed class IniSection
    {
        public string Name { get; }
        public List<KeyValuePair<string, string>> Entries => _entries;

        private readonly List<KeyValuePair<string, string>> _entries = new();
        private readonly Dictionary<string, string> _valueMap = new(StringComparer.OrdinalIgnoreCase);
        internal IniSection(string name, ReadOnlySpan<char> body, int bodyStartLine)
        {
            Name = name;
            int lineNumber = bodyStartLine - 1;

            while (!body.IsEmpty)
            {
                lineNumber++;
                int nl = body.IndexOfAny('\r', '\n');

                ReadOnlySpan<char> line;
                if (nl < 0)
                {
                    line = body;
                    body = ReadOnlySpan<char>.Empty;
                }
                else
                {
                    line = body[..nl];
                    int step = (body[nl] == '\r' && nl + 1 < body.Length && body[nl + 1] == '\n') ? 2 : 1;
                    body = body[(nl + step)..];
                }

                line = line.Trim();
                if (line.IsEmpty || line[0] == ';' || line[0] == '#')
                {
                    continue;
                }

                int equalsIndex = line.IndexOf('=');
                if (equalsIndex <= 0)
                {
                    throw new FormatException($"Line {lineNumber}: invalid key-value pair in '[{name}]'.");
                }

                var keySpan = line[..equalsIndex].Trim();
                if (keySpan.IsEmpty)
                {
                    throw new FormatException($"Line {lineNumber}: empty key in '[{name}]'.");
                }

                string key = keySpan.ToString();
                string val = line[(equalsIndex + 1)..].Trim().ToString();

                if (!_valueMap.TryAdd(key, val))
                {
                    throw new FormatException($"Line {lineNumber}: duplicate key '{key}' in '[{name}]'.");
                }

                _entries.Add(new KeyValuePair<string, string>(key, val));
            }
        }
    }
}