using System.Buffers.Binary;

namespace Processes.Core.Tests;

public sealed class ElevatedFormatTests
{
    private static readonly ProcessKey One = new("", 10, 100), Two = new("", 11, long.MaxValue), Other = new("", 12, 1);

    private static LearnedProcess Full(ProcessKey key) => new(key, "a.exe \"b c\" \ud800", @"CORP\joe", @"C:\a.exe", @"C:\work");

    private static byte[] Readings() => ElevatedFormat.Write([Full(One), new LearnedProcess(Two, null, "", null, null)]);

    private static void Refused(byte[] answer)
    {
        Assert.Throws<InvalidDataException>(() => ElevatedFormat.ReadProcesses(answer, [One, Two]));
    }

    [Fact]
    public void What_is_written_is_read_back()
    {
        var read = ElevatedFormat.ReadProcesses(Readings(), [One, Two]);
        Assert.Equal([Full(One), new LearnedProcess(Two, null, "", null, null)], read);

        EndResult[] results = [new(One, EndOutcome.NoWindow, "none"), new(Two, EndOutcome.Protected, "")];
        Assert.Equal(results, ElevatedFormat.ReadEnds(ElevatedFormat.Write(results), [One, Two]));
    }

    [Fact]
    public void An_answer_for_a_process_that_was_not_asked_for_is_dropped()
    {
        var answer = ElevatedFormat.Write([Full(Other), Full(One), Full(One) with { User = "second" }, Full(One with { Started = 101 })]);
        Assert.Equal([Full(One)], ElevatedFormat.ReadProcesses(answer, [One, Two]));

        var ends = ElevatedFormat.ReadEnds(ElevatedFormat.Write([new EndResult(Other, EndOutcome.Signalled, "")]), [One]);
        Assert.Equal((One, EndOutcome.Failed), (ends.Single().Key, ends.Single().Outcome));
    }

    [Fact]
    public void A_cut_answer_is_refused_at_every_length()
    {
        var answer = Readings();
        for (int length = 0; length < answer.Length; length++)
        {
            var cut = answer[..length];
            Refused(cut);
            // Also when the header agrees with the cut.
            if (length >= ElevatedFormat.HeaderLength + 4)
            {
                BinaryPrimitives.WriteInt32LittleEndian(cut.AsSpan(6), length - ElevatedFormat.HeaderLength);
                Refused(cut);
            }
        }
    }

    [Fact]
    public void Anything_unexpected_is_refused()
    {
        var answer = Readings();
        byte[] Changed(int at, byte value)
        {
            var copy = answer.ToArray();
            copy[at] = value;
            return copy;
        }

        Refused(Changed(0, (byte)'X'));
        Refused(Changed(4, 2));
        // The answer of an end in place of a read.
        Refused(ElevatedFormat.Write([new EndResult(One, EndOutcome.Signalled, "")]));
        // More entries than there can be, and fewer than there are.
        var many = answer.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(many.AsSpan(ElevatedFormat.HeaderLength), ElevatedFormat.MaxReadings + 1);
        Refused(many);
        Refused(Changed(ElevatedFormat.HeaderLength, 1));
        // A text of one character more than the longest.
        int text = ElevatedFormat.HeaderLength + 4 + 12;
        var longer = answer.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(longer.AsSpan(text), ElevatedFormat.MaxText + 1);
        Refused(longer);
        BinaryPrimitives.WriteInt32LittleEndian(longer.AsSpan(text), -2);
        Refused(longer);
    }

    [Fact]
    public void An_unknown_outcome_is_refused()
    {
        var answer = ElevatedFormat.Write([new EndResult(One, EndOutcome.Signalled, "")]);
        answer[ElevatedFormat.HeaderLength + 4 + 12] = 200;
        Assert.Throws<InvalidDataException>(() => ElevatedFormat.ReadEnds(answer, [One]));
    }

    [Fact]
    public void The_length_of_the_whole_is_limited()
    {
        var header = Readings()[..ElevatedFormat.HeaderLength];
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(6), ElevatedFormat.MaxLength - ElevatedFormat.HeaderLength + 1);
        Assert.Throws<InvalidDataException>(() => ElevatedFormat.BodyLength(header));
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(6), -1);
        Assert.Throws<InvalidDataException>(() => ElevatedFormat.BodyLength(header));
    }

    [Fact]
    public void Too_long_a_text_is_left_out_and_what_would_be_too_long_a_whole_ends_early()
    {
        string longest = new('x', ElevatedFormat.MaxText);
        var many = Enumerable.Range(1, 600).Select(pid => new LearnedProcess(new("", pid, 1), longest, longest + "x", null, null)).ToList();

        var answer = ElevatedFormat.Write([many[0], .. many.Skip(1), .. many.Select(p => p with { Key = p.Key with { Started = 2 } })]);
        var read = ElevatedFormat.ReadProcesses(answer, many.Select(p => p.Key).Concat(many.Select(p => p.Key with { Started = 2 })).ToList());

        Assert.InRange(answer.Length, 1, ElevatedFormat.MaxLength);
        Assert.InRange(read.Count, 1000, 1199);
        Assert.Equal(longest, read[0].CommandLine);
        Assert.Null(read[0].User);
    }
}
