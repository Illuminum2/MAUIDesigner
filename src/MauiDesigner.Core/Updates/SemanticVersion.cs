using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace MauiDesigner.Core.Updates;

/// <summary>
/// A Semantic Versioning 2.0 version (https://semver.org), compared by precedence. Build
/// metadata is kept in <see cref="Build"/> but has no part in comparisons, equality or
/// <see cref="ToString"/>.
/// </summary>
public sealed class SemanticVersion : IComparable<SemanticVersion>, IEquatable<SemanticVersion>
{
    private SemanticVersion(int major, int minor, int patch, IReadOnlyList<string> preRelease, string? build)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        PreRelease = preRelease;
        Build = build;
    }

    public int Major { get; }

    public int Minor { get; }

    public int Patch { get; }

    /// <summary>The dot-separated pre-release identifiers (<c>beta</c>, <c>1</c> of <c>1.0.0-beta.1</c>); empty for a release.</summary>
    public IReadOnlyList<string> PreRelease { get; }

    /// <summary>The build metadata after <c>+</c>, such as a commit hash, or null.</summary>
    public string? Build { get; }

    public bool IsPreRelease => PreRelease.Count > 0;

    /// <summary><c>MAJOR.MINOR.PATCH</c>, without pre-release and build.</summary>
    public string CoreVersion => $"{Major}.{Minor}.{Patch}";

    /// <exception cref="FormatException"><paramref name="text"/> is not a SemVer 2.0 version.</exception>
    public static SemanticVersion Parse(string text) =>
        TryParse(text, out SemanticVersion? version)
            ? version
            : throw new FormatException($"'{text}' is not a semantic version (MAJOR.MINOR.PATCH[-pre-release][+build]).");

    /// <summary>Reads a version exactly as SemVer 2.0 writes it: no leading <c>v</c>, no leading zeros, no whitespace.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out SemanticVersion? version)
    {
        version = null;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        string? build = null;
        int plus = text.IndexOf('+');
        if (plus >= 0)
        {
            build = text[(plus + 1)..];
            if (!build.Split('.').All(IsIdentifier))
            {
                return false;
            }

            text = text[..plus];
        }

        string[] preRelease = [];
        int dash = text.IndexOf('-');
        if (dash >= 0)
        {
            preRelease = text[(dash + 1)..].Split('.');
            if (!preRelease.All(identifier => IsIdentifier(identifier) && (!IsNumeric(identifier) || IsNumber(identifier))))
            {
                return false;
            }

            text = text[..dash];
        }

        string[] core = text.Split('.');
        if (core.Length != 3 ||
            !TryParseNumber(core[0], out int major) ||
            !TryParseNumber(core[1], out int minor) ||
            !TryParseNumber(core[2], out int patch))
        {
            return false;
        }

        version = new SemanticVersion(major, minor, patch, preRelease, build);
        return true;
    }

    /// <summary>SemVer 2.0 precedence (section 11).</summary>
    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        int compared = Major.CompareTo(other.Major);
        if (compared == 0)
        {
            compared = Minor.CompareTo(other.Minor);
        }

        if (compared == 0)
        {
            compared = Patch.CompareTo(other.Patch);
        }

        return compared != 0 ? compared : ComparePreRelease(PreRelease, other.PreRelease);
    }

    public bool Equals(SemanticVersion? other) => CompareTo(other) == 0;

    public override bool Equals(object? obj) => obj is SemanticVersion other && Equals(other);

    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);

    /// <summary><c>MAJOR.MINOR.PATCH[-pre-release]</c>, without the build metadata.</summary>
    public override string ToString() => IsPreRelease ? $"{CoreVersion}-{string.Join('.', PreRelease)}" : CoreVersion;

    public static bool operator ==(SemanticVersion? left, SemanticVersion? right) => left?.Equals(right) ?? right is null;

    public static bool operator !=(SemanticVersion? left, SemanticVersion? right) => !(left == right);

    public static bool operator <(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) >= 0;

    // A release ranks above its pre-releases; otherwise identifiers compare left to right,
    // numbers numerically and below text, and a longer list wins a tie.
    private static int ComparePreRelease(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        if (left.Count == 0 || right.Count == 0)
        {
            return right.Count.CompareTo(left.Count);
        }

        for (int index = 0; index < Math.Min(left.Count, right.Count); index++)
        {
            int compared = (IsNumeric(left[index]), IsNumeric(right[index])) switch
            {
                (true, true) => CompareNumbers(left[index], right[index]),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.CompareOrdinal(left[index], right[index])
            };
            if (compared != 0)
            {
                return compared;
            }
        }

        return left.Count.CompareTo(right.Count);
    }

    // Numeric pre-release identifiers have no size limit, so they compare as digit strings.
    private static int CompareNumbers(string left, string right) =>
        left.Length != right.Length ? left.Length.CompareTo(right.Length) : string.CompareOrdinal(left, right);

    private static bool TryParseNumber(string text, out int value)
    {
        value = 0;
        return IsNumber(text) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    // Digits without a leading zero (except 0 itself).
    private static bool IsNumber(string text) => IsNumeric(text) && (text.Length == 1 || text[0] != '0');

    private static bool IsNumeric(string text) => text.Length > 0 && text.All(char.IsAsciiDigit);

    private static bool IsIdentifier(string text) =>
        text.Length > 0 && text.All(character => char.IsAsciiLetterOrDigit(character) || character == '-');
}
