using ApiKeyManagement.KeyLifecycle.Signatures;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Signatures;

public class StructuredFieldsTests
{
    [Fact]
    public void ParsesInnerListsWithParameters()
    {
        StructuredFields.TryParseDictionary(
                """sig1=("@method" "content-type");created=12;nonce="a\"b\\c";flag, other=:AQID:;x=tok/1, n=-1.5""",
                out var members)
            .Should().BeTrue();

        members.Select(m => m.Key).Should().Equal("sig1", "other", "n");
        var sig1 = members[0].Value;
        sig1.Items!.Select(i => i.Value).Should().Equal("@method", "content-type");
        sig1.Parameters.Select(p => p.Key).Should().Equal("created", "nonce", "flag");
        sig1.Parameters.Select(p => p.Value).Should().Equal(12L, "a\"b\\c", true);
        members[1].Value.Value.Should().BeEquivalentTo(new byte[] { 1, 2, 3 });
        members[1].Value.Parameters.Single().Value.Should().Be(new SfToken("tok/1"));
        members[2].Value.Value.Should().Be(-1.5m);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyFieldIsAnEmptyDictionary(string input)
    {
        StructuredFields.TryParseDictionary(input, out var members).Should().BeTrue();
        members.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Sig1=1")]
    [InlineData("1sig=1")]
    [InlineData("a=1,")]
    [InlineData("a=1 b=2")]
    [InlineData("a=1;;b")]
    [InlineData("a=(\"x\"")]
    [InlineData("a=(\"x\"\"y\")")]
    [InlineData("a=((\"x\"))")]
    [InlineData("a=\"x")]
    [InlineData("a=\"\\n\"")]
    [InlineData("a=\"é\"")]
    [InlineData("a=\"\t\"")]
    [InlineData("a=:AQID")]
    [InlineData("a=:AQ ID:")]
    [InlineData("a=:A=ID:")]
    [InlineData("a=:A:")]
    [InlineData("a=?2")]
    [InlineData("a=-")]
    [InlineData("a=1.")]
    [InlineData("a=1.2345")]
    [InlineData("a=1234567890123456")]
    [InlineData("a=1234567890123.1")]
    [InlineData("a=@")]
    [InlineData("a=1\n")]
    [InlineData("\ta=1")]
    // 重複鍵：RFC 8941 以後者覆蓋，這裡一律拒絕以免兩邊解讀不同。
    [InlineData("a=1, a=2")]
    [InlineData("a=(\"x\");p=1;p=2")]
    [InlineData("a=(\"x\";p;p)")]
    public void RejectsMalformedInput(string input)
        => StructuredFields.TryParseDictionary(input, out _).Should().BeFalse();

    [Fact]
    public void RejectsNullAndOversizedInput()
    {
        StructuredFields.TryParseDictionary(null, out _).Should().BeFalse();

        var fits = "a=\"" + new string('x', StructuredFields.MaxLength - 4) + "\"";
        StructuredFields.TryParseDictionary(fits, out _).Should().BeTrue();
        StructuredFields.TryParseDictionary(fits + " ", out _).Should().BeFalse();
    }

    [Fact]
    public void NeverThrows_OnRandomOrMutatedInput()
    {
        var random = new Random(8941);
        const string alphabet = "abz019=,;:()\"\\?*-. \t\n\u0000é+/@_";
        var seed = """sig1=("@method");created=1;keyid="k";tag="t", b=:AQID:""";

        for (var i = 0; i < 20_000; i++)
        {
            var noise = new string([.. Enumerable.Range(0, random.Next(0, 60))
                .Select(_ => alphabet[random.Next(alphabet.Length)])]);
            var at = random.Next(seed.Length);
            var mutated = seed[..at] + noise[..Math.Min(noise.Length, 4)] + seed[(at + random.Next(seed.Length - at))..];

            var act = () =>
            {
                _ = StructuredFields.TryParseDictionary(noise, out _);
                _ = StructuredFields.TryParseDictionary(mutated, out _);
            };
            act.Should().NotThrow();
        }
    }
}
