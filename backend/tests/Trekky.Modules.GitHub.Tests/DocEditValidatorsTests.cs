using Trekky.Modules.GitHub.Application.Contracts;
using Trekky.Modules.GitHub.Application.Edits;
using Trekky.Modules.GitHub.Domain;

namespace Trekky.Modules.GitHub.Tests;

public sealed class DocEditValidatorsTests
{
    private const string Sha1 = "0123456789abcdef0123456789abcdef01234567";

    [Theory]
    [InlineData("guide/setup.md", "", null)]
    [InlineData("README.markdown", "# Hi", Sha1)]
    public void A_draft_of_a_Markdown_file_with_text_and_a_sha_or_none_is_valid(string path, string content, string? sha)
        => Assert.True(new CreateDocDraftRequestValidator().Validate(new CreateDocDraftRequest(path, content, sha)).IsValid);

    [Theory]
    [InlineData(null, "x", null, "path")]
    [InlineData("/abs.md", "x", null, "path")]
    [InlineData("a/../b.md", "x", null, "path")]
    [InlineData("notes.txt", "x", null, "path")]
    [InlineData("a.md", null, null, "content")]
    [InlineData("a.md", "x", "abc", "baseBlobSha")]
    [InlineData("a.md", "x", "0123456789ABCDEF0123456789ABCDEF01234567", "baseBlobSha")]
    public void A_draft_is_refused_on_the_field_that_is_wrong(string? path, string? content, string? sha, string field)
    {
        var result = new CreateDocDraftRequestValidator().Validate(new CreateDocDraftRequest(path, content, sha));

        Assert.Equal([field], result.Errors.Select(e => e.PropertyName).Distinct());
    }

    [Fact]
    public void A_draft_over_1_MB_is_refused()
    {
        var result = new SaveDocDraftRequestValidator().Validate(new SaveDocDraftRequest(new string('x', DocDraft.MaxContentLength + 1), null));

        Assert.Equal(["content"], result.Errors.Select(e => e.PropertyName));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \n ")]
    public void A_submit_needs_a_summary(string? summary)
        => Assert.Equal(["summary"], new SubmitDocDraftRequestValidator().Validate(new SubmitDocDraftRequest(summary)).Errors.Select(e => e.PropertyName));

    [Fact]
    public void A_move_between_two_Markdown_paths_with_the_opened_sha_and_a_summary_is_valid()
        => Assert.True(new MoveDocRequestValidator().Validate(new MoveDocRequest("guide/setup.md", "start/Setup.md", Sha1, "Move")).IsValid);

    [Theory]
    [InlineData(null, "b.md", Sha1, "Move", "path")]
    [InlineData("a.txt", "b.md", Sha1, "Move", "path")]
    [InlineData("a.md", null, Sha1, "Move", "newPath")]
    [InlineData("a.md", "a.md", Sha1, "Move", "newPath")]
    [InlineData("a.md", "x/../b.md", Sha1, "Move", "newPath")]
    [InlineData("a.md", "b.txt", Sha1, "Move", "newPath")]
    [InlineData("a.md", "b.md", null, "Move", "baseBlobSha")]
    [InlineData("a.md", "b.md", "abc", "Move", "baseBlobSha")]
    [InlineData("a.md", "b.md", Sha1, " ", "summary")]
    public void A_move_is_refused_on_the_field_that_is_wrong(string? path, string? newPath, string? sha, string summary, string field)
    {
        var result = new MoveDocRequestValidator().Validate(new MoveDocRequest(path, newPath, sha, summary));

        Assert.Equal([field], result.Errors.Select(e => e.PropertyName).Distinct());
    }
}
