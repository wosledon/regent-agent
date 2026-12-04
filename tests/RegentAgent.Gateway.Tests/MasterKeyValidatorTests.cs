using System.Security.Cryptography;
using System.Text;
using RegentAgent.Gateway.KeyVault;
using Xunit;

namespace RegentAgent.Gateway.Tests;

public sealed class MasterKeyValidatorTests
{
    [Fact]
    public void Master_key_accepts_a_high_entropy_32_byte_key()
    {
        var key = SHA256.HashData(Encoding.UTF8.GetBytes("regent-master-key-test-v1"));

        Assert.Same(key, MasterKeyValidator.Validate(key));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(255)]
    public void Master_key_rejects_all_zero_and_single_byte_repeated_keys(byte repeated)
    {
        var key = Enumerable.Repeat(repeated, 32).ToArray();

        Assert.Throws<InvalidOperationException>(() => MasterKeyValidator.Validate(key));
        Assert.Throws<InvalidOperationException>(() => new LocalMasterKeyProvider("unused.key", Convert.ToBase64String(key)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(127)]
    [InlineData(255)]
    public void Master_key_rejects_near_constant_keys(byte repeated)
    {
        var key = Enumerable.Repeat(repeated, 32).ToArray();
        key[0] ^= 0x01;

        Assert.Throws<InvalidOperationException>(() => MasterKeyValidator.Validate(key));
    }

    [Fact]
    public void Master_key_rejects_31_zero_bytes_plus_one_in_any_position()
    {
        for (var position = 0; position < 32; position++)
        {
            var key = new byte[32];
            key[position] = 0x01;

            Assert.Throws<InvalidOperationException>(() => MasterKeyValidator.Validate(key));
            Assert.Throws<InvalidOperationException>(() => new LocalMasterKeyProvider("unused.key", Convert.ToBase64String(key)));
        }
    }

    [Fact]
    public void Master_key_rejects_low_and_high_hamming_weight_without_a_dominant_byte()
    {
        var lowWeight = new byte[32];
        Array.Fill(lowWeight, (byte)0x01, 16, 16);
        var highWeight = new byte[32];
        Array.Fill(highWeight, (byte)0xFE, 0, 16);
        Array.Fill(highWeight, (byte)0xFF, 16, 16);

        Assert.Throws<InvalidOperationException>(() => MasterKeyValidator.Validate(lowWeight));
        Assert.Throws<InvalidOperationException>(() => MasterKeyValidator.Validate(highWeight));
    }

    [Theory]
    [InlineData(23, 9)]
    [InlineData(16, 16)]
    public void Master_key_rejects_low_distinct_byte_patterns(int zeroCount, int ffCount)
    {
        var key = new byte[32];
        Array.Fill(key, (byte)0xFF, zeroCount, ffCount);

        Assert.Equal(32, zeroCount + ffCount);
        Assert.Throws<InvalidOperationException>(() => MasterKeyValidator.Validate(key));
        Assert.Throws<InvalidOperationException>(() => new LocalMasterKeyProvider("unused.key", Convert.ToBase64String(key)));
    }

    [Fact]
    public void Master_key_rejects_a_dominant_byte_at_the_entropy_boundary()
    {
        var key = new byte[32];
        for (var index = 0; index < 15; index++) key[17 + index] = (byte)(0xF1 + index);

        Assert.Throws<InvalidOperationException>(() => MasterKeyValidator.Validate(key));
    }

    [Fact]
    public void Master_key_accepts_the_dominant_byte_boundary_with_sufficient_distinct_bytes()
    {
        var key = new byte[32];
        for (var index = 0; index < 16; index++) key[16 + index] = (byte)(0xF0 + index);

        Assert.Same(key, MasterKeyValidator.Validate(key));
    }

    [Fact]
    public void Configured_master_key_requires_canonical_base64_padding_and_encoding()
    {
        var key = SHA256.HashData(Encoding.UTF8.GetBytes("regent-master-key-test-v1"));
        var canonical = Convert.ToBase64String(key);
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
        var lastDataIndex = alphabet.IndexOf(canonical[^2]);
        var nonCanonical = canonical.ToCharArray();
        nonCanonical[^2] = alphabet[(lastDataIndex / 4 * 4) + (lastDataIndex + 1) % 4];

        Assert.Throws<InvalidOperationException>(() => MasterKeyValidator.DecodeConfiguredKey(canonical.TrimEnd('=')));
        Assert.Throws<InvalidOperationException>(() => MasterKeyValidator.DecodeConfiguredKey(canonical.Insert(10, "\n")));
        Assert.Throws<InvalidOperationException>(() => MasterKeyValidator.DecodeConfiguredKey(new string(nonCanonical)));
        Assert.Throws<InvalidOperationException>(() => new LocalMasterKeyProvider("unused.key", canonical.TrimEnd('=')));
        Assert.Equal(key, MasterKeyValidator.DecodeConfiguredKey(canonical));
    }

    [Fact]
    public void Master_key_accepts_a_csprng_generated_key()
    {
        var key = RandomNumberGenerator.GetBytes(32);

        Assert.Same(key, MasterKeyValidator.Validate(key));
    }

    [Fact]
    public void Master_key_rejects_invalid_length_and_corrupt_key_files()
    {
        Assert.Throws<InvalidOperationException>(() => MasterKeyValidator.Validate(new byte[31]));
        var root = Path.Combine(Path.GetTempPath(), $"regent-master-key-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "master.key");
            File.WriteAllBytes(path, new byte[32]);

            Assert.Throws<InvalidOperationException>(() => new LocalMasterKeyProvider(path, null).GetMasterKey());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
