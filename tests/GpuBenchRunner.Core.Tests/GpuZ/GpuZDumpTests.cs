using GpuBenchRunner.Core.GpuZ;
using GpuBenchRunner.Core.Steps;

namespace GpuBenchRunner.Core.Tests.GpuZ;

public class GpuZDumpTests
{
    private static IReadOnlyList<GpuZCard> LoadFixture(string name) =>
        GpuZDump.Load(Path.Combine(AppContext.BaseDirectory, "Fixtures", "GpuZ", name));

    [Fact]
    public void Dump_is_read()
    {
        var card = Assert.Single(LoadFixture("single_card.xml"));

        Assert.Equal("NVIDIA GeForce GTX 750", card.Name);
        Assert.Equal("NVIDIA", card.Vendor);
        Assert.Equal("GDDR5", card.MemoryType);
        Assert.Equal(1024, card.MemorySizeMb);
        Assert.Equal("1 GB", card.MemorySizeText);
        Assert.False(card.IsIntegrated);
    }

    [Fact]
    public void Discrete_card_is_picked_over_an_integrated_one_listed_first()
    {
        var cards = LoadFixture("igpu_first.xml");

        Assert.True(cards[0].IsIntegrated);
        Assert.Equal("NVIDIA GeForce RTX 3060 Ti", GpuZDump.PickDiscrete(cards)!.Name);
    }

    [Fact]
    public void Only_integrated_cards_fall_back_to_the_first()
    {
        var cards = new[] { new GpuZCard("AMD Radeon Graphics", "AMD", "1002", "DDR5", 512, "0:8:0") };
        Assert.Equal("AMD Radeon Graphics", GpuZDump.PickDiscrete(cards)!.Name);
    }

    [Fact]
    public void Intel_Arc_with_GDDR6_counts_as_discrete()
    {
        Assert.False(new GpuZCard("Intel Arc A770", "Intel", "8086", "GDDR6", 16384, "3:0:0").IsIntegrated);
    }

    [Theory]
    [InlineData("NVIDIA GeForce GTX 1080 Ti", "GTX 1080 Ti")]
    [InlineData("NVIDIA GeForce GTX 750", "GTX 750")]
    [InlineData("AMD Radeon RX 580", "RX 580")]
    [InlineData("NVIDIA TITAN Xp", "TITAN Xp")]
    [InlineData("Radeon", "Radeon")]
    public void Model_is_suggested_without_vendor_words(string cardName, string expected)
    {
        Assert.Equal(expected, GpuZDump.SuggestModel(cardName));
    }

    [Theory]
    [InlineData(1536, "1.5 GB")]
    [InlineData(2048, "2 GB")]
    [InlineData(512, "512 MB")]
    public void Memory_size_text(int mb, string expected)
    {
        Assert.Equal(expected, new GpuZCard("x", "x", "x", "GDDR5", mb, "x").MemorySizeText);
    }

    [Fact]
    public void Non_dump_xml_is_rejected()
    {
        Assert.Throws<FormatException>(() => GpuZDump.Parse("<other/>"));
    }

    [Fact]
    public void Card_list_item_is_found_exactly_then_by_containment()
    {
        string[] items = ["Intel UHD Graphics 770", "NVIDIA GeForce RTX 3060 Ti"];

        Assert.Equal(1, GpuZStep.FindCard(items, "nvidia geforce rtx 3060 ti"));
        Assert.Equal(1, GpuZStep.FindCard(items, "RTX 3060"));
        Assert.Equal(-1, GpuZStep.FindCard(items, "RX 580"));
    }
}
