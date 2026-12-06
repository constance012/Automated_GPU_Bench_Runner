using GpuBenchRunner.Core.GpuZ;

namespace GpuBenchRunner.Core.Tests.GpuZ;

public class CardCheckTests
{
    [Theory]
    [InlineData("NVIDIA GeForce GTX 1080 Ti", "GTX 1080 Ti", true)]
    [InlineData("NVIDIA GeForce GTX 1080 Ti", "gtx 1080ti", true)]
    [InlineData("NVIDIA GeForce GTX 1080 Ti", "GTX 1080 Ti 11GB", true)]
    [InlineData("AMD Radeon RX 580", "RX 580", true)]
    [InlineData("NVIDIA GeForce GTX 1080 Ti", "GTX 1080", false)]
    [InlineData("NVIDIA GeForce GTX 1080", "GTX 1080 Ti", false)]
    [InlineData("AMD Radeon HD 6800 Series", "HD 6870", false)]
    [InlineData("NVIDIA GeForce GTX 750", "GTX 750 Ti", false)]
    public void Models_match_ignoring_vendor_words_case_spacing_and_memory_size(string detected, string model, bool same) =>
        Assert.Equal(same, CardCheck.SameModel(detected, model));

    [Fact]
    public void A_matching_card_on_all_its_lanes_needs_no_question()
    {
        var card = Card("NVIDIA GeForce GTX 1080 Ti", "PCIe x16 3.0 @ x16 1.1");
        Assert.Empty(CardCheck.Reasons(card, "GTX 1080 Ti"));
    }

    [Fact]
    public void A_different_model_and_a_narrower_link_are_both_asked_about()
    {
        var card = Card("NVIDIA GeForce GTX 1080 Ti", "PCIe x16 3.0 @ x8 3.0");

        var reasons = CardCheck.Reasons(card, "GTX 1070");

        Assert.Equal(2, reasons.Count);
        Assert.Contains("GPU-Z detected GTX 1080 Ti (NVIDIA GeForce GTX 1080 Ti), but the Model is GTX 1070.", reasons[0]);
        Assert.StartsWith("The card runs on PCIe x8 of the x16 it supports", reasons[1]);
    }

    [Fact]
    public void Without_a_detection_or_a_model_there_is_nothing_to_compare()
    {
        Assert.Empty(CardCheck.Reasons(null, "GTX 1070"));
        Assert.Empty(CardCheck.Reasons(Card("NVIDIA GeForce GTX 1080 Ti", ""), " "));
    }

    private static GpuZCard Card(string name, string bus) => new(name, "NVIDIA", "10DE", "GDDR5X", 11264, "1:0:0", bus);
}
