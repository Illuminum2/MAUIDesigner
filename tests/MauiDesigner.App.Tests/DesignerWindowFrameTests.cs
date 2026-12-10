using MauiDesigner.App.Common;

namespace MauiDesigner.App.Tests;

public sealed class DesignerWindowFrameTests
{
    private static readonly Rect Screen = new(0, 40, 1728, 1037);

    [Fact]
    public void The_first_frame_is_centred_and_capped()
    {
        Rect frame = DesignerWindowFrame.DefaultFrame(Screen);

        Assert.Equal(1382, frame.Width);
        Assert.Equal(830, frame.Height);
        Assert.Equal(173, frame.X);
        Assert.Equal(40 + 104, frame.Y);
        Assert.Equal(1600, DesignerWindowFrame.DefaultFrame(new Rect(0, 0, 5000, 3000)).Width);
    }

    [Fact]
    public void A_saved_frame_is_kept_on_the_screen_and_at_least_the_minimum_size()
    {
        Assert.Equal(new Rect(100, 100, 1200, 800), DesignerWindowFrame.Fit(new Rect(100, 100, 1200, 800), Screen));
        // Saved on a display to the right that is no longer connected.
        Assert.Equal(new Rect(528, 100, 1200, 800), DesignerWindowFrame.Fit(new Rect(3000, 100, 1200, 800), Screen));
        Assert.Equal(new Rect(0, 40, 900, 600), DesignerWindowFrame.Fit(new Rect(-50, 0, 300, 200), Screen));
    }

    [Theory]
    [InlineData("10,20,1200,800", true)]
    [InlineData("10,20,0,800", false)]
    [InlineData("10,20,1200", false)]
    [InlineData("a,b,c,d", false)]
    [InlineData(null, false)]
    public void Saved_frames_round_trip_and_bad_ones_are_ignored(string? text, bool valid)
    {
        Rect? frame = DesignerWindowFrame.Parse(text);

        Assert.Equal(valid, frame is not null);
        if (frame is { } parsed)
        {
            Assert.Equal(text, DesignerWindowFrame.Format(parsed));
        }
    }
}
