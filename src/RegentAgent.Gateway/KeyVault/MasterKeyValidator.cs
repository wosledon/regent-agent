using System.Numerics;

namespace RegentAgent.Gateway.KeyVault;

public static class MasterKeyValidator
{
    private const int KeyLength = 32;
    private const int MinimumSetBits = 64;
    private const int MaximumSetBits = 192;
    private const int MaximumDominantByteCount = 16;
    private const int MinimumDistinctByteCount = 8;

    public static byte[] DecodeConfiguredKey(string? encodedKey)
    {
        if (string.IsNullOrEmpty(encodedKey) || encodedKey.Length % 4 != 0
            || encodedKey.Any(char.IsWhiteSpace))
            throw new InvalidOperationException("Master key must be canonical base64.");
        byte[] key;
        try
        {
            key = Convert.FromBase64String(encodedKey);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("Master key must be canonical base64.");
        }
        if (!Convert.ToBase64String(key).Equals(encodedKey, StringComparison.Ordinal))
            throw new InvalidOperationException("Master key must be canonical base64.");
        return Validate(key);
    }

    public static byte[] Validate(byte[] key)
    {
        if (key.Length != KeyLength)
            throw new InvalidOperationException("Master key must contain exactly 32 bytes.");

        var byteFrequencies = new int[256];
        var setBits = 0;
        foreach (var value in key)
        {
            byteFrequencies[value]++;
            setBits += BitOperations.PopCount(value);
        }

        if (setBits is < MinimumSetBits or > MaximumSetBits
            || byteFrequencies.Max() > MaximumDominantByteCount
            || byteFrequencies.Count(frequency => frequency > 0) < MinimumDistinctByteCount)
            throw new InvalidOperationException("Master key must have sufficient byte and bit entropy.");
        return key;
    }
}
