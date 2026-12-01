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
}
