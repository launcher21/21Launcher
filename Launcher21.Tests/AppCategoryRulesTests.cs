using Launcher21.Models.Apps;

namespace Launcher21.Tests;

public sealed class AppCategoryRulesTests
{
    [Theory]
    [InlineData("com.example.videoplayer", "video_players")]
    [InlineData("com.example.musicplayer", "music_and_audio")]
    [InlineData("com.example.router", "tools")]
    [InlineData("com.example.transport", "maps_and_navigation")]
    [InlineData("de.example.sparkasse", "finance")]
    [InlineData("de.wetteronline.wetterapp", "weather")]
    [InlineData("com.android.phone", "communication")]
    [InlineData("com.example.passwordmanager", "tools")]
    public void FromPackageName_RecognizesKeywords(string packageName, string expected) =>
        Assert.Equal(expected, AppCategoryRules.FromPackageName(packageName));

    [Theory]
    [InlineData("com.example.spreadsheet")]
    [InlineData("com.example.headphones")]
    [InlineData("com.example.feedback")]
    [InlineData("com.example.restore")]
    [InlineData("com.example.honest")]
    public void FromPackageName_IgnoresWordsContainedByAccident(string packageName) =>
        Assert.Equal("none", AppCategoryRules.FromPackageName(packageName));

    [Fact]
    public void FromPermissions_WithoutHints_ReturnsNone()
    {
        Assert.Equal("none", AppCategoryRules.FromPermissions(null));
        Assert.Equal("none", AppCategoryRules.FromPermissions(["android.permission.INTERNET"]));
    }

    [Fact]
    public void FromPermissions_CallPermission_IsCommunication() =>
        Assert.Equal("communication", AppCategoryRules.FromPermissions(["android.permission.CALL_PHONE"]));
}
