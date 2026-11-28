namespace SizeChange.Sync;

public static class Hex
{
    public static string Encode(ReadOnlySpan<byte> data) => Convert.ToHexString(data).ToLowerInvariant();

    public static byte[] Decode(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0 || trimmed.Length % 2 != 0)
            throw new FormatException("Expected an even number of hex characters.");
        return Convert.FromHexString(trimmed);
    }

    public static bool TryDecode(string text, int expectedBytes, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        try
        {
            var decoded = Decode(text);
            if (decoded.Length != expectedBytes)
                return false;
            bytes = decoded;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
