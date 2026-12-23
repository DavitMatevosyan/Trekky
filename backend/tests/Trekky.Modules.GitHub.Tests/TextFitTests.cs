using Trekky.Modules.GitHub.Domain;

namespace Trekky.Modules.GitHub.Tests;

/// <summary>TREK-79: text from GitHub is cut to its column without splitting a character Postgres would refuse.</summary>
public sealed class TextFitTests
{
    [Fact]
    public void Short_text_is_kept()
        => Assert.Equal("abc", TextFit.Cut("abc", 3));

    [Fact]
    public void A_cut_never_splits_a_surrogate_pair()
    {
        var text = "ab\U0001F680cd"; // a, b, rocket (two UTF-16 units), c, d

        Assert.Equal("ab", TextFit.Cut(text, 3));
        Assert.Equal("ab\U0001F680", TextFit.Cut(text, 4));
    }

    [Fact]
    public void An_ellipsis_marks_a_cut_and_fits_the_length()
    {
        Assert.Equal("ab…", TextFit.Ellipsis("abcdef", 3));
        Assert.Equal("abc", TextFit.Ellipsis("abc", 3));
        Assert.Equal(500, WebhookDelivery.Fit(new string('x', 600)).Length);
    }
}
