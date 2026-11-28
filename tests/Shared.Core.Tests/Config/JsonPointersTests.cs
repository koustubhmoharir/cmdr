using System.Text.Json;
using Shared.Core;

namespace Shared.Core.Tests.Config;

public class JsonPointersTests
{
    [Theory]
    [InlineData("a", "a")]
    [InlineData("", "")]
    [InlineData("~", "~0")]
    [InlineData("/", "~1")]
    [InlineData("~/", "~0~1")]
    [InlineData("/~", "~1~0")]
    [InlineData("~0", "~00")]
    public void EscapeReplacesTildeAndSlashInOrder(string segment, string expected)
    {
        Assert.Equal(expected, JsonPointers.Escape(segment));
    }

    [Fact]
    public void EscapeRejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => JsonPointers.Escape(null!));
    }

    [Theory]
    [InlineData("", "a", "/a")]
    [InlineData("", "a b", "/a b")]
    [InlineData("", "", "/")]
    [InlineData("/x", "a/b", "/x/a~1b")]
    [InlineData("/x", "~a", "/x/~0a")]
    public void AppendNameEscapesTheSegment(string pointer, string name, string expected)
    {
        Assert.Equal(expected, JsonPointers.Append(pointer, name));
    }

    [Theory]
    [InlineData("", 0, "/0")]
    [InlineData("", 12, "/12")]
    [InlineData("/a", 3, "/a/3")]
    [InlineData("/a/b", 0, "/a/b/0")]
    public void AppendIndexWritesTheDecimalIndex(string pointer, int index, string expected)
    {
        Assert.Equal(expected, JsonPointers.Append(pointer, index));
    }

    [Fact]
    public void AppendIndexRejectsNegativeIndex()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => JsonPointers.Append("", -1));
    }

    [Fact]
    public void AppendRejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => JsonPointers.Append(null!, "a"));
        Assert.Throws<ArgumentNullException>(() => JsonPointers.Append("", (string)null!));
        Assert.Throws<ArgumentNullException>(() => JsonPointers.Append(null!, 0));
    }

    [Theory]
    [InlineData("$", "")]
    [InlineData("$.name", "/name")]
    [InlineData("$.a.b[3]", "/a/b/3")]
    [InlineData("$[0]", "/0")]
    [InlineData("$.a[1][1]", "/a/1/1")]
    [InlineData("$['odd name']", "/odd name")]
    [InlineData("$['a.b'][1]", "/a.b/1")]
    [InlineData("$['a.b'].c", "/a.b/c")]
    [InlineData("$['a[b']", "/a[b")]
    [InlineData("$['a]b']", "/a]b")]
    [InlineData("$['a\\b']", "/a\\b")]
    [InlineData("$['it's']", "/it's")]
    [InlineData("$['a'b']", "/a'b")]
    [InlineData("$['a']']", "/a']")]
    [InlineData("$['x'y'z']", "/x'y'z")]
    [InlineData("$['~a/b']", "/~0a~1b")]
    [InlineData("$['a\"b']", "/a\"b")]
    [InlineData("$['a\nb']", "/a\nb")]
    [InlineData("$.1x", "/1x")]
    [InlineData("$.aé", "/aé")]
    [InlineData("$.a[1]['c d']", "/a/1/c d")]
    [InlineData("$.a[1]['it's']", "/a/1/it's")]
    [InlineData("$.a['it''s']", "/a/it''s")]
    public void FromJsonPathReadsSystemTextJsonForms(string path, string expected)
    {
        Assert.Equal(expected, JsonPointers.FromJsonPath(path));
    }

    [Theory]
    [InlineData("schemes[0].name", "/schemes/0/name")]
    [InlineData("envScript.args[2]", "/envScript/args/2")]
    [InlineData("logsDirectory", "/logsDirectory")]
    [InlineData("groups[1].items[0].args[3]", "/groups/1/items/0/args/3")]
    [InlineData("a/b.c", "/a~1b/c")]
    [InlineData("a~b", "/a~0b")]
    [InlineData("it's.x", "/it's/x")]
    public void FromJsonPathReadsLoaderDisplayPaths(string path, string expected)
    {
        Assert.Equal(expected, JsonPointers.FromJsonPath(path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("$.")]
    [InlineData("a..b")]
    [InlineData("a.")]
    [InlineData(".a")]
    [InlineData("a[")]
    [InlineData("a[x]")]
    [InlineData("a[-1]")]
    [InlineData("a[+1]")]
    [InlineData("a[01]")]
    [InlineData("a[]")]
    [InlineData("a[99999999999]")]
    [InlineData("a[1]]")]
    [InlineData("a]")]
    [InlineData("]")]
    [InlineData("$[")]
    [InlineData("$[0")]
    [InlineData("$abc")]
    [InlineData("[0]")]
    [InlineData("$['abc")]
    [InlineData("$['']")]
    [InlineData("$['a']x")]
    [InlineData("$['a']['b']")]
    [InlineData("a[1.5]")]
    public void FromJsonPathGivesNullForTextItCannotReadExactly(string path)
    {
        Assert.Null(JsonPointers.FromJsonPath(path));
    }

    [Fact]
    public void FromJsonPathRejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => JsonPointers.FromJsonPath(null!));
    }

    [Fact]
    public void FromJsonPathReadsRealDictionaryKeyException()
    {
        // The key contains a dot, so System.Text.Json writes it quoted.
        JsonException ex = ReadFailure<Dictionary<string, int>>("{\"a.b\": \"x\"}");
        Assert.Equal("$['a.b']", ex.Path);
        Assert.Equal("/a.b", JsonPointers.FromJsonPath(ex.Path!));
    }

    [Fact]
    public void FromJsonPathReadsRealNestedArrayAndKeyExceptions()
    {
        JsonException arrayEx = ReadFailure<Dictionary<string, List<int>>>("{\"a.b\": [1, 2, 3, \"x\"]}");
        Assert.Equal("$['a.b'][3]", arrayEx.Path);
        Assert.Equal("/a.b/3", JsonPointers.FromJsonPath(arrayEx.Path!));

        JsonException nestedEx = ReadFailure<Dictionary<string, List<Dictionary<string, int>>>>(
            "{\"a\": [{\"b\": 1}, {\"it's\": \"x\"}]}");
        Assert.Equal("$.a[1]['it's']", nestedEx.Path);
        Assert.Equal("/a/1/it's", JsonPointers.FromJsonPath(nestedEx.Path!));
    }

    [Fact]
    public void FromJsonPathReadsRealRootPathOfPlainKey()
    {
        JsonException ex = ReadFailure<Dictionary<string, int>>("{\"plain\": \"x\"}");
        Assert.Equal("$.plain", ex.Path);
        Assert.Equal("/plain", JsonPointers.FromJsonPath(ex.Path!));
    }

    [Fact]
    public void FromJsonPathReadsRealQuotedNameWithBackslashAndQuote()
    {
        JsonException ex = ReadFailure<Dictionary<string, int>>("{\"a\\\\b'c\": \"x\"}");
        Assert.Equal("$['a\\b'c']", ex.Path);
        Assert.Equal("/a\\b'c", JsonPointers.FromJsonPath(ex.Path!));
    }

    // Deserializes the text as T and returns the exception that System.Text.Json throws for it.
    private static JsonException ReadFailure<T>(string json)
    {
        return Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize<T>(json));
    }
}
