using GpuBenchRunner.Core.Afterburner;

namespace GpuBenchRunner.Core.Tests.Afterburner;

public class AfterburnerScreenshotsTests
{
    private static readonly DateTime Start = new(2026, 11, 27, 14, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_capture_folder_and_format_come_from_Afterburners_settings()
    {
        const string cfg = "[Settings]\r\nCaptureOSD=0\r\nScreenCaptureHotkey=00040014h\r\nScreenCaptureFormat=png\r\nScreenCaptureFolder=I:\\Screenshots\r\nScreenCaptureQuality=100\r\n";

        Assert.Equal(new ScreenCaptureSettings(@"I:\Screenshots", "png"), AfterburnerScreenshots.ReadSettings(cfg));
        Assert.Null(AfterburnerScreenshots.ReadSettings("[Settings]\r\nScreenCaptureFolder=\r\n"));
        Assert.Equal("bmp", AfterburnerScreenshots.ReadSettings("ScreenCaptureFolder=C:\\Shots")!.Format);
    }

    [Theory]
    [InlineData("ROTTR_2026_11_24_21_05_33_123.png", "ROTTR", true)]
    [InlineData("rottr_2026_11_24_21_05_33_123.BMP", "ROTTR", true)]
    [InlineData("TombRaider_2026_11_24_21_05_33.jpg", "TombRaider", true)]
    [InlineData("SocialClubHelper_2026_11_18_23_00_27_468.png", "ROTTR", false)]
    [InlineData("ROTTR_notes.png", "ROTTR", false)]
    [InlineData("ROTTR_2026_11_24_21_05_33_123.txt", "ROTTR", false)]
    [InlineData("ROTTRX_2026_11_24_21_05_33_123.png", "ROTTR", false)]
    public void Only_the_games_own_captures_count(string fileName, string processName, bool expected) =>
        Assert.Equal(expected, AfterburnerScreenshots.IsCaptureOf(fileName, processName));

    [Fact]
    public void The_last_capture_since_the_game_started_wins()
    {
        (string, DateTime)[] files =
        [
            (@"I:\Screenshots\ROTTR_2026_11_26_10_00_00_000.png", Start.AddDays(-1)),
            (@"I:\Screenshots\ROTTR_2026_11_27_14_03_00_000.png", Start.AddMinutes(3)),
            (@"I:\Screenshots\ROTTR_2026_11_27_14_05_00_000.png", Start.AddMinutes(5)),
            (@"I:\Screenshots\SOTTR_2026_11_27_14_06_00_000.png", Start.AddMinutes(6)),
            (@"I:\Screenshots\HYPHelper_2026_11_27_14_07_00_000.png", Start.AddMinutes(7)),
        ];

        Assert.Equal(@"I:\Screenshots\ROTTR_2026_11_27_14_05_00_000.png", AfterburnerScreenshots.PickLatest(files, "ROTTR", Start));
        Assert.Null(AfterburnerScreenshots.PickLatest(files, "TombRaider", Start));
        Assert.Null(AfterburnerScreenshots.PickLatest(files.Take(1), "ROTTR", Start));
    }
}
