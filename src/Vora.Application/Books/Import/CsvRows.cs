using System.Text;

namespace Vora.Application.Books.Import;

public static class CsvRows
{
    public static IEnumerable<IReadOnlyList<string>> Read(string text)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        var isQuoted = false;

        for (var i = text.StartsWith('\uFEFF') ? 1 : 0; i < text.Length; i++)
        {
            var character = text[i];
            if (isQuoted)
            {
                if (character != '"') field.Append(character);
                else if (i + 1 < text.Length && text[i + 1] == '"') field.Append(text[++i]);
                else isQuoted = false;
                continue;
            }

            switch (character)
            {
                case '"' when field.Length == 0 || field is { Length: 1 } && field[0] == '=':
                    field.Clear();
                    isQuoted = true;
                    break;
                case ',':
                    fields.Add(field.ToString());
                    field.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    fields.Add(field.ToString());
                    field.Clear();
                    if (fields.Exists(value => value.Length > 0)) yield return fields;
                    fields = [];
                    break;
                default:
                    field.Append(character);
                    break;
            }
        }

        fields.Add(field.ToString());
        if (fields.Exists(value => value.Length > 0)) yield return fields;
    }
}
