using ApiKeyManagement.AccessPolicy.Domain;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Parsing rules that no .feature scenario exercises individually.</summary>
public class CidrRangeTests
{
    [Theory]
    [InlineData("192.168.1.0/24", "192.168.1.0/24")]
    [InlineData("203.0.113.42", "203.0.113.42/32")]
    [InlineData("2001:DB8::/32", "2001:db8::/32")]
    [InlineData("2001:db8::1", "2001:db8::1/128")]
    public void Parse_ValidEntry_IsNormalised(string input, string expected)
        => CidrRange.Parse(input).Value.Value.Should().Be(expected);

    [Theory]
    [InlineData("0.0.0.0/0")]
    [InlineData("::/0")]
    public void Parse_Wildcard_IsForbidden(string input)
        => CidrRange.Parse(input).Error.Code.Should().Be("WILDCARD_CIDR_FORBIDDEN");

    [Theory]
    [InlineData("")]
    [InlineData("192.168.1.1/24")] // host bits
    [InlineData("10.0.0.0/7")]
    [InlineData("10.0.0.0/33")]
    [InlineData("2001::/15")]
    [InlineData("10.1/16")]
    [InlineData("010.0.0.0/8")]
    [InlineData("192.168.1.0/")]
    [InlineData("192.168.1.0/24/1")]
    [InlineData("::ffff:192.168.1.1")]
    public void Parse_InvalidEntry_IsRejected(string input)
        => CidrRange.Parse(input).Error.Code.Should().Be("VALIDATION_ERROR:cidr_invalid");
}
