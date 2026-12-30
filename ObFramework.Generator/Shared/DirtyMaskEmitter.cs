using System;
using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;

namespace ObFramework.Generator.Shared
{
    // A generator owns the mapping from members to dense, zero-based indices.
    internal sealed class DirtyMaskEmitter
    {
        private readonly string _prefix;
        private readonly int _count;

        public DirtyMaskEmitter(string prefix, int count)
        {
            if (string.IsNullOrEmpty(prefix) || !SyntaxFacts.IsValidIdentifier(prefix))
                throw new ArgumentException("Expected a field name prefix.", nameof(prefix));
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            _prefix = prefix;
            _count = count;
        }

        public void EmitFields(StringBuilder output, string indent = "")
        {
            int words = _count == 0 ? 0 : 1 + (_count - 1) / 64;
            for (int word = 0; word < words; word++)
                output.Append(indent).Append("private ulong ").Append(Field(word)).AppendLine(";");
        }

        public string Mark(int index) => $"{Word(index)} |= {Bit(index)};";
        public string IsMarked(int index) => $"(({Word(index)} & {Bit(index)}) != 0UL)";
        public string Clear(int index) => $"{Word(index)} &= ~{Bit(index)};";

        private string Field(int word) => $"{_prefix}_{word.ToString(CultureInfo.InvariantCulture)}";

        private string Word(int index)
        {
            if (index < 0 || index >= _count) throw new ArgumentOutOfRangeException(nameof(index));
            return $"this.{Field(index/64)}";
        }

        private static string Bit(int index) => $"(1UL << {(index%64).ToString(CultureInfo.InvariantCulture)})";
    }
}
