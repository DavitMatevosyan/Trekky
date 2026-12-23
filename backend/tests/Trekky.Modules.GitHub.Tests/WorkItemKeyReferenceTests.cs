using Trekky.Modules.GitHub.Domain;

namespace Trekky.Modules.GitHub.Tests;

/// <summary>TREK-79: the work item a branch or pull request title names.</summary>
public sealed class WorkItemKeyReferenceTests
{
    [Theory]
    [InlineData("TREK-79-github-pr-status-webhook", "TREK", 79)]
    [InlineData("TREK-79", "TREK", 79)]
    [InlineData("trek-7-lower-case", "TREK", 7)]
    [InlineData("AB2-1000-x", "AB2", 1000)]
    public void The_branch_names_the_key(string branch, string project, int number)
        => Assert.Equal(new WorkItemKeyReference(project, number), WorkItemKeyReference.Find(branch, "Something else"));

    [Theory]
    [InlineData("TREK-79: Sync status", "TREK", 79)]
    [InlineData("TREK-79 Sync status", "TREK", 79)]
    [InlineData("  DOC-3: Fix", "DOC", 3)]
    public void Without_a_key_in_the_branch_the_title_names_it(string title, string project, int number)
        => Assert.Equal(new WorkItemKeyReference(project, number), WorkItemKeyReference.Find("fix-typo", title));

    [Fact]
    public void The_branch_wins_over_the_title()
        => Assert.Equal(new WorkItemKeyReference("TREK", 1), WorkItemKeyReference.Find("TREK-1-a", "TREK-2: b"));

    [Theory]
    [InlineData("feature/TREK-79-x", "Fix a bug")]
    [InlineData("TREK79", "Mentions TREK-79 later")]
    [InlineData("TREK-0-zero", "[TREK-79] brackets")]
    [InlineData("T-1-one-letter", "trek-79: lower-case title")]
    [InlineData("TREKKYTREKK-1-eleven", "TREK-79x: glued")]
    [InlineData(null, null)]
    [InlineData("", "")]
    public void Anything_else_names_no_key(string? branch, string? title)
        => Assert.Null(WorkItemKeyReference.Find(branch, title));

    [Fact]
    public void A_key_prints_as_it_is_written()
        => Assert.Equal("TREK-79", new WorkItemKeyReference("TREK", 79).ToString());
}
