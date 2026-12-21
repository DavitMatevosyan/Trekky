using Trekky.Modules.GitHub.Domain;
using Trekky.Modules.GitHub.Infrastructure;

namespace Trekky.Modules.GitHub.Tests;

public sealed class DocEditsTests
{
    [Theory]
    [InlineData("guide/setup.md", "docs/setup-a1b2c3")]
    [InlineData("guide/Set Up NOW!.md", "docs/set-up-now-a1b2c3")]
    [InlineData("README.markdown", "docs/readme-a1b2c3")]
    [InlineData("guide/日本語.md", "docs/doc-a1b2c3")]
    [InlineData("--.md", "docs/doc-a1b2c3")]
    [InlineData("a-very-long-file-name-that-goes-on-and-on-and-on-forever.md", "docs/a-very-long-file-name-that-goes-on-and-o-a1b2c3")]
    public void A_branch_is_named_after_the_file_with_a_short_id(string path, string branch)
    {
        Assert.Equal(branch, DocEdits.BranchFor(path, "a1b2c3"));
        Assert.True(BranchName.IsValid(branch));
    }

    [Fact]
    public void The_commit_message_is_the_summary_with_the_user_as_co_author()
    {
        Assert.Equal(
            "Fix the setup steps\n\nThey were out of date.\n\nCo-authored-by: Ada Lovelace <ada@example.com>",
            DocEdits.CommitMessage("  Fix the setup steps\r\n\r\nThey were out of date.\r\n", "Ada Lovelace", "ada@example.com"));
    }

    [Fact]
    public void A_trailer_cannot_be_broken_by_line_breaks_or_angle_brackets_and_needs_an_email()
    {
        Assert.EndsWith(
            "Co-authored-by: Mallory evil@x.com <m@example.com>",
            DocEdits.CommitMessage("Edit", "Mallory\n<evil@x.com>", "m@example.com"),
            StringComparison.Ordinal);
        Assert.Equal("Edit", DocEdits.CommitMessage("Edit", "Ada", null));
    }

    [Fact]
    public void A_move_pull_request_says_who_moved_the_doc_from_where_to_where_with_a_link_to_its_new_page()
    {
        Assert.Equal(
            "Group the guides\n\n---\nMoved in Trekky by Ada \\[x\\]: guide\\/setup\\.md → [start\\/install\\.md](https://trekky.example/DOC/docs/start/install.md)",
            DocEdits.MovePullRequestBody("Group the guides\r\n", "Ada [x]", "guide/setup.md", "start/install.md", "https://trekky.example/DOC/docs/start/install.md"));
        Assert.EndsWith(": a\\.md → b\\.md", DocEdits.MovePullRequestBody("Rename", "Ada", "a.md", "b.md", null), StringComparison.Ordinal);
    }

    [Fact]
    public void The_pull_request_title_is_the_first_line_shortened()
    {
        Assert.Equal("First line", DocEdits.PullRequestTitle("First line\nSecond"));
        var title = DocEdits.PullRequestTitle(new string('x', 150));
        Assert.Equal(DocEdits.PullRequestTitleMaxLength, title.Length);
        Assert.EndsWith("…", title, StringComparison.Ordinal);
    }

    [Fact]
    public void The_pull_request_body_links_back_to_the_doc_in_Trekky()
        => Assert.Equal(
            "Fix it\n\n---\nEdited in Trekky by Ada: [guide/a\\[1\\].md](https://trekky.example/DOC/docs/guide/a%5B1%5D.md)",
            DocEdits.PullRequestBody("Fix it", "Ada", "guide/a[1].md", "https://trekky.example/DOC/docs/guide/a%5B1%5D.md"));

    [Fact]
    public void A_display_name_in_the_body_is_plain_text_not_a_link_or_a_mention()
        => Assert.StartsWith(
            "Fix it\n\n---\nEdited in Trekky by \\[Docs team\\]\\(https\\:\\/\\/evil\\.example\\) \\@org\\/team: [",
            DocEdits.PullRequestBody("Fix it", "[Docs team](https://evil.example) @org/team", "a.md", "https://trekky.example/DOC/docs/a.md"),
            StringComparison.Ordinal);

    [Theory]
    [InlineData("a\nb\n", null, "a\nb\n")]
    [InlineData("a\nb\n", "x\ny\n", "a\nb\n")]
    [InlineData("a\nb\n", "x\r\ny\r\n", "a\r\nb\r\n")]
    [InlineData("a\r\nb\n", "x\r\n", "a\r\nb\r\n")]
    [InlineData("a\r\nb\r\n", "x\n", "a\nb\n")]
    public void A_draft_takes_the_line_endings_of_the_file_it_replaces(string draft, string? current, string expected)
        => Assert.Equal(expected, DocEditService.MatchLineEndings(draft, current));
}
