using Trekky.Modules.Links.Application.DocLinks;

namespace Trekky.Modules.Links.Tests;

public sealed class DocWorkItemsQueryValidatorTests
{
    private readonly DocWorkItemsQueryValidator _validator = new();

    [Fact]
    public void A_doc_path_alone_is_a_valid_first_page()
    {
        Assert.True(_validator.Validate(new DocWorkItemsQuery("guide/setup.md")).IsValid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void A_limit_outside_1_to_100_is_refused(int limit)
    {
        var result = _validator.Validate(new DocWorkItemsQuery("README.md", limit));

        Assert.Equal(["limit"], result.Errors.Select(e => e.PropertyName));
    }

    [Fact]
    public void A_cursor_from_a_previous_page_is_accepted_and_anything_else_refused()
    {
        var cursor = new LinkCursor(Guid.CreateVersion7()).Encode();

        Assert.True(_validator.Validate(new DocWorkItemsQuery("README.md", 10, cursor)).IsValid);
        Assert.Equal(["cursor"], _validator.Validate(new DocWorkItemsQuery("README.md", 10, "nope")).Errors.Select(e => e.PropertyName));
    }

    [Fact]
    public void A_cursor_decodes_to_the_link_it_was_made_from()
    {
        var id = Guid.CreateVersion7();

        Assert.True(LinkCursor.TryDecode(new LinkCursor(id).Encode(), out var cursor));
        Assert.Equal(id, cursor?.Id);
    }
}
