namespace Cfgedit.Core.Schema;

// The URI and email formats: RFC 3986 (uri, uri-reference) and RFC 5321 section 4.1.2 with RFC 5322 section 3.2.4 (email).
internal static partial class FormatChecks
{
    // RFC 3986 section 3: an absolute URI, which must have a scheme. Fragment and query are part of it.
    private static bool IsUri(string value) => IsReference(value, requireScheme: true);

    // RFC 3986 section 4.1: a URI or a relative reference.
    private static bool IsUriReference(string value) => IsReference(value, requireScheme: false);

    // The scheme, RFC 3986 section 3.1: ALPHA *( ALPHA / DIGIT / "+" / "-" / "." ), then ":". Returns the index after the colon, or -1.
    private static int ReadScheme(string value)
    {
        if (value.Length == 0 || !IsAsciiLetter(value[0]))
        {
            return -1;
        }

        int index = 1;
        while (index < value.Length && (IsAsciiLetter(value[index]) || IsAsciiDigit(value[index]) || value[index] is '+' or '-' or '.'))
        {
            index++;
        }

        return index < value.Length && value[index] == ':' ? index + 1 : -1;
    }

    private static bool IsReference(string value, bool requireScheme)
    {
        int index = 0;
        int afterScheme = ReadScheme(value);
        bool hasScheme = afterScheme >= 0;
        if (hasScheme)
        {
            index = afterScheme;
        }
        else if (requireScheme)
        {
            return false;
        }

        if (!ReadHierPart(value, ref index, hasScheme))
        {
            return false;
        }

        if (index < value.Length && value[index] == '?')
        {
            index++;
            if (!SkipRun(value, ref index, IsQueryOrFragmentCharacter))
            {
                return false;
            }
        }

        if (index < value.Length && value[index] == '#')
        {
            index++;
            if (!SkipRun(value, ref index, IsQueryOrFragmentCharacter))
            {
                return false;
            }
        }

        return index == value.Length;
    }

    // hier-part (with a scheme) or relative-part (without): an authority and an absolute path, an absolute path, a rootless path, or a path
    // with no scheme in its first segment.
    private static bool ReadHierPart(string value, ref int index, bool hasScheme)
    {
        if (index + 1 < value.Length && value[index] == '/' && value[index + 1] == '/')
        {
            index += 2;
            return ReadAuthority(value, ref index) && SkipRun(value, ref index, IsPathCharacter);
        }

        if (!hasScheme)
        {
            // A relative reference's first segment may not contain a colon, or it would read as a scheme.
            int segmentEnd = index;
            while (segmentEnd < value.Length && value[segmentEnd] is not ('/' or '?' or '#'))
            {
                segmentEnd++;
            }

            if (value.AsSpan(index, segmentEnd - index).Contains(':'))
            {
                return false;
            }
        }

        return SkipRun(value, ref index, IsPathCharacter);
    }

    // authority = [ userinfo "@" ] host [ ":" port ], read up to the first "/", "?" or "#".
    private static bool ReadAuthority(string value, ref int index)
    {
        int end = index;
        while (end < value.Length && value[end] is not ('/' or '?' or '#'))
        {
            end++;
        }

        string authority = value[index..end];
        index = end;

        string hostAndPort = authority;
        int at = authority.IndexOf('@', StringComparison.Ordinal);
        if (at >= 0)
        {
            if (authority.IndexOf('@', at + 1) >= 0 || !IsEncoded(authority[..at], IsUserinfoCharacter))
            {
                return false;
            }

            hostAndPort = authority[(at + 1)..];
        }

        string? port;
        if (hostAndPort.StartsWith('['))
        {
            int close = hostAndPort.IndexOf(']', StringComparison.Ordinal);
            if (close < 0 || !IsIpLiteral(hostAndPort[1..close]))
            {
                return false;
            }

            string rest = hostAndPort[(close + 1)..];
            if (rest.Length == 0)
            {
                port = null;
            }
            else if (rest[0] == ':')
            {
                port = rest[1..];
            }
            else
            {
                return false;
            }
        }
        else
        {
            int colon = hostAndPort.IndexOf(':', StringComparison.Ordinal);
            string host = colon >= 0 ? hostAndPort[..colon] : hostAndPort;
            port = colon >= 0 ? hostAndPort[(colon + 1)..] : null;
            if (!IsEncoded(host, IsRegNameCharacter))
            {
                return false;
            }
        }

        return port is null || port.All(IsAsciiDigit);
    }

    // IP-literal content (between the brackets): an IPv6 address, or IPvFuture: "v" 1*HEXDIG "." 1*( unreserved / sub-delims / ":" ).
    private static bool IsIpLiteral(string content)
    {
        if (content.Length > 0 && content[0] is 'v' or 'V')
        {
            int dot = content.IndexOf('.', StringComparison.Ordinal);
            return dot > 1 && content[1..dot].All(IsHexDigit) && dot + 1 < content.Length
                && content[(dot + 1)..].All(character => IsUnreserved(character) || IsSubDelimiter(character) || character == ':');
        }

        return IsIpv6(content);
    }

    // The part of a value that is in the allowed characters, with every "%" as a two-digit escape. False for a stray or malformed "%".
    private static bool IsEncoded(string value, Func<char, bool> allowed)
    {
        int index = 0;
        return SkipRun(value, ref index, allowed) && index == value.Length;
    }

    // Reads characters that are allowed, or "%HH" escapes, up to the first character that is neither. False for a malformed escape.
    private static bool SkipRun(string value, ref int index, Func<char, bool> allowed)
    {
        while (index < value.Length)
        {
            char character = value[index];
            if (character == '%')
            {
                if (index + 2 >= value.Length || !IsHexDigit(value[index + 1]) || !IsHexDigit(value[index + 2]))
                {
                    return false;
                }

                index += 3;
            }
            else if (allowed(character))
            {
                index++;
            }
            else
            {
                break;
            }
        }

        return true;
    }

    private static bool IsUnreserved(char character) => IsAsciiLetter(character) || IsAsciiDigit(character) || character is '-' or '.' or '_' or '~';

    private static bool IsSubDelimiter(char character) => character is '!' or '$' or '&' or '\'' or '(' or ')' or '*' or '+' or ',' or ';' or '=';

    private static bool IsUserinfoCharacter(char character) => IsUnreserved(character) || IsSubDelimiter(character) || character == ':';

    private static bool IsRegNameCharacter(char character) => IsUnreserved(character) || IsSubDelimiter(character);

    private static bool IsPathCharacter(char character) => IsUnreserved(character) || IsSubDelimiter(character) || character is ':' or '@' or '/';

    private static bool IsQueryOrFragmentCharacter(char character) => IsPathCharacter(character) || character == '?';

    // RFC 5321 section 4.1.2 (Mailbox) with RFC 5322 section 3.2.4: a dot-atom or a quoted string as the local part, and as the domain a
    // hostname or an address literal in brackets, IPv4 or "IPv6:" followed by IPv6. The local part is at most 64 characters.
    private static bool IsEmail(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        string local;
        string domain;
        if (value[0] == '"')
        {
            int index = 1;
            while (index < value.Length && value[index] != '"')
            {
                if (value[index] == '\\')
                {
                    if (index + 1 >= value.Length || !IsQuotedPairCharacter(value[index + 1]))
                    {
                        return false;
                    }

                    index += 2;
                }
                else if (IsQuotedTextCharacter(value[index]))
                {
                    index++;
                }
                else
                {
                    return false;
                }
            }

            if (index + 1 >= value.Length || value[index + 1] != '@')
            {
                return false;
            }

            local = value[..(index + 1)];
            domain = value[(index + 2)..];
        }
        else
        {
            int at = value.IndexOf('@', StringComparison.Ordinal);
            if (at < 0)
            {
                return false;
            }

            local = value[..at];
            domain = value[(at + 1)..];
            if (!IsDotAtom(local))
            {
                return false;
            }
        }

        return local.Length <= 64 && IsMailDomain(domain);
    }

    // RFC 5322 section 3.2.3: atext is a letter, a digit or one of these, and a dot-atom is one or more atoms separated by single dots.
    private static bool IsDotAtom(string local) =>
        local.Split('.').All(atom => atom.Length > 0 && atom.All(character => IsAsciiLetter(character) || IsAsciiDigit(character)
            || "!#$%&'*+-/=?^_`{|}~".Contains(character)));

    // RFC 5321 section 4.1.3: a bracketed address literal, or a hostname.
    private static bool IsMailDomain(string domain)
    {
        if (domain.StartsWith('['))
        {
            if (domain.Length < 2 || domain[^1] != ']')
            {
                return false;
            }

            string literal = domain[1..^1];
            if (literal.StartsWith("IPv6:", StringComparison.OrdinalIgnoreCase))
            {
                return IsIpv6(literal[5..]);
            }

            return IsIpv4(literal);
        }

        return IsHostname(domain);
    }

    // RFC 5321 section 4.1.2: qtextSMTP is a printable ASCII character other than the double quote and the backslash.
    private static bool IsQuotedTextCharacter(char character) => character is >= (char)32 and <= (char)126 and not '"' and not '\\';

    // A quoted-pair is a backslash and a printable ASCII character.
    private static bool IsQuotedPairCharacter(char character) => character is >= (char)32 and <= (char)126;
}
