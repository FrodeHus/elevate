using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Elevate.Core.Transfer;

/// <summary>
/// <c>elevate.encrypted</c> v1: AES-256-GCM over the exact plaintext bytes, key from
/// PBKDF2-HMAC-SHA256 (600,000 iterations, 32 bytes) of the NFC-normalised UTF-8 passphrase,
/// fresh 16-byte salt and 12-byte nonce per export, ASCII AAD <c>elevate.encrypted/v1</c>. Fixed
/// parameters only: a file cannot choose its own cost. Slow by design, so callers run it off the UI thread.
/// </summary>
public static class ConfigurationEnvelope
{
    public const string Format = "elevate.encrypted";
    public const int Iterations = 600_000;
    public const int MaxFileBytes = 20 * 1024 * 1024;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private static readonly byte[] Aad = Encoding.ASCII.GetBytes("elevate.encrypted/v1");

    /// <summary>Whether the file declares the encrypted format; decides between asking for a password and reading it.</summary>
    public static bool IsEncrypted(ReadOnlySpan<byte> file)
    {
        try
        {
            var reader = new Utf8JsonReader(file);
            // Only the top level is looked at; the full checks come later.
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var isFormat = reader.ValueTextEquals("format");
                reader.Read();
                if (isFormat)
                {
                    return reader.TokenType == JsonTokenType.String && reader.ValueTextEquals(Format);
                }

                reader.Skip();
            }
        }
        catch (JsonException)
        {
        }

        return false;
    }

    public static byte[] Encrypt(ReadOnlySpan<byte> plaintext, string password) =>
        Encrypt(plaintext, password, RandomNumberGenerator.GetBytes(SaltSize), RandomNumberGenerator.GetBytes(NonceSize));

    /// <summary>With chosen salt and nonce: only the interoperability test uses this directly.</summary>
    internal static byte[] Encrypt(ReadOnlySpan<byte> plaintext, string password, byte[] salt, byte[] nonce)
    {
        var key = DeriveKey(password, salt);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSize];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, Aad);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("format", Format);
            w.WriteNumber("version", 1);
            w.WriteString("salt", Convert.ToBase64String(salt));
            w.WriteString("nonce", Convert.ToBase64String(nonce));
            w.WriteString("ciphertext", Convert.ToBase64String(ciphertext));
            w.WriteString("tag", Convert.ToBase64String(tag));
            w.WriteEndObject();
        }

        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }

    /// <summary>
    /// The plaintext, authenticated before anything reads it. A wrong password and a changed salt,
    /// nonce, ciphertext or tag all throw the same <see cref="TransferError.Locked"/>.
    /// </summary>
    public static byte[] Decrypt(ReadOnlySpan<byte> file, string password)
    {
        byte[] salt, nonce, ciphertext, tag;
        using (var document = ConfigurationReader.Parse(file, MaxFileBytes))
        {
            var root = document.RootElement;
            ConfigurationReader.CheckHeader(root, Format);
            ConfigurationReader.Fields(root, "format", "version", "salt", "nonce", "ciphertext", "tag");
            // Lengths before key derivation: a malformed file costs no PBKDF2 run.
            salt = Base64(root.GetProperty("salt"), 24, SaltSize);
            nonce = Base64(root.GetProperty("nonce"), 16, NonceSize);
            tag = Base64(root.GetProperty("tag"), 24, TagSize);
            ciphertext = Base64(root.GetProperty("ciphertext"), 14_000_000, null);
            if (ciphertext.Length > ConfigurationV1.MaxPlaintextBytes)
            {
                throw new ConfigurationException(TransferError.TooLarge, "file too large");
            }
        }

        var key = DeriveKey(password, salt);
        var plaintext = new byte[ciphertext.Length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, Aad);
            return plaintext;
        }
        catch (CryptographicException)
        {
            throw new ConfigurationException(TransferError.Locked, "could not unlock");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static byte[] DeriveKey(string password, byte[] salt)
    {
        // NFC, UTF-8, no trim: "blå" typed precomposed or decomposed is the same password.
        var bytes = Encoding.UTF8.GetBytes((password ?? string.Empty).Normalize(NormalizationForm.FormC));
        if (bytes.Length == 0)
        {
            throw new ConfigurationException(TransferError.Locked, "empty password");
        }

        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(bytes, salt, Iterations, HashAlgorithmName.SHA256, 32);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>Canonical padded standard Base64 of the expected decoded size, or <see cref="TransferError.Invalid"/>.</summary>
    private static byte[] Base64(JsonElement element, int maxLength, int? size)
    {
        var text = ConfigurationReader.Text(element, maxLength);
        var buffer = new byte[text.Length];
        if (!Convert.TryFromBase64String(text, buffer, out var written)
            || (size is { } expected && written != expected)
            || Convert.ToBase64String(buffer, 0, written) != text)
        {
            throw ConfigurationReader.Invalid("Base64");
        }

        return buffer[..written];
    }
}
