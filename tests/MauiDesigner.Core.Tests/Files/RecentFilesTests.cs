using MauiDesigner.Core.Files;

namespace MauiDesigner.Core.Tests.Files;

public sealed class RecentFilesTests
{
    [Fact]
    public void An_opened_file_moves_to_the_top_once()
    {
        IReadOnlyList<string> recent = ["/a.xaml", "/b.xaml", "/c.xaml"];

        Assert.Equal(["/b.xaml", "/a.xaml", "/c.xaml"], RecentFiles.Add(recent, "/b.xaml"));
        Assert.Equal(["/d.xaml", "/a.xaml", "/b.xaml", "/c.xaml"], RecentFiles.Add(recent, "/d.xaml"));
        Assert.Equal(["/a.xaml", "/c.xaml"], RecentFiles.Remove(recent, "/b.xaml"));
    }

    [Fact]
    public void The_list_keeps_the_most_recent_files()
    {
        IReadOnlyList<string> recent = [];
        for (int index = 0; index < RecentFiles.Capacity + 3; index++)
        {
            recent = RecentFiles.Add(recent, $"/{index}.xaml");
        }

        Assert.Equal(RecentFiles.Capacity, recent.Count);
        Assert.Equal($"/{RecentFiles.Capacity + 2}.xaml", recent[0]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"a\":1}")]
    public void A_missing_or_damaged_list_is_empty(string? stored) =>
        Assert.Empty(RecentFiles.Deserialize(stored));

    [Fact]
    public void The_list_round_trips_through_its_stored_form()
    {
        IReadOnlyList<string> recent = ["/Users/me/App/Main Page.xaml", "C:\\App\\Page.xaml"];

        Assert.Equal(recent, RecentFiles.Deserialize(RecentFiles.Serialize(recent)));
    }
}
