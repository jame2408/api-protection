using ApiKeyManagement.Infrastructure.Security;
using AwesomeAssertions;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>
/// Unit-style tests for the ADR-017 key hasher — no DI container needed, construct directly.
/// </summary>
public class HmacApiKeyHasherTests
{
    private const string ValidPepperBase64 = "ZGV2ZWxvcG1lbnQtb25seS1wZXBwZXItMzJieXRlcyE="; // 32 bytes
    private const string OtherValidPepperBase64 = "ZnVuY3Rpb25hbC10ZXN0LXBlcHBlci0zMmJ5dGVzISE="; // 32 bytes

    private static HmacApiKeyHasher CreateHasher(string pepperBase64, string? previous = null)
        => new(Options.Create(new ApiKeyHashingOptions { Pepper = pepperBase64, PreviousPepper = previous }));

    [Fact]
    public void ComputeHash_SameInputSamePepper_IsDeterministic()
    {
        var hasher = CreateHasher(ValidPepperBase64);

        var first = hasher.ComputeHash("apk_tena_prod_abcdef1234567890_abcd");
        var second = hasher.ComputeHash("apk_tena_prod_abcdef1234567890_abcd");

        first.Should().Be(second);
    }

    [Fact]
    public void ComputeHash_DifferentPepper_ProducesDifferentOutput()
    {
        var hasherA = CreateHasher(ValidPepperBase64);
        var hasherB = CreateHasher(OtherValidPepperBase64);

        var rawKey = "apk_tena_prod_abcdef1234567890_abcd";

        hasherA.ComputeHash(rawKey).Should().NotBe(hasherB.ComputeHash(rawKey));
    }

    [Fact]
    public void ComputeHash_Output_IsBase64Of32Bytes()
    {
        var hasher = CreateHasher(ValidPepperBase64);

        var hash = hasher.ComputeHash("apk_tena_prod_abcdef1234567890_abcd");

        Convert.FromBase64String(hash).Length.Should().Be(32);
    }

    [Fact]
    public void Constructor_PepperNotBase64_ThrowsInvalidOperationException()
    {
        var act = () => CreateHasher("not-valid-base64!!!");

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Constructor_PepperShorterThan32Bytes_ThrowsInvalidOperationException()
    {
        // Valid Base64, decodes to fewer than 32 bytes.
        var shortPepper = Convert.ToBase64String("too-short"u8.ToArray());

        var act = () => CreateHasher(shortPepper);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void WithoutAPreviousPepper_ThereIsNoSecondHash_AndNothingIsAllocated()
    {
        var hasher = CreateHasher(ValidPepperBase64);
        const string rawKey = "apk_tena_prod_abcdef1234567890_abcd";
        hasher.ComputePreviousHash(rawKey);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var previous = hasher.ComputePreviousHash(rawKey);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        previous.Should().BeNull();
        allocated.Should().Be(0);
        hasher.HasPreviousPepper.Should().BeFalse();
    }

    [Fact]
    public void ThePreviousHash_IsWhatThePreviousPepperProducedAsCurrent()
    {
        var rotated = CreateHasher(OtherValidPepperBase64, ValidPepperBase64);
        const string rawKey = "apk_tena_prod_abcdef1234567890_abcd";

        rotated.ComputePreviousHash(rawKey).Should().Be(CreateHasher(ValidPepperBase64).ComputeHash(rawKey));
        rotated.ComputeHash(rawKey).Should().Be(CreateHasher(OtherValidPepperBase64).ComputeHash(rawKey));
    }

    [Fact]
    public void ThePepperVersion_TellsPeppersApartWithoutRevealingThem()
    {
        var version = CreateHasher(ValidPepperBase64).PepperVersion;

        version.Should().MatchRegex("^[0-9a-f]{16}$")
            .And.Be(CreateHasher(ValidPepperBase64, OtherValidPepperBase64).PepperVersion)
            .And.NotBe(CreateHasher(OtherValidPepperBase64).PepperVersion);
        var pepper = Convert.FromBase64String(ValidPepperBase64);
        Convert.ToHexStringLower(pepper).Should().NotContain(version);
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(pepper)).Should().NotStartWith(version);
    }
}
