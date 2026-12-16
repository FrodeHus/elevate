using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Elevate.Core.Models;

namespace Elevate.Core.Transfer;

/// <summary>Why a configuration file was refused. Categories only: never content, paths or passwords.</summary>
public enum TransferError
{
    /// <summary>Not an Elevate configuration at all: not UTF-8 JSON, a BOM, or another declared format.</summary>
    NotConfiguration,
    /// <summary>An Elevate file Elevate cannot accept: a duplicate or unknown field, a wrong type or value.</summary>
    Invalid,
    UnsupportedVersion,
    TooLarge,
    /// <summary>Well formed, but a tenant, role or profile names something the file does not contain.</summary>
    BrokenReference,
    /// <summary>Wrong password or tampered ciphertext: deliberately one answer for both.</summary>
    Locked,
}

public sealed class ConfigurationException(TransferError error, string detail) : Exception(detail)
{
    public TransferError Error { get; } = error;
}

/// <summary>The five wire spellings of a sign-in method. <see cref="PinnedApp"/> and <see cref="Custom"/> carry a client id.</summary>
public enum WireMethodKind { OwnApp, PinnedApp, Custom, AzureCLI, AzurePowerShell }

public sealed record WireMethod(WireMethodKind Kind, string? ClientId = null);

public sealed record WireAccount(string HomeAccountId, string HomeTenantId, string Upn, WireMethod Method);

public sealed record WireTenant(string Account, string TenantId, string DisplayName, DiscoveryMode DiscoveryMode)
{
    public TenantKey Key => new(Account, TenantId);
}

/// <summary>A manual role. Its key holds wire values: an Azure role definition is a bare GUID here.</summary>
public sealed record WireManualRole(RoleKey Key, string DisplayName);

public sealed record WireProfile(Guid Id, string Name, bool Pinned, IReadOnlyList<RoleKey> Entries)
{
    /// <summary>The sidebar's favorite predicate: one pinned role.</summary>
    public bool IsFavorite => Pinned && Entries.Count == 1;
}

/// <summary>Null means absent or managed, never "erase what the device has".</summary>
public sealed record WirePreferences(bool? HideNotificationDetails, string? PersonalClientId);

/// <summary>
/// <c>elevate.configuration</c> v1: the only shape exported or imported. Built from the allowlist
/// in shared/configuration-v1, never by serialising <see cref="Storage.AppState"/>.
/// </summary>
public sealed record ConfigurationV1(
    DateTimeOffset ExportedAt,
    string Platform,
    IReadOnlyList<WireAccount> Accounts,
    IReadOnlyList<WireTenant> Tenants,
    IReadOnlyList<WireManualRole> ManualRoles,
    IReadOnlyList<WireProfile> Profiles,
    WirePreferences Preferences)
{
    public const string Format = "elevate.configuration";
    public const int Version = 1;
    public const int MaxPlaintextBytes = 10 * 1024 * 1024;
    public const int MaxDepth = 24;
    public const int MaxRoleReferences = 10_000;
    public const int MaxItems = 10_000;
}

/// <summary>Moves role keys between the wire form and this app's stored form.</summary>
public static class WireRoles
{
    private const string DefinitionsPath = "/providers/Microsoft.Authorization/roleDefinitions/";

    /// <summary>
    /// The wire key for a stored one, or null when it cannot be expressed in v1 (an Azure role
    /// saved by name, an id that is not a GUID). GUIDs are lower-cased; scope paths are kept verbatim.
    /// </summary>
    public static RoleKey? FromDevice(RoleKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (Guid(key.TenantId) is not { } tenant)
        {
            return null;
        }

        RoleScope? scope = key.Scope switch
        {
            EntraDirectoryScope e when Guid(e.RoleDefinitionId) is { } role && ConfigurationReader.IsDirectoryScope(e.DirectoryScopeId) =>
                new EntraDirectoryScope(role, e.DirectoryScopeId),
            AzureResourceScope a when AzureDefinition(a.RoleDefinitionId) is { } role && ConfigurationReader.IsResourceScope(a.Scope) =>
                new AzureResourceScope(a.Scope, role),
            GroupScope g when Guid(g.GroupId) is { } group => new GroupScope(group, g.AccessId),
            AppRoleScope r when Guid(r.ServicePrincipalId) is { } sp && Guid(r.AppRoleId) is { } appRole => new AppRoleScope(sp, appRole),
            _ => null,
        };
        return scope is null ? null : new RoleKey(key.IdentityId, tenant, scope);
    }

    /// <summary>
    /// The stored key for a wire one with no stored equivalent. An Azure definition becomes the ARM
    /// id the provider matches eligibilities against: subscription-level below a subscription,
    /// tenant-level otherwise. A bare GUID would be read as a role name at activation.
    /// </summary>
    public static RoleKey ToDevice(RoleKey wire)
    {
        ArgumentNullException.ThrowIfNull(wire);
        if (wire.Scope is not AzureResourceScope a)
        {
            return wire;
        }

        const string prefix = "/subscriptions/";
        var subscription = !a.Scope.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? string.Empty
            : a.Scope.IndexOf('/', prefix.Length) is var end and > 0 ? a.Scope[..end] : a.Scope;
        return wire with { Scope = new AzureResourceScope(a.Scope, subscription + DefinitionsPath + a.RoleDefinitionId) };
    }

    /// <summary>A bare definition GUID, from a GUID or an ARM definition id; null for a role name.</summary>
    private static string? AzureDefinition(string value) =>
        Guid(value) ?? (value.LastIndexOf(DefinitionsPath, StringComparison.OrdinalIgnoreCase) is var i and >= 0
            ? Guid(value[(i + DefinitionsPath.Length)..])
            : null);

    private static string? Guid(string? value) =>
        System.Guid.TryParseExact(value?.Trim(), "D", out var g) ? g.ToString("D") : null;
}

/// <summary>
/// Strict reader for v1 files. Rejects before anything is built: a BOM or invalid UTF-8, more than
/// <see cref="ConfigurationV1.MaxPlaintextBytes"/>, nesting past <see cref="ConfigurationV1.MaxDepth"/>,
/// duplicate keys at any level, unknown or missing fields, wrong types, malformed GUIDs, dates and
/// scopes, schema limits, then every cross-reference. Files are data only: nothing is resolved or fetched.
/// </summary>
public static partial class ConfigurationReader
{
    [GeneratedRegex("^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$")]
    private static partial Regex GuidPattern();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,9})?[Zz]$")]
    private static partial Regex DatePattern();

    public static ConfigurationV1 Read(ReadOnlySpan<byte> bytes)
    {
        using var document = Parse(bytes, ConfigurationV1.MaxPlaintextBytes);
        var root = document.RootElement;
        CheckHeader(root, ConfigurationV1.Format);
        Fields(root, "format", "version", "exportedAt", "platform", "accounts", "tenants", "manualRoles", "profiles", "preferences");

        var exportedAt = Date(root.GetProperty("exportedAt"));
        var platform = Enum(root.GetProperty("platform"), "macOS", "Windows");
        var accounts = Array(root.GetProperty("accounts"), 0).Select(Account).ToList();
        var tenants = Array(root.GetProperty("tenants"), 0).Select(Tenant).ToList();
        var manual = Array(root.GetProperty("manualRoles"), 0).Select(ManualRole).ToList();
        var profiles = Array(root.GetProperty("profiles"), 0).Select(Profile).ToList();
        var preferences = Preferences(root.GetProperty("preferences"));
        if (manual.Count + profiles.Sum(p => p.Entries.Count) > ConfigurationV1.MaxRoleReferences)
        {
            throw Invalid("too many role references");
        }

        var config = new ConfigurationV1(exportedAt, platform, accounts, tenants, manual, profiles, preferences);
        CheckReferences(config);
        return config;
    }

    /// <summary>
    /// The JSON document, after the byte-level checks. Shared with the envelope reader. Throws
    /// <see cref="ConfigurationException"/> only.
    /// </summary>
    internal static JsonDocument Parse(ReadOnlySpan<byte> bytes, int limit)
    {
        if (bytes.Length > limit)
        {
            throw new ConfigurationException(TransferError.TooLarge, "file too large");
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            throw NotConfiguration();
        }

        try
        {
            _ = new UTF8Encoding(false, true).GetCharCount(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw NotConfiguration();
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(bytes.ToArray(), new JsonDocumentOptions { MaxDepth = ConfigurationV1.MaxDepth });
        }
        catch (JsonException)
        {
            throw NotConfiguration();
        }

        try
        {
            NoDuplicateKeys(document.RootElement);
        }
        catch
        {
            document.Dispose();
            throw;
        }

        return document;
    }

    /// <summary>The declared format first, then the version, so a newer file says so rather than "invalid".</summary>
    internal static void CheckHeader(JsonElement root, string format)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("format", out var f) || f.ValueKind != JsonValueKind.String || f.GetString() != format)
        {
            throw NotConfiguration();
        }

        if (!root.TryGetProperty("version", out var v) || v.ValueKind != JsonValueKind.Number)
        {
            throw Invalid("version");
        }

        if (v.GetRawText() != "1")
        {
            throw new ConfigurationException(TransferError.UnsupportedVersion, "unsupported version");
        }
    }

    private static void NoDuplicateKeys(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!seen.Add(property.Name))
                    {
                        throw Invalid("duplicate property");
                    }

                    NoDuplicateKeys(property.Value);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    NoDuplicateKeys(item);
                }

                break;
        }
    }

    internal static ConfigurationException Invalid(string detail) => new(TransferError.Invalid, detail);

    private static ConfigurationException NotConfiguration() => new(TransferError.NotConfiguration, "not a configuration");

    /// <summary>Every v1 object has exactly its schema's fields, all required.</summary>
    internal static void Fields(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw Invalid("expected an object");
        }

        var count = 0;
        foreach (var property in element.EnumerateObject())
        {
            if (System.Array.IndexOf(names, property.Name) < 0)
            {
                throw Invalid("unknown field");
            }

            count += 1;
        }

        if (count != names.Length)
        {
            throw Invalid("missing field");
        }
    }

    internal static string Text(JsonElement element, int max, int min = 1)
    {
        if (element.ValueKind != JsonValueKind.String)
        {
            throw Invalid("expected a string");
        }

        var value = element.GetString()!;
        if (value.Length < min || value.Length > max || value.Any(c => c < 0x20 || c == 0x7f))
        {
            throw Invalid("string length or control character");
        }

        return value;
    }

    private static string Guid(JsonElement element)
    {
        var value = Text(element, 36);
        return GuidPattern().IsMatch(value) ? value : throw Invalid("not a GUID");
    }

    private static string Enum(JsonElement element, params string[] allowed)
    {
        var value = element.ValueKind == JsonValueKind.String ? element.GetString() : null;
        return value is not null && allowed.Contains(value) ? value : throw Invalid("unexpected value");
    }

    private static bool Bool(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw Invalid("expected a boolean"),
    };

    private static DateTimeOffset Date(JsonElement element)
    {
        var value = Text(element, 64);
        return DatePattern().IsMatch(value)
            && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
            ? date
            : throw Invalid("date");
    }

    private static IEnumerable<JsonElement> Array(JsonElement element, int min)
    {
        if (element.ValueKind != JsonValueKind.Array)
        {
            throw Invalid("expected an array");
        }

        var length = element.GetArrayLength();
        return length < min || length > ConfigurationV1.MaxItems ? throw Invalid("array length") : element.EnumerateArray();
    }

    private static WireAccount Account(JsonElement e)
    {
        Fields(e, "homeAccountId", "homeTenantId", "upn", "method");
        return new WireAccount(Text(e.GetProperty("homeAccountId"), 256), Guid(e.GetProperty("homeTenantId")),
            Text(e.GetProperty("upn"), 512), Method(e.GetProperty("method")));
    }

    private static WireMethod Method(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("kind", out var kind))
        {
            throw Invalid("method");
        }

        switch (Enum(kind, "ownApp", "azureCLI", "azurePowerShell", "pinnedApp", "custom"))
        {
            case "pinnedApp":
                Fields(e, "kind", "clientId");
                return new WireMethod(WireMethodKind.PinnedApp, Guid(e.GetProperty("clientId")));
            case "custom":
                Fields(e, "kind", "clientId");
                return new WireMethod(WireMethodKind.Custom, Guid(e.GetProperty("clientId")));
            case var other:
                Fields(e, "kind");
                return new WireMethod(other switch
                {
                    "azureCLI" => WireMethodKind.AzureCLI,
                    "azurePowerShell" => WireMethodKind.AzurePowerShell,
                    _ => WireMethodKind.OwnApp,
                });
        }
    }

    private static WireTenant Tenant(JsonElement e)
    {
        Fields(e, "account", "tenantId", "displayName", "discoveryMode");
        return new WireTenant(Text(e.GetProperty("account"), 256), Guid(e.GetProperty("tenantId")), Text(e.GetProperty("displayName"), 256),
            Enum(e.GetProperty("discoveryMode"), "automatic", "manualRoles") == "manualRoles" ? DiscoveryMode.ManualRoles : DiscoveryMode.Automatic);
    }

    private static WireManualRole ManualRole(JsonElement e)
    {
        Fields(e, "key", "displayName");
        return new WireManualRole(Key(e.GetProperty("key")), Text(e.GetProperty("displayName"), 256));
    }

    private static RoleKey Key(JsonElement e)
    {
        Fields(e, "account", "tenantId", "scope");
        return new RoleKey(Text(e.GetProperty("account"), 256), Guid(e.GetProperty("tenantId")), Scope(e.GetProperty("scope")));
    }

    private static RoleScope Scope(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("kind", out var kind))
        {
            throw Invalid("scope");
        }

        switch (Enum(kind, "entraDirectory", "azureResource", "group", "appRole"))
        {
            case "entraDirectory":
                Fields(e, "kind", "roleDefinitionId", "directoryScopeId");
                var directory = Text(e.GetProperty("directoryScopeId"), 2048);
                return IsDirectoryScope(directory)
                    ? new EntraDirectoryScope(Guid(e.GetProperty("roleDefinitionId")), directory)
                    : throw Invalid("directory scope");
            case "azureResource":
                Fields(e, "kind", "scope", "roleDefinitionId");
                var scope = Text(e.GetProperty("scope"), 2048);
                return IsResourceScope(scope)
                    ? new AzureResourceScope(scope, Guid(e.GetProperty("roleDefinitionId")))
                    : throw Invalid("resource scope");
            case "group":
                Fields(e, "kind", "groupId", "accessId");
                return new GroupScope(Guid(e.GetProperty("groupId")),
                    Enum(e.GetProperty("accessId"), "member", "owner") == "owner" ? GroupAccess.Owner : GroupAccess.Member);
            default:
                Fields(e, "kind", "servicePrincipalId", "appRoleId");
                return new AppRoleScope(Guid(e.GetProperty("servicePrincipalId")), Guid(e.GetProperty("appRoleId")));
        }
    }

    private static WireProfile Profile(JsonElement e)
    {
        Fields(e, "id", "name", "pinned", "entries");
        var name = Text(e.GetProperty("name"), 256);
        if (name.Trim().Length == 0)
        {
            throw Invalid("profile name");
        }

        return new WireProfile(System.Guid.Parse(Guid(e.GetProperty("id"))), name, Bool(e.GetProperty("pinned")),
            [.. Array(e.GetProperty("entries"), 1).Select(Key)]);
    }

    private static WirePreferences Preferences(JsonElement e)
    {
        Fields(e, "hideNotificationDetails", "personalClientId");
        var hide = e.GetProperty("hideNotificationDetails");
        var client = e.GetProperty("personalClientId");
        return new WirePreferences(
            hide.ValueKind == JsonValueKind.Null ? null : Bool(hide),
            client.ValueKind == JsonValueKind.Null ? null : Guid(client));
    }

    /// <summary>
    /// An ARM scope as the providers write it: root, a management group path, or a subscription
    /// (by GUID) path. No URL, no traversal, no escapes, no empty segment; spelling is kept as is.
    /// Same rule as the macOS reader.
    /// </summary>
    public static bool IsResourceScope(string scope)
    {
        if (scope == "/")
        {
            return true;
        }

        if (!SafePath(scope))
        {
            return false;
        }

        var segments = scope.Split('/');
        return segments[1].ToLowerInvariant() switch
        {
            "subscriptions" => segments.Length >= 3 && System.Guid.TryParse(segments[2], out _),
            "providers" => segments.Length >= 3,
            _ => false,
        };
    }

    /// <summary>An Entra directory scope: the root, an object id, or an administrative unit.</summary>
    public static bool IsDirectoryScope(string scope)
    {
        var segments = scope.Split('/');
        return scope == "/"
            || (segments.Length == 2 && segments[0].Length == 0 && System.Guid.TryParse(segments[1], out _))
            || (segments.Length == 3 && segments[0].Length == 0 && segments[1] == "administrativeUnits" && System.Guid.TryParse(segments[2], out _));
    }

    private static bool SafePath(string path) =>
        path.Length > 1 && path[0] == '/' && !path.EndsWith('/')
        && path.IndexOfAny([':', '\\', '?', '#', '%']) < 0 && !path.Any(char.IsControl)
        && path.Split('/').Skip(1).All(s => s.Length > 0 && s != "." && s != "..");

    /// <summary>Uniqueness and references, all checked before anything is planned or written.</summary>
    private static void CheckReferences(ConfigurationV1 config)
    {
        var accounts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var account in config.Accounts)
        {
            if (!accounts.Add(account.HomeAccountId))
            {
                throw Invalid("duplicate account");
            }
        }

        var pairs = new HashSet<TenantKey>();
        foreach (var tenant in config.Tenants)
        {
            if (!accounts.Contains(tenant.Account))
            {
                throw Broken();
            }

            if (!pairs.Add(tenant.Key))
            {
                throw Invalid("duplicate tenant");
            }
        }

        var manual = new HashSet<RoleKey>();
        foreach (var role in config.ManualRoles)
        {
            if (!pairs.Contains(role.Key.TenantKey))
            {
                throw Broken();
            }

            if (!manual.Add(role.Key))
            {
                throw Invalid("duplicate manual role");
            }
        }

        var ids = new HashSet<Guid>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in config.Profiles)
        {
            if (!ids.Add(profile.Id) || !names.Add(ImportPlan.Normalized(profile.Name)))
            {
                throw Invalid("duplicate profile");
            }

            if (profile.Entries.Any(e => !pairs.Contains(e.TenantKey)))
            {
                throw Broken();
            }

            if (profile.Entries.Distinct().Count() != profile.Entries.Count)
            {
                throw Invalid("duplicate profile entry");
            }
        }
    }

    private static ConfigurationException Broken() => new(TransferError.BrokenReference, "broken reference");
}

/// <summary>Writes a v1 file: fields in schema order, two-space indent, literal non-ASCII, trailing LF.</summary>
public static class ConfigurationWriter
{
    public static byte[] Write(ConfigurationV1 config)
    {
        ArgumentNullException.ThrowIfNull(config);
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("format", ConfigurationV1.Format);
            w.WriteNumber("version", ConfigurationV1.Version);
            w.WriteString("exportedAt", config.ExportedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            w.WriteString("platform", config.Platform);
            w.WriteStartArray("accounts");
            foreach (var a in config.Accounts)
            {
                w.WriteStartObject();
                w.WriteString("homeAccountId", a.HomeAccountId);
                w.WriteString("homeTenantId", a.HomeTenantId);
                w.WriteString("upn", a.Upn);
                w.WriteStartObject("method");
                w.WriteString("kind", Kind(a.Method.Kind));
                if (a.Method.ClientId is { } clientId)
                {
                    w.WriteString("clientId", clientId);
                }

                w.WriteEndObject();
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteStartArray("tenants");
            foreach (var t in config.Tenants)
            {
                w.WriteStartObject();
                w.WriteString("account", t.Account);
                w.WriteString("tenantId", t.TenantId);
                w.WriteString("displayName", t.DisplayName);
                w.WriteString("discoveryMode", t.DiscoveryMode == DiscoveryMode.ManualRoles ? "manualRoles" : "automatic");
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteStartArray("manualRoles");
            foreach (var m in config.ManualRoles)
            {
                w.WriteStartObject();
                w.WritePropertyName("key");
                Key(w, m.Key);
                w.WriteString("displayName", m.DisplayName);
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteStartArray("profiles");
            foreach (var p in config.Profiles)
            {
                w.WriteStartObject();
                w.WriteString("id", p.Id.ToString("D"));
                w.WriteString("name", p.Name);
                w.WriteBoolean("pinned", p.Pinned);
                w.WriteStartArray("entries");
                foreach (var e in p.Entries)
                {
                    Key(w, e);
                }

                w.WriteEndArray();
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteStartObject("preferences");
            if (config.Preferences.HideNotificationDetails is { } hide)
            {
                w.WriteBoolean("hideNotificationDetails", hide);
            }
            else
            {
                w.WriteNull("hideNotificationDetails");
            }

            if (config.Preferences.PersonalClientId is { } personal)
            {
                w.WriteString("personalClientId", personal);
            }
            else
            {
                w.WriteNull("personalClientId");
            }

            w.WriteEndObject();
            w.WriteEndObject();
        }

        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }

    public static string Kind(WireMethodKind kind) => kind switch
    {
        WireMethodKind.PinnedApp => "pinnedApp",
        WireMethodKind.Custom => "custom",
        WireMethodKind.AzureCLI => "azureCLI",
        WireMethodKind.AzurePowerShell => "azurePowerShell",
        _ => "ownApp",
    };

    private static void Key(Utf8JsonWriter w, RoleKey key)
    {
        w.WriteStartObject();
        w.WriteString("account", key.IdentityId);
        w.WriteString("tenantId", key.TenantId);
        w.WriteStartObject("scope");
        switch (key.Scope)
        {
            case EntraDirectoryScope e:
                w.WriteString("kind", "entraDirectory");
                w.WriteString("roleDefinitionId", e.RoleDefinitionId);
                w.WriteString("directoryScopeId", e.DirectoryScopeId);
                break;
            case AzureResourceScope a:
                w.WriteString("kind", "azureResource");
                w.WriteString("scope", a.Scope);
                w.WriteString("roleDefinitionId", a.RoleDefinitionId);
                break;
            case GroupScope g:
                w.WriteString("kind", "group");
                w.WriteString("groupId", g.GroupId);
                w.WriteString("accessId", g.AccessId == GroupAccess.Owner ? "owner" : "member");
                break;
            case AppRoleScope r:
                w.WriteString("kind", "appRole");
                w.WriteString("servicePrincipalId", r.ServicePrincipalId);
                w.WriteString("appRoleId", r.AppRoleId);
                break;
        }

        w.WriteEndObject();
        w.WriteEndObject();
    }
}
