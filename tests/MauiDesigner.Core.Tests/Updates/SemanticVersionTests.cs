using MauiDesigner.Core.Updates;

namespace MauiDesigner.Core.Tests.Updates;

public sealed class SemanticVersionTests
{
    [Theory]
    [InlineData("0.2.0", 0, 2, 0, "", null)]
    [InlineData("1.10.300", 1, 10, 300, "", null)]
    [InlineData("0.2.0-beta.1", 0, 2, 0, "beta.1", null)]
    [InlineData("1.0.0-x-y.0.z--", 1, 0, 0, "x-y.0.z--", null)]
    [InlineData("0.2.0+3f2c1a9", 0, 2, 0, "", "3f2c1a9")]
    [InlineData("0.0.0-dev+0123.abc", 0, 0, 0, "dev", "0123.abc")]
    public void Valid_versions_are_read(string text, int major, int minor, int patch, string preRelease, string? build)
    {
        SemanticVersion version = SemanticVersion.Parse(text);

        Assert.Equal((major, minor, patch), (version.Major, version.Minor, version.Patch));
        Assert.Equal(preRelease, string.Join('.', version.PreRelease));
        Assert.Equal(preRelease.Length > 0, version.IsPreRelease);
        Assert.Equal(build, version.Build);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1.0")]
    [InlineData("1.0.0.0")]
    [InlineData("v1.0.0")]
    [InlineData(" 1.0.0")]
    [InlineData("01.0.0")]
    [InlineData("1.0.00")]
    [InlineData("1.0.0-")]
    [InlineData("1.0.0-beta..1")]
    [InlineData("1.0.0-beta.01")]
    [InlineData("1.0.0-beta_1")]
    [InlineData("1.0.0+")]
    [InlineData("1.0.0+a..b")]
    [InlineData("-1.0.0")]
    [InlineData("99999999999.0.0")]
    public void Invalid_versions_are_refused(string? text)
    {
        Assert.False(SemanticVersion.TryParse(text, out _));
        if (text is not null)
        {
            Assert.Throws<FormatException>(() => SemanticVersion.Parse(text));
        }
    }

    [Fact]
    public void Versions_follow_the_specification_precedence()
    {
        // SemVer 2.0, section 11, plus the numeric parts and long numeric identifiers.
        string[] ascending =
        [
            "0.9.9", "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta", "1.0.0-beta.2",
            "1.0.0-beta.11", "1.0.0-beta.99999999999999999999", "1.0.0-rc.1", "1.0.0", "1.0.1", "1.2.0", "1.10.0", "2.0.0"
        ];
        SemanticVersion[] versions = ascending.Select(SemanticVersion.Parse).ToArray();

        for (int lower = 0; lower < versions.Length; lower++)
        {
            for (int higher = lower + 1; higher < versions.Length; higher++)
            {
                Assert.True(versions[lower] < versions[higher], $"{versions[lower]} < {versions[higher]}");
                Assert.True(versions[higher] > versions[lower], $"{versions[higher]} > {versions[lower]}");
                Assert.NotEqual(versions[lower], versions[higher]);
            }
        }
    }

    [Fact]
    public void Build_metadata_has_no_part_in_precedence_or_text()
    {
        SemanticVersion stamped = SemanticVersion.Parse("0.2.0-beta.1+3f2c1a9");
        SemanticVersion plain = SemanticVersion.Parse("0.2.0-beta.1");

        Assert.True(stamped == plain);
        Assert.Equal(plain.GetHashCode(), stamped.GetHashCode());
        Assert.Equal("0.2.0-beta.1", stamped.ToString());
        Assert.Equal("0.2.0", stamped.CoreVersion);
    }
}
