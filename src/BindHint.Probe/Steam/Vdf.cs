using System.Text;

namespace BindHint.Steam;

internal sealed record VdfEntry(string Key, string? Value, Vdf? Block);

internal sealed class Vdf
{
    public List<VdfEntry> Entries { get; } = [];

    public string? Get(string key) =>
        Entries.FirstOrDefault(e => e.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Value;

    public Vdf? Child(string key) => Blocks(key).FirstOrDefault();

    public IEnumerable<Vdf> Blocks(string key) => Entries
        .Where(e => e.Block != null && e.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
        .Select(e => e.Block!);

    public static Vdf Parse(string text) => new Reader(text).ReadBlock();

    private sealed class Reader(string text)
    {
        private int index;

        public Vdf ReadBlock(int depth = 0)
        {
            if (depth > 128)
                throw new InvalidDataException("KeyValues blocks are nested too deeply.");

            var block = new Vdf();
            while (true)
            {
                SkipSpace();
                if (index == text.Length)
                {
                    if (depth != 0)
                        throw new InvalidDataException("Unclosed KeyValues block.");
                    return block;
                }
                if (text[index] == '}')
                {
                    if (depth == 0)
                        throw new InvalidDataException("Unexpected closing KeyValues brace.");
                    index++;
                    return block;
                }

                string key = ReadString();
                SkipSpace();
                if (index < text.Length && text[index] == '{')
                {
                    index++;
                    block.Entries.Add(new(key, null, ReadBlock(depth + 1)));
                }
                else
                {
                    block.Entries.Add(new(key, ReadString(), null));
                }
            }
        }

        private string ReadString()
        {
            if (index >= text.Length || text[index] is '{' or '}')
                throw new InvalidDataException("Expected a KeyValues string.");

            if (text[index] != '"')
            {
                int start = index++;
                while (index < text.Length && !char.IsWhiteSpace(text[index]) && text[index] is not ('{' or '}' or '"'))
                    index++;
                return text[start..index];
            }

            index++;
            var value = new StringBuilder();
            while (index < text.Length)
            {
                char ch = text[index++];
                if (ch == '"')
                    return value.ToString();
                if (ch == '\\' && index < text.Length && text[index] is '"' or '\\')
                    ch = text[index++];
                value.Append(ch);
            }
            throw new InvalidDataException("Unclosed KeyValues string.");
        }

        private void SkipSpace()
        {
            while (index < text.Length)
            {
                if (char.IsWhiteSpace(text[index]) || text[index] == '\uFEFF')
                {
                    index++;
                }
                else if (text[index] == '/' && index + 1 < text.Length && text[index + 1] == '/')
                {
                    int newline = text.IndexOf('\n', index + 2);
                    index = newline < 0 ? text.Length : newline + 1;
                }
                else
                {
                    return;
                }
            }
        }
    }
}
