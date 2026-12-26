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

    // Values as GPU-Z shows them: iGPUs have the system's DDR memory and no bus interface.
    [Theory]
    [InlineData("Intel(R) Graphics", "DDR5", 0, "N/A", true)] // Core Ultra 9 285K
    [InlineData("Intel(R) HD Graphics 4000", "DDR3", 0, "N/A", true)] // 3rd gen Core
    [InlineData("Intel UHD Graphics 770", "System Shared", 0, "", true)]
    [InlineData("NVIDIA GeForce GT 730", "DDR3", 2048, "PCIe x8 2.0 @ x8 2.0", false)]
    [InlineData("NVIDIA GeForce GT 1030", "DDR4", 2048, "PCIe x4 3.0 @ x4 3.0", false)]
    [InlineData("NVIDIA GeForce 8400 GS", "DDR2", 512, "PCI-E 1.0 x16 @ x16 1.0", false)]
    [InlineData("NVIDIA GeForce FX 5200", "DDR", 128, "AGP 8x", false)]
    [InlineData("NVIDIA GeForce GTX 750", "GDDR5", 1024, "", false)]
    public void A_GPU_is_integrated_only_with_system_memory_and_no_expansion_bus(
        string name, string memoryType, int memoryMb, string busInterface, bool integrated)
    {
        var card = new GpuZCard(name, "", "", memoryType, memoryMb, "", busInterface);

        Assert.Equal(integrated, card.IsIntegrated);
    }

    [Fact]
    public void A_DDR3_card_is_picked_over_the_iGPU()
    {
        var cards = new[]
        {
            new GpuZCard("Intel(R) HD Graphics 530", "Intel", "8086", "DDR4", 0, "0:2:0", "N/A"),
            new GpuZCard("NVIDIA GeForce GT 730", "NVIDIA", "10DE", "DDR3", 2048, "1:0:0", "PCIe x8 2.0 @ x8 2.0"),
        };

        Assert.Equal("NVIDIA GeForce GT 730", GpuZDump.PickDiscrete(cards)!.Name);
        Assert.Equal(["Intel(R) HD Graphics 530"], cards.Where(c => c.IsIntegrated).Select(c => c.Name));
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

    [Theory]
    [InlineData("PCIe x16 3.0 @ x16 3.0", 16, 16, false)]
    [InlineData("PCIe x16 3.0 @ x16 1.1", 16, 16, false)] // idle PCIe 1.1 is normal: versions are ignored
    [InlineData("PCIe x16 4.0 @ x8 4.0", 16, 8, true)]
    [InlineData("PCIe x16 3.0 @ x4 1.1", 16, 4, true)]
    [InlineData("PCIe x16 2.0 @ x1 1.1", 16, 1, true)]
    [InlineData("PCIe x8 4.0 @ x8 1.1", 8, 8, false)] // an x8 card in x8 is fine
    [InlineData("pcie x4 4.0 @ x4 4.0", 4, 4, false)]
    public void Pcie_link_widths_are_read_from_the_bus_interface(string bus, int supported, int current, bool narrowed)
    {
        var link = PcieLink.Parse(bus)!;

        Assert.Equal(supported, link.SupportedWidth);
        Assert.Equal(current, link.CurrentWidth);
        Assert.Equal(narrowed, link.IsNarrowed);
        Assert.Equal($"x{current}", link.Suffix);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("AGP 8x")]
    [InlineData("PCI")]
    [InlineData("PCIe x16 3.0")]
    public void Non_PCIe_or_incomplete_bus_interfaces_give_no_link(string? bus)
    {
        Assert.Null(PcieLink.Parse(bus));
    }

    [Theory]
    [InlineData("", "PCIe x16 3.0 @ x8 3.0", null, "x8")]
    [InlineData("x4", "PCIe x16 3.0 @ x8 3.0", "x4", "x8")]
    [InlineData("OC", "PCIe x16 3.0 @ x8 3.0", null, "OC x8")]
    [InlineData("OC x8", "PCIe x16 3.0 @ x8 3.0", "x8", "OC x8")]
    [InlineData("x8", "PCIe x16 3.0 @ x16 1.1", "x8", "")] // card reseated: the detected width goes away
    [InlineData("OC", "PCIe x16 3.0 @ x16 1.1", null, "OC")]
    [InlineData("x8", "PCIe x8 4.0 @ x8 4.0", null, "x8")] // typed by hand, not ours to remove
    [InlineData("OC", "", null, "OC")]
    public void Suffix_follows_the_detected_link(string current, string bus, string? previousAuto, string expected)
    {
        Assert.Equal(expected, PcieLink.ApplyToSuffix(current, PcieLink.Parse(bus), previousAuto));
    }

    [Fact]
    public void Dump_cards_carry_their_link()
    {
        Assert.False(Assert.Single(LoadFixture("single_card.xml")).PcieLink!.IsNarrowed);

        var narrowed = GpuZDump.PickDiscrete(LoadFixture("igpu_first.xml"))!.PcieLink!;
        Assert.True(narrowed.IsNarrowed);
        Assert.Equal("x8", narrowed.Suffix);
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

    [Fact]
    public void Without_a_driver_the_name_is_windows_placeholder_and_the_GPUs_own_name_still_reads()
    {
        var named = Assert.Single(LoadFixture("single_card.xml"));
        var card = Assert.Single(GpuZDump.Parse(
            "<gpuz_dump><card><cardname>Microsoft Basic Display Adapter</cardname><gpuname>GP108</gpuname><businterface>PCIe x4 3.0 @ x4 3.0</businterface></card></gpuz_dump>"));

        Assert.False(named.HasNoDriver);
        Assert.Equal("GM107", named.GpuName);
        Assert.True(card.HasNoDriver);
        Assert.Equal("GP108", card.GpuName);
        Assert.Contains("no driver", Assert.Single(CardCheck.Reasons(card, "GT 1030")));
    }
}
