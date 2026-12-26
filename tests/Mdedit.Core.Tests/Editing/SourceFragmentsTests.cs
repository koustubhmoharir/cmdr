using Mdedit.Core.Editing;

namespace Mdedit.Core.Tests.Editing;

public sealed class SourceFragmentsTests
{
    [Fact]
    public void Splitting_and_replacing_preserves_surrounding_provenance()
    {
        var source = SourceFragments.FromSaved("abcd").Replace(2, 0, "XY", SourceOrigin.Generated);
        Assert.Equal("abXYcd", source.Text);
        Assert.Equal(new[]
        {
            new SourceRegion(0, 2, SourceOrigin.Authored, true),
            new SourceRegion(2, 2, SourceOrigin.Generated, false),
            new SourceRegion(4, 2, SourceOrigin.Authored, true),
        }, source.Regions);
        Assert.True(source.CanSimplify(2, 2));
        Assert.False(source.CanSimplify(1, 2));
        Assert.False(source.CanSimplify(2, 0));
        Assert.Equal("ad", source.Replace(1, 4, "", SourceOrigin.Authored).Text);
    }

    [Fact]
    public void Adjacent_typing_is_grouped_but_authored_and_saved_source_are_distinct()
    {
        var source = SourceFragments.FromSaved("");
        for (int i = 0; i < 100; i++) source = source.Replace(source.Length, 0, "x", SourceOrigin.Generated);
        Assert.Single(source.Regions);
        source = source.Replace(100, 0, "a", SourceOrigin.Authored);
        Assert.False(source.CanSimplify(99, 2));
        var saved = source.MarkSaved();
        Assert.False(saved.CanSimplify(0, 100));
        Assert.True(source.CanSimplify(0, 100));
        Assert.Equal(SourceOrigin.Generated, saved.Regions.First().Origin);
        Assert.All(saved.Regions, region => Assert.True(region.Saved));
        Assert.True(saved.Replace(0, 0, "g", SourceOrigin.Generated).CanSimplify(0, 1));
    }

    [Fact]
    public void Snapshots_keep_their_text_and_provenance_after_later_edits()
    {
        var original = SourceFragments.FromSaved("hello");
        var edited = original.Replace(1, 3, "i", SourceOrigin.Generated);
        var saved = edited.MarkSaved();
        var later = saved.Replace(0, 2, "bye", SourceOrigin.Authored);
        Assert.Equal("hello", original.Text);
        Assert.Equal("hio", edited.Text);
        Assert.True(edited.CanSimplify(1, 1));
        Assert.Equal("hio", saved.Text);
        Assert.False(saved.CanSimplify(1, 1));
        Assert.Equal("byeo", later.Text);
    }

    [Fact]
    public void Offsets_count_utf16_and_preserve_crlf()
    {
        var source = SourceFragments.FromSaved("a😀\r\nb");
        Assert.Equal(6, source.Length);
        source = source.Replace(3, 2, "\n", SourceOrigin.Generated);
        Assert.Equal("a😀\nb", source.Text);
        Assert.True(source.CanSimplify(3, 1));
        Assert.False(source.CanSimplify(2, 2));
    }

    [Fact]
    public void Invalid_ranges_and_arguments_are_rejected()
    {
        var source = SourceFragments.FromSaved("abc");
        Assert.Throws<ArgumentNullException>(() => SourceFragments.FromSaved(null!));
        Assert.Throws<ArgumentNullException>(() => source.Replace(0, 0, null!, SourceOrigin.Authored));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.Replace(-1, 0, "", SourceOrigin.Authored));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.Replace(4, 0, "", SourceOrigin.Authored));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.CanSimplify(2, int.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.CanSimplify(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.Replace(0, 0, "", (SourceOrigin)99));
    }

    [Fact]
    public void Random_edits_match_a_character_and_provenance_model()
    {
        var random = new Random(317);
        var source = SourceFragments.FromSaved("a\r\n😀z");
        var chars = source.Text.Select(c => (Character: c, Origin: SourceOrigin.Authored, Saved: true)).ToList();
        string[] inserts = ["", "x", "😀", "\r\n", "ab"];
        for (int i = 0; i < 1000; i++)
        {
            if (random.Next(12) == 0)
            {
                source = source.MarkSaved();
                for (int j = 0; j < chars.Count; j++) chars[j] = (chars[j].Character, chars[j].Origin, true);
            }
            else
            {
                int start = random.Next(chars.Count + 1);
                int length = random.Next(chars.Count - start + 1);
                string inserted = inserts[random.Next(inserts.Length)];
                var origin = random.Next(2) == 0 ? SourceOrigin.Authored : SourceOrigin.Generated;
                source = source.Replace(start, length, inserted, origin);
                chars.RemoveRange(start, length);
                chars.InsertRange(start, inserted.Select(c => (c, origin, false)));
            }
            Assert.Equal(new string(chars.Select(c => c.Character).ToArray()), source.Text);
            Assert.Equal(chars.Count, source.Length);
            var regions = source.Regions.ToArray();
            Assert.Equal(chars.Count, regions.Sum(r => r.Length));
            foreach (var region in regions)
                for (int j = region.Start; j < region.Start + region.Length; j++)
                {
                    Assert.Equal(chars[j].Origin, region.Origin);
                    Assert.Equal(chars[j].Saved, region.Saved);
                }
            int checkStart = random.Next(chars.Count + 1);
            int checkLength = random.Next(chars.Count - checkStart + 1);
            bool expected = checkLength > 0 && chars.Skip(checkStart).Take(checkLength).All(c => c.Origin == SourceOrigin.Generated && !c.Saved);
            Assert.Equal(expected, source.CanSimplify(checkStart, checkLength));
        }
    }
}
