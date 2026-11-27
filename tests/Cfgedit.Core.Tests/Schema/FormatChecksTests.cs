using Cfgedit.Core.Schema;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The format checks, one table per format. Each row is a string and whether it has the format, written from the rule in the format's RFC
/// (named in the test's comment), with the edge cases the rule decides: lengths, leap years, offsets, leap seconds, embedded IPv4.
/// </summary>
public sealed class FormatChecksTests
{
    private static bool Has(string format, string value)
    {
        Assert.True(FormatChecks.TryGet(format, out FormatCheck? check), $"{format} is not a checked format");
        return check!(value);
    }

    // RFC 3339 section 5.6: date-fullyear "-" date-month "-" date-mday.
    [Theory]
    [InlineData("2020-01-31", true)]
    [InlineData("0001-01-01", true)]
    [InlineData("1582-10-10", true)]
    [InlineData("2020-02-29", true)]
    [InlineData("2000-02-29", true)]
    [InlineData("1900-02-29", false)]
    [InlineData("2021-02-29", false)]
    [InlineData("2020-04-31", false)]
    [InlineData("2020-13-01", false)]
    [InlineData("2020-00-10", false)]
    [InlineData("2020-01-00", false)]
    [InlineData("20-01-01", false)]
    [InlineData("+2020-01-01", false)]
    [InlineData("2020-1-01", false)]
    [InlineData("2020-01-01\n", false)]
    [InlineData("2020-01-01 ", false)]
    [InlineData("2020\u201301\u201301", false)]
    [InlineData("\u0662020-01-01", false)]
    public void Date(string value, bool expected) => Assert.Equal(expected, Has("date", value));

    // RFC 3339 section 5.6: full-time has an offset. A leap second is 23:59:60 UTC and no other time.
    [Theory]
    [InlineData("08:30:06Z", true)]
    [InlineData("08:30:06z", true)]
    [InlineData("08:30:06.283185Z", true)]
    [InlineData("08:30:06.283185+01:00", true)]
    [InlineData("08:30:06", false)]
    [InlineData("08:30:06+0130", false)]
    [InlineData("08:30:06+01", false)]
    [InlineData("08:30:06.Z", false)]
    [InlineData("24:00:00Z", false)]
    [InlineData("23:60:00Z", false)]
    [InlineData("00:00:61Z", false)]
    [InlineData("08:30:06+24:00", false)]
    [InlineData("08:30:06+00:60", false)]
    [InlineData("23:59:60Z", true)]
    [InlineData("23:59:60+00:00", true)]
    [InlineData("15:59:60-08:00", true)]
    [InlineData("00:29:60-23:30", true)]
    [InlineData("23:58:60Z", false)]
    [InlineData("22:59:60Z", false)]
    [InlineData("23:59:60+00:30", false)]
    public void Time(string value, bool expected) => Assert.Equal(expected, Has("time", value));

    // RFC 3339 section 5.6: full-date "T" full-time, with "T" or "t".
    [Theory]
    [InlineData("1963-06-19T08:30:06.283185Z", true)]
    [InlineData("1963-06-19t08:30:06.283185z", true)]
    [InlineData("1985-04-12T23:20:50+01:00", true)]
    [InlineData("1985-04-12T23:20:50", false)]
    [InlineData("1985-04-12 23:20:50Z", false)]
    [InlineData("1985-04-12T23:20:50Z\n", false)]
    [InlineData("1985-04-12T23:20:50Z ", false)]
    [InlineData("1963-06-19T08:30:06.28123+01:00Z", false)]
    [InlineData("+11963-06-19T08:30:06Z", false)]
    [InlineData("0100-02-29T00:00:00Z", false)]
    [InlineData("0400-02-29T00:00:00Z", true)]
    [InlineData("1998-12-31T23:59:60Z", true)]
    [InlineData("1998-12-31T15:59:60.123-08:00", true)]
    [InlineData("1998-12-31T22:59:60Z", false)]
    [InlineData("1998-12-31T23:59:61Z", false)]
    [InlineData("1990-12-31T15:59:59-24:00", false)]
    public void DateTime(string value, bool expected) => Assert.Equal(expected, Has("date-time", value));

    // RFC 3339 Appendix A, as the suite reads it: a week count alone, or years, months and days then an optional T with hours, minutes and seconds,
    // in order. A year must be followed by a month before a day, and no fraction of a second.
    [Theory]
    [InlineData("P1Y2M3DT4H5M6S", true)]
    [InlineData("P4DT12H30M5S", true)]
    [InlineData("P2W", true)]
    [InlineData("P1M2D", true)]
    [InlineData("PT36H", true)]
    [InlineData("PT1M2S", true)]
    [InlineData("P999999999999999999999999999999999999999999999999999999999999999999999999999999D", true)]
    [InlineData("P", false)]
    [InlineData("PT", false)]
    [InlineData("P1YT", false)]
    [InlineData("P1Y2D", false)]
    [InlineData("P1D2H", false)]
    [InlineData("P1D2T3H", false)]
    [InlineData("PT1H2S", false)]
    [InlineData("PT1D", false)]
    [InlineData("P1WT1H", false)]
    [InlineData("P1Y2W", false)]
    [InlineData("PT0.5S", false)]
    [InlineData("P-1D", false)]
    [InlineData("P1D ", false)]
    [InlineData("P\u09E8Y", false)]
    public void Duration(string value, bool expected) => Assert.Equal(expected, Has("duration", value));

    // RFC 5321 section 4.1.2 with RFC 5322 section 3.2.4. Quoted local parts, IPv4 and IPv6 literals, hostnames as domains.
    [Theory]
    [InlineData("joe.bloggs@example.com", true)]
    [InlineData("te~st@example.com", true)]
    [InlineData("\"joe bloggs\"@example.com", true)]
    [InlineData("\"joe..bloggs\"@example.com", true)]
    [InlineData("\"\\\"\"@iana.org", true)]
    [InlineData("\"\\a\"@iana.org", true)]
    [InlineData("\"test\\\u00a9\"@iana.org", false)]
    [InlineData("\"test@iana.org", false)]
    [InlineData("\"test\"test@iana.org", false)]
    [InlineData(".test@example.com", false)]
    [InlineData("test.@example.com", false)]
    [InlineData("te..st@example.com", false)]
    [InlineData("joe bloggs@example.com", false)]
    [InlineData("a@b@c.org", false)]
    [InlineData("test@io", true)]
    [InlineData("test@123.com", true)]
    [InlineData("test@c--n.com", true)]
    [InlineData("test@-iana.org", false)]
    [InlineData("test@iana-.com", false)]
    [InlineData("test@iana.org.", false)]
    [InlineData("test@iana.org\n", false)]
    [InlineData("joe.bloggs@invalid=domain.com", false)]
    [InlineData("joe.bloggs@[127.0.0.1]", true)]
    [InlineData("joe.bloggs@[127.0.0.300]", false)]
    [InlineData("a@[ipv6:::1]", true)]
    [InlineData("joe.bloggs@[IPv6:::1]", true)]
    [InlineData("a@[1.2.3]", false)]
    [InlineData("a@[]", false)]
    [InlineData("test@[RFC-5322-domain-literal]", false)]
    [InlineData("test@a[255.255.255.255]", false)]
    [InlineData("a@\u00e9.org", false)]
    [InlineData("a\u00e9@iana.org", false)]
    [InlineData("", false)]
    [InlineData("@example.com", false)]
    public void Email(string value, bool expected) => Assert.Equal(expected, Has("email", value));

    // RFC 1123 section 2.1 (labels 1 to 63, letters digits and hyphen, no hyphen at a label end, a leading digit allowed) and a total of 253.
    // The xn-- labels are checked as ASCII only: their IDNA rules are not in cfgedit.
    [Theory]
    [InlineData("hostname", true)]
    [InlineData("1host", true)]
    [InlineData("a--b.com", true)]
    [InlineData("www.example.com", true)]
    [InlineData("xn--4gbwdl.xn--wgbh1c", true)]
    [InlineData("xn--bcher-kva.example", true)]
    [InlineData("XN--bcher-kva.example", true)]
    [InlineData("xn--", false)]
    [InlineData("xn--X", false)]
    [InlineData("xn--aa---o47jg78q", false)]
    [InlineData("xn---x-cja", false)]
    [InlineData("xn--x--bja", false)]
    [InlineData("example.", false)]
    [InlineData("", false)]
    [InlineData(".example", false)]
    [InlineData("-hostname", false)]
    [InlineData("hostname-", false)]
    [InlineData("host_name", false)]
    [InlineData("ex ample.com", false)]
    [InlineData("example.com\n", false)]
    [InlineData("example\uff0ecom", false)]
    [InlineData("Kelvin\u212a.example.com", false)]
    public void Hostname(string value, bool expected) => Assert.Equal(expected, Has("hostname", value));

    // RFC 3492 decoding, bounded. The expected code points are from the RFC's examples and from Python's punycode codec.
    [Theory]
    [InlineData("bcher-kva", new[] { 'b', 'ü', 'c', 'h', 'e', 'r' })]
    [InlineData("9ca", new[] { 'é' })]
    [InlineData("", new char[0])]
    [InlineData("-x-cja", new[] { '-', 'x', 'é' })]
    public void Punycode_decodes_to_the_code_points_of_the_label(string encoded, char[] expected)
    {
        Assert.True(Punycode.TryDecode(encoded, out int[] decoded));
        Assert.Equal(expected.Select(character => (int)character), decoded);
    }

    [Theory]
    // "X" is a digit with no continuation: the variable-length integer is cut short.
    [InlineData("X")]
    // A digit that is not in the base-36 set.
    [InlineData("a_b")]
    // Non-ASCII before the delimiter: the basic code points must be ASCII.
    [InlineData("é-a")]
    // Thirty digits of value 35 ("9"): the weight of each digit multiplies by at least 10, so i + digit * weight overflows int long before the end.
    [InlineData("999999999999999999999999999999")]
    public void Punycode_that_is_not_valid_or_overflows_is_rejected(string encoded)
    {
        Assert.False(Punycode.TryDecode(encoded, out _));
    }

    [Theory]
    [InlineData("xn--bcher-kva", true)]
    [InlineData("xn--9ca", true)]
    // The decoded label "-xé" starts with a hyphen, and "xé-" ends with one.
    [InlineData("xn---x-cja", false)]
    [InlineData("xn--x--bja", false)]
    // The decoded label "aa--點看" has hyphens in its third and fourth positions (RFC 5891 section 4.2.3.1).
    [InlineData("xn--aa---o47jg78q", false)]
    [InlineData("xn--", false)]
    [InlineData("xn--X", false)]
    [InlineData("bcher-kva", true)]
    public void An_xn_label_must_decode_with_the_hyphen_rules(string label, bool expected) =>
        Assert.Equal(expected, Punycode.IsValidLabel(label));

    [Fact]
    public void A_label_of_63_characters_is_allowed_and_64_is_not()
    {
        string label63 = new('a', 63);
        string label64 = new('a', 64);

        Assert.True(Has("hostname", label63 + ".com"));
        Assert.False(Has("hostname", label64 + ".com"));
    }

    [Fact]
    public void A_name_of_253_characters_is_allowed_and_254_is_not()
    {
        // Four 61-character labels and the three dots make 247 characters; one more label of 5 with a dot makes 253.
        string four = string.Join('.', Enumerable.Repeat(new string('a', 61), 4));

        Assert.True(Has("hostname", four + ".abcde"));
        Assert.False(Has("hostname", four + ".abcdef"));
    }

    // RFC 2673 section 3.2: dotted-quad, dec-octet is 0 to 255 with no leading zero.
    [Theory]
    [InlineData("0.0.0.0", true)]
    [InlineData("255.255.255.255", true)]
    [InlineData("192.168.0.1", true)]
    [InlineData("256.256.256.256", false)]
    [InlineData("192.168.0.256", false)]
    [InlineData("192.168.01.1", false)]
    [InlineData("01.2.3.4", false)]
    [InlineData("192.168.0", false)]
    [InlineData("192.168.0.1.", false)]
    [InlineData("127.1", false)]
    [InlineData("2130706433", false)]
    [InlineData("192.168.0.1 ", false)]
    [InlineData("192.168.0.1\n", false)]
    [InlineData("\uff11\uff19\uff12.168.0.1", false)]
    [InlineData("1e2.0.0.1", false)]
    public void Ipv4(string value, bool expected) => Assert.Equal(expected, Has("ipv4", value));

    // RFC 4291 section 2.2: the text forms, with "::" once and an embedded IPv4 address in the last 32 bits.
    [Theory]
    [InlineData("::", true)]
    [InlineData("::1", true)]
    [InlineData("1::", true)]
    [InlineData("2001:DB8::1", true)]
    [InlineData("2001:0db8:0000:0000:0000:0000:0000:0001", true)]
    [InlineData("1:2:3:4:5:6:7:8", true)]
    [InlineData("1:2::3:4:5:6", true)]
    [InlineData("::1:2:3:4:5:6", true)]
    [InlineData("::ffff:192.168.0.1", true)]
    [InlineData("1000:1000:1000:1000:1000:1000:255.255.255.255", true)]
    [InlineData("::ffff:192.168.0.01", false)]
    [InlineData("1:2:3:4:1.2.3", false)]
    [InlineData("100:100:100:100:100:100:100:255.255.255.255", false)]
    [InlineData("1:2:3:4:5:6:7:8::", false)]
    [InlineData("1:2:3:4:5:6:7:", false)]
    [InlineData(":2:3:4:5:6:7:8", false)]
    [InlineData("1::d6::42", false)]
    [InlineData("1:2:3:4:5:::8", false)]
    [InlineData("1.2.3.4::", false)]
    [InlineData("12345::", false)]
    [InlineData("::abcef", false)]
    [InlineData("::1  ", false)]
    [InlineData("::1\n", false)]
    [InlineData("fe80::/64", false)]
    [InlineData("fe80::a%eth1", false)]
    [InlineData("[::1]", false)]
    [InlineData("1", false)]
    [InlineData("", false)]
    public void Ipv6(string value, bool expected) => Assert.Equal(expected, Has("ipv6", value));

    // RFC 4122: 8-4-4-4-12 hexadecimal digits with hyphens, in either case, and no other form.
    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000", true)]
    [InlineData("2EB8AA08-AA98-11EA-B4AA-73B441D16380", true)]
    [InlineData("2eb8aa08-AA98-11ea-B4Aa-73B441D16380", true)]
    [InlineData("2eb8aa08aa9811eab4aa73b441d16380", false)]
    [InlineData("2eb8aa08-aa98-11ea-b4aa-73b441d16380-", false)]
    [InlineData("2eb8aa08-aa98-11ea-b4aa-73b441d1638", false)]
    [InlineData("2eb8aa08-aa98-11ea-b4ga-73b441d16380", false)]
    [InlineData("urn:uuid:2eb8aa08-aa98-11ea-b4aa-73b441d16380", false)]
    [InlineData("{2eb8aa08-aa98-11ea-b4aa-73b441d16380}", false)]
    [InlineData("2eb8aa08-aa98-11ea-b4aa-73b441d16380\n", false)]
    public void Uuid(string value, bool expected) => Assert.Equal(expected, Has("uuid", value));

    // RFC 3986 section 3: scheme, then hier-part, query and fragment. A URI must have a scheme; a reference need not.
    [Theory]
    [InlineData("ftp://ftp.is.co.za/rfc/rfc1808.txt", true)]
    [InlineData("http://foo.bar/?baz=qux#quux", true)]
    [InlineData("http://foo.com/blah_(wikipedia)_blah#cite-1", true)]
    [InlineData("http://-.~_!$&'()*+,;=:%40:80%2f::::::@example.com", true)]
    [InlineData("http://087.10.0.1/", true)]
    [InlineData("http://999.999.999.999/", true)]
    [InlineData("http://[::1]", true)]
    [InlineData("ldap://[2001:db8::7]/c=GB?objectClass?one", true)]
    [InlineData("mailto:John.Doe@example.com", true)]
    [InlineData("urn:oasis:names:specification:docbook:dtd:xml:4.1.2", true)]
    [InlineData("tel:+1-816-555-1212", true)]
    [InlineData("http://xn--nw2a.xn--j6w193g/", true)]
    [InlineData("http://[::ffff:01.2.3.4]", false)]
    [InlineData("http://2001:0db8:85a3:0000:0000:8a2e:0370:7334", false)]
    [InlineData("http://example.com:abc/path", false)]
    [InlineData("https://[@example.org/test.txt", false)]
    [InlineData("http:/[::1]", false)]
    [InlineData("http:// shouldfail.com", false)]
    [InlineData(":// should fail", false)]
    [InlineData("1http://example.com", false)]
    [InlineData("ht_tp://example.com", false)]
    [InlineData("bar,baz:foo", false)]
    [InlineData("abc", false)]
    [InlineData("//foo.bar/?baz=qux#quux", false)]
    [InlineData("http://example.com/%", false)]
    [InlineData("http://example.com/%6G", false)]
    [InlineData("http://foo.bar/\n", false)]
    [InlineData("https://example.org/foo bar.txt", false)]
    [InlineData("https://example.org/foobar\\.txt", false)]
    [InlineData("https://example.org/foobar{}.txt", false)]
    [InlineData("https://example.org/foobar\u00ae.txt", false)]
    public void Uri(string value, bool expected) => Assert.Equal(expected, Has("uri", value));

    // RFC 3986 section 4.1: a URI, or a relative reference, whose first segment may not hold a colon.
    [Theory]
    [InlineData("", true)]
    [InlineData("#fragment", true)]
    [InlineData("./this:that", true)]
    [InlineData("//", true)]
    [InlineData("//foo.bar/?baz=qux#quux", true)]
    [InlineData("?query=1", true)]
    [InlineData("/abc", true)]
    [InlineData("abc", true)]
    [InlineData("1:b", false)]
    [InlineData("bar,baz:foo", false)]
    [InlineData("#frag\\ment", false)]
    [InlineData("/%", false)]
    [InlineData("/%zz", false)]
    [InlineData("//a@b@example.com/", false)]
    [InlineData("//example.com:abc/p", false)]
    [InlineData("//[::ffff:192.168.0.01]/p", false)]
    [InlineData("/[::1]", false)]
    [InlineData("/a\"b", false)]
    [InlineData("/p\n", false)]
    [InlineData("\\\\WINDOWS\\fileshare", false)]
    public void UriReference(string value, bool expected) => Assert.Equal(expected, Has("uri-reference", value));

    // A regex is valid when the translator accepts its ECMA-262 syntax. A valid pattern that the translator cannot translate still counts.
    [Theory]
    [InlineData("", true)]
    [InlineData("([abc])+\\s+$", true)]
    [InlineData("a+?", true)]
    [InlineData("a{2,3}", true)]
    [InlineData("[^a-z]", true)]
    [InlineData("\\p{Script=Greek}", true)]
    [InlineData("*a", false)]
    [InlineData("[abc", false)]
    [InlineData("[z-a]", false)]
    [InlineData("^(abc]", false)]
    [InlineData("a)", false)]
    [InlineData("\\", false)]
    [InlineData("(?i)a", false)]
    public void Regex(string value, bool expected) => Assert.Equal(expected, Has("regex", value));

    [Fact]
    public void Formats_that_cfgedit_does_not_check_are_not_known()
    {
        foreach (string name in new[] { "idn-email", "idn-hostname", "iri", "iri-reference", "json-pointer", "uri-template", "unknown" })
        {
            Assert.False(FormatChecks.TryGet(name, out _), name);
        }
    }
}
