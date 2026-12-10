using System.Collections.Immutable;
using System.Text;

namespace MauiDesigner.Core.Xaml;

/// <summary>
/// A XAML markup extension in attribute syntax, such as
/// <c>{Binding Name, Mode=TwoWay, StringFormat='{0:F2}'}</c>, parsed and printed the way MAUI's
/// XAML parser reads it: arguments are separated by commas, a value may be quoted with
/// <c>'</c> or <c>"</c>, a backslash escapes the next character, and a value starting with
/// <c>{</c> is a nested extension. Printing quotes only the values that need it, so an
/// argument list the user wrote survives a parse and print unchanged apart from whitespace.
/// </summary>
public sealed record MarkupExtension
{
    public MarkupExtension(string name, ImmutableArray<MarkupArgument> arguments = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        Arguments = arguments.IsDefault ? [] : arguments;
    }

    /// <summary>The extension's name as written, e.g. <c>Binding</c> or <c>x:Type</c>.</summary>
    public string Name { get; }

    /// <summary>The arguments in source order; positional ones have no name.</summary>
    public ImmutableArray<MarkupArgument> Arguments { get; }

    /// <summary>
    /// Parses <paramref name="text"/>, or returns <c>false</c> when it is not a markup extension:
    /// a literal, a <c>{}</c>-escaped literal, or malformed markup.
    /// </summary>
    public static bool TryParse(string? text, out MarkupExtension? extension)
    {
        extension = null;
        if (text is null)
        {
            return false;
        }

        var parser = new Parser(text.Trim());
        if (!parser.TryParseExtension(out MarkupExtension? parsed) || !parser.AtEnd)
        {
            return false;
        }

        extension = parsed;
        return true;
    }

    /// <summary>The positional argument at <paramref name="index"/> among the positional ones.</summary>
    public MarkupValue? Positional(int index) =>
        Arguments.Where(argument => argument.Name is null).Select(argument => argument.Value).ElementAtOrDefault(index);

    /// <summary>The value of the named argument <paramref name="name"/>.</summary>
    public MarkupValue? Named(string name) =>
        Arguments.FirstOrDefault(argument => argument.Name == name)?.Value;

    /// <summary>
    /// Sets the named argument <paramref name="name"/> in place, appends it when it is new,
    /// or removes it when <paramref name="value"/> is <c>null</c>.
    /// </summary>
    public MarkupExtension WithNamed(string name, MarkupValue? value)
    {
        int index = IndexOf(argument => argument.Name == name);
        ImmutableArray<MarkupArgument> arguments = (index, value) switch
        {
            (< 0, null) => Arguments,
            (< 0, _) => Arguments.Add(new MarkupArgument(name, value)),
            (_, null) => Arguments.RemoveAt(index),
            _ => Arguments.SetItem(index, new MarkupArgument(name, value))
        };
        return new MarkupExtension(Name, arguments);
    }

    /// <summary>Replaces the first positional argument, or inserts it before the named ones.</summary>
    public MarkupExtension WithFirstPositional(MarkupValue value)
    {
        int index = IndexOf(argument => argument.Name is null);
        return new MarkupExtension(
            Name,
            index < 0
                ? Arguments.Insert(0, new MarkupArgument(null, value))
                : Arguments.SetItem(index, new MarkupArgument(null, value)));
    }

    public bool Equals(MarkupExtension? other) =>
        other is not null && Name == other.Name && Arguments.SequenceEqual(other.Arguments);

    public override int GetHashCode() => HashCode.Combine(Name, Arguments.Length);

    public override string ToString()
    {
        var builder = new StringBuilder("{").Append(Name);
        for (int index = 0; index < Arguments.Length; index++)
        {
            builder.Append(index == 0 ? " " : ", ");
            MarkupArgument argument = Arguments[index];
            if (argument.Name is not null)
            {
                builder.Append(argument.Name).Append('=');
            }

            builder.Append(argument.Value);
        }

        return builder.Append('}').ToString();
    }

    private int IndexOf(Func<MarkupArgument, bool> predicate)
    {
        for (int index = 0; index < Arguments.Length; index++)
        {
            if (predicate(Arguments[index]))
            {
                return index;
            }
        }

        return -1;
    }

    private sealed class Parser(string text)
    {
        private int _position;

        public bool AtEnd
        {
            get
            {
                SkipWhitespace();
                return _position == text.Length;
            }
        }

        public bool TryParseExtension(out MarkupExtension? extension)
        {
            extension = null;
            SkipWhitespace();
            if (!Take('{') || Peek() == '}')
            {
                // "{}" escapes a literal that starts with a brace.
                return false;
            }

            int nameStart = _position;
            while (_position < text.Length && !char.IsWhiteSpace(text[_position]) && text[_position] is not ('}' or ','))
            {
                _position++;
            }

            string name = text[nameStart.._position];
            if (name.Length == 0)
            {
                return false;
            }

            var arguments = ImmutableArray.CreateBuilder<MarkupArgument>();
            SkipWhitespace();
            while (!Take('}'))
            {
                if (_position == text.Length ||
                    (arguments.Count > 0 && !Take(',')) ||
                    !TryParseArgument(out MarkupArgument? argument))
                {
                    return false;
                }

                arguments.Add(argument!);
                SkipWhitespace();
            }

            extension = new MarkupExtension(name, arguments.ToImmutable());
            return true;
        }

        private bool TryParseArgument(out MarkupArgument? argument)
        {
            argument = null;
            if (!TryParseValue(out MarkupValue? first))
            {
                return false;
            }

            SkipWhitespace();
            if (!Take('='))
            {
                argument = new MarkupArgument(null, first!);
                return true;
            }

            if (first!.Text is not { Length: > 0 } name || !TryParseValue(out MarkupValue? value))
            {
                return false;
            }

            argument = new MarkupArgument(name, value!);
            return true;
        }

        private bool TryParseValue(out MarkupValue? value)
        {
            value = null;
            SkipWhitespace();
            if (Peek() == '{')
            {
                if (!TryParseExtension(out MarkupExtension? nested))
                {
                    return false;
                }

                value = MarkupValue.Of(nested!);
                return true;
            }

            var piece = new StringBuilder();
            char quote = '\0';
            bool quoted = false;
            int unquotedEnd = 0;
            while (_position < text.Length)
            {
                char current = text[_position];
                if (quote == '\0' && current is ',' or '}' or '=')
                {
                    break;
                }

                _position++;
                if (current is '\'' or '"' && (quote == '\0' || quote == current))
                {
                    quoted = true;
                    quote = quote == '\0' ? current : '\0';
                    unquotedEnd = piece.Length;
                    continue;
                }

                if (current == '\\' && _position < text.Length)
                {
                    current = text[_position++];
                }

                piece.Append(current);
                if (quote != '\0' || !char.IsWhiteSpace(current))
                {
                    unquotedEnd = piece.Length;
                }
            }

            if (quote != '\0')
            {
                return false;
            }

            // Whitespace after an unquoted value separates it from the next comma.
            value = MarkupValue.Of(quoted ? piece.ToString(0, unquotedEnd) : piece.ToString().TrimEnd());
            return true;
        }

        private void SkipWhitespace()
        {
            while (_position < text.Length && char.IsWhiteSpace(text[_position]))
            {
                _position++;
            }
        }

        private char Peek() => _position < text.Length ? text[_position] : '\0';

        private bool Take(char expected)
        {
            if (Peek() != expected)
            {
                return false;
            }

            _position++;
            return true;
        }
    }
}

/// <summary>A named (<c>Mode=TwoWay</c>) or positional (<c>Name</c>) argument of a markup extension.</summary>
public sealed record MarkupArgument(string? Name, MarkupValue Value);

/// <summary>An argument value: text, or a nested markup extension.</summary>
public sealed record MarkupValue
{
    private MarkupValue(string? text, MarkupExtension? extension)
    {
        Text = text;
        Extension = extension;
    }

    /// <summary>The unquoted, unescaped text; <c>null</c> for a nested extension.</summary>
    public string? Text { get; }

    public MarkupExtension? Extension { get; }

    public static MarkupValue Of(string text) => new(text ?? throw new ArgumentNullException(nameof(text)), null);

    public static MarkupValue Of(MarkupExtension extension) =>
        new(null, extension ?? throw new ArgumentNullException(nameof(extension)));

    public override string ToString()
    {
        if (Extension is not null)
        {
            return Extension.ToString();
        }

        string text = Text!;
        bool needsQuotes = text.Length == 0 ||
            char.IsWhiteSpace(text[0]) ||
            char.IsWhiteSpace(text[^1]) ||
            text.AsSpan().IndexOfAny(",{}='\"\\") >= 0;
        return needsQuotes
            ? $"'{text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal)}'"
            : text;
    }
}
