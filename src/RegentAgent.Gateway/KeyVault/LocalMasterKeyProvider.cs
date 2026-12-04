using System.Security.Cryptography;

namespace RegentAgent.Gateway.KeyVault;

public sealed class LocalMasterKeyProvider : IMasterKeyProvider
{
    private readonly string path;
    private readonly byte[]? configuredKey;

    public LocalMasterKeyProvider(string path, string? configuredKey)
    {
        this.path = path;
        if (!string.IsNullOrWhiteSpace(configuredKey))
        {
            this.configuredKey = MasterKeyValidator.DecodeConfiguredKey(configuredKey);
        }
    }

    public byte[] GetMasterKey()
    {
        if (configuredKey is not null) return configuredKey;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path))
        {
            return MasterKeyValidator.Validate(File.ReadAllBytes(path));
        }
        var generated = RandomNumberGenerator.GetBytes(32);
        var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            stream.Write(generated);
        }
        finally
        {
            stream.Dispose();
        }
        return generated;
    }
}
