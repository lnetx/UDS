using System.Globalization;
using System.Text;

namespace Uds;

/// <summary>Helpers for rendering and reading hexadecimal byte sequences.</summary>
public static class Hex
{
    private const string ByteSeparator = " ";

    public static string Format(ReadOnlySpan<byte> data) => Format(data, ' ');

    public static string Format(ReadOnlySpan<byte> data, char separator)
    {
        if (data.IsEmpty)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(data.Length * 3);
        for (var i = 0; i < data.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(separator);
            }

            builder.Append(data[i].ToString("X2", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }

    public static string Format(uint value, int digits) =>
        "0x" + value.ToString("X" + digits, CultureInfo.InvariantCulture);

    public static byte[] Parse(string text) =>
        TryParse(text, out var bytes) ? bytes : throw new FormatException($"'{text}' is not a valid hexadecimal byte sequence.");

    public static bool TryParse(string? text, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var withoutPrefix = text.Replace("0x", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("0X", string.Empty, StringComparison.OrdinalIgnoreCase);

        var digits = new StringBuilder(withoutPrefix.Length);
        foreach (var character in withoutPrefix)
        {
            if (char.IsAsciiHexDigit(character))
            {
                digits.Append(character);
            }
        }

        if (digits.Length == 0 || digits.Length % 2 != 0)
        {
            return false;
        }

        bytes = Convert.FromHexString(digits.ToString());
        return true;
    }
}
