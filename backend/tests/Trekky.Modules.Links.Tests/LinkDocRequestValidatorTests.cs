using Trekky.Modules.Links.Application.Contracts;
using Trekky.Modules.Links.Application.DocLinks;

namespace Trekky.Modules.Links.Tests;

public sealed class LinkDocRequestValidatorTests
{
    private readonly LinkDocRequestValidator _validator = new();

    [Theory]
    [InlineData("README.md")]
    [InlineData("guide/setup.md")]
    [InlineData("guide/Set Up.markdown")]
    public void A_Markdown_path_inside_the_docs_folder_is_accepted(string path)
        => Assert.True(_validator.Validate(new LinkDocRequest(path)).IsValid);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/README.md")]
    [InlineData("../README.md")]
    [InlineData("guide/./setup.md")]
    [InlineData("guide//setup.md")]
    [InlineData("guide\\setup.md")]
    [InlineData("notes.txt")]
    [InlineData("guide/")]
    public void Anything_else_is_refused_under_path(string? path)
    {
        var result = _validator.Validate(new LinkDocRequest(path));

        Assert.False(result.IsValid);
        Assert.All(result.Errors, error => Assert.Equal("path", error.PropertyName));
    }

    [Fact]
    public void A_path_longer_than_1024_characters_is_refused()
        => Assert.False(_validator.Validate(new LinkDocRequest(new string('a', 1022) + ".md")).IsValid);
}
