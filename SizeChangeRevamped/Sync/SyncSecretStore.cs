using System;
using System.IO;

namespace SizeChange.Sync;

/// <summary>
/// The secret lives in its own file, not in the plugin JSON config, so copying
/// the config does not copy the account. Copying this file does.
/// </summary>
public sealed class SyncSecretStore
{
    public const int SecretSize = 32;
    public const string DefaultFileName = "sync_secret.txt";
    private readonly string path;

    public SyncSecretStore(string directory, string fileName = DefaultFileName)
    {
        path = Path.Combine(directory, fileName);
    }

    public string PathToFile => path;

    public byte[]? Load()
    {
        if (!File.Exists(path))
            return null;
        var text = File.ReadAllText(path);
        return Hex.TryDecode(text, SecretSize, out var bytes) ? bytes : null;
    }

    public void Save(byte[] secret)
    {
        if (secret.Length != SecretSize)
            throw new ArgumentException("Secret must be 32 bytes.", nameof(secret));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Hex.Encode(secret) + Environment.NewLine);
    }
}
