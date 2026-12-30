using Cleanup.Core;
using Cleanup.Core.Safety;
using Cleanup.Core.Scan;
using Cleanup.Tui;

namespace Cleanup.Tests;

/// <summary>The words of an elevated cleanup: the notice's title and button, and the lines of the two questions.</summary>
public sealed class CleanupElevationTextsTests
{
    private static ScanItem Item(string path, bool other) => new(path, "goBuildTemp", 1, 1, null) { OfOtherUser = other };

    [Theory]
    [InlineData(PlatformKind.Linux, "Smgr runs as root", "_Continue as root")]
    [InlineData(PlatformKind.Windows, "Smgr runs as administrator", "_Continue as administrator")]
    public void The_rights_are_named_by_the_system(PlatformKind kind, string title, string button)
    {
        Assert.Equal(title, CleanupTexts.RunsElevated(kind));
        Assert.Equal(button, CleanupTexts.ContinueButton(kind));
    }

    [Fact]
    public void The_delete_question_says_the_rights_and_how_many_items_are_of_other_users()
    {
        var plan = new CleanupDeletePlan([Item("/a", true), Item("/b", true), Item("/c", true), Item("/d", false)], 4, 0, []);

        Assert.Equal(["Smgr runs as administrator.", "3 of them belong to other users."],
            CleanupTexts.DeleteQuestion(plan, staleAge: null, PlatformKind.Windows).Lines);
        Assert.Equal(["Smgr runs as root."],
            CleanupTexts.DeleteQuestion(new CleanupDeletePlan([Item("/d", false)], 1, 0, []), staleAge: null, PlatformKind.Linux).Lines);
        Assert.Empty(CleanupTexts.DeleteQuestion(plan, staleAge: null).Lines);
    }

    [Fact]
    public void The_override_question_says_them_of_the_items_it_lists()
    {
        RefusedItem Refused(string path, bool other) =>
            new(path, 1, new CleanupRefusal(RefusalKind.TooRecent, "recent"), Item(path, other));

        string text = CleanupTexts.UnsafeQuestion([Refused("/a", true), Refused("/b", false)], PlatformKind.Linux);

        Assert.Contains("\nSmgr runs as root.\n1 of them belongs to another user.\n", text);
        Assert.DoesNotContain("Smgr runs", CleanupTexts.UnsafeQuestion([Refused("/a", true)]));
    }
}
