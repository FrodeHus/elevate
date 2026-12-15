using System.Text.Json;
using Elevate.Core.Auth;
using FluentAssertions;

namespace Elevate.Core.Tests;

/// <summary>Port of the Swift <c>AccessTokenClaimsTests</c>.</summary>
public class AccessTokenClaimsTests
{
    /// <summary>A JWT-shaped token whose <c>scp</c> claim carries the given space-separated scopes.</summary>
    private static string Token(string? scp)
    {
        var payload = new Dictionary<string, string> { ["aud"] = "https://graph.microsoft.com", ["tid"] = "t" };
        if (scp is not null)
        {
            payload["scp"] = scp;
        }

        var body = JsonSerializer.SerializeToUtf8Bytes(payload);
        var b64 = Convert.ToBase64String(body).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        return $"eyJhbGciOiJub25lIn0.{b64}.sig";
    }

    [Fact]
    public void EntitlementScopeSetHoldsOneUserConsentableScope()
    {
        Scopes.EntitlementAll.Should().Equal("https://graph.microsoft.com/EntitlementMgmt-SubjectAccess.ReadWrite");
        Scopes.EntitlementClaim.Should().Be("EntitlementMgmt-SubjectAccess.ReadWrite");
    }

    [Fact]
    public void ReadsExpiryFromExpClaim()
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, long> { ["exp"] = 1_700_000_000 });
        var b64 = Convert.ToBase64String(body).Replace('+', '-').Replace('/', '_').TrimEnd('=');

        AccessTokenClaims.Expiry($"eyJhbGciOiJub25lIn0.{b64}.sig")
            .Should().Be(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000));
        AccessTokenClaims.Expiry("not-a-jwt").Should().BeNull();
        AccessTokenClaims.Expiry(Token(null)).Should().BeNull();
    }
}
