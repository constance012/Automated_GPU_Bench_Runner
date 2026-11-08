using GpuBenchRunner.Core.Naming;

namespace GpuBenchRunner.Core.Tests.Naming;

public class FileNameBuilderTests
{
    private static readonly CardInfo Galax = new("Galax", "GTX 750", "Slim", "OC");

    // The four example names from the spec, one card, four templates.
    [Theory]
    [InlineData("gpu_z_{brand}_{model}_{variant}_{suffix}", CaseStyle.LowerSnake, "gpu_z_galax_gtx_750_slim_oc.png")]
    [InlineData("{brand}_{model}_{variant}_FurMark_10_Mins", CaseStyle.TitleCase, "Galax_GTX_750_Slim_FurMark_10_Mins.png")]
    [InlineData("{brand}_{model}_{variant}_OCCT_Vram_Test", CaseStyle.TitleCase, "Galax_GTX_750_Slim_OCCT_Vram_Test.png")]
    [InlineData("{brand}_{model}_{variant}_Stock_Performance", CaseStyle.TitleCase, "Galax_GTX_750_Slim_Stock_Performance.png")]
    public void Spec_examples_are_reproduced(string template, CaseStyle style, string expected)
    {
        Assert.Equal(expected, FileNameBuilder.BuildFileName(template, Galax, style));
    }

    [Fact]
    public void Empty_suffix_leaves_no_trailing_separator()
    {
        var card = Galax with { Suffix = "" };
        var name = FileNameBuilder.BuildBaseName("gpu_z_{brand}_{model}_{variant}_{suffix}", card, CaseStyle.LowerSnake);
        Assert.Equal("gpu_z_galax_gtx_750_slim", name);
    }

    [Fact]
    public void Empty_variant_in_the_middle_collapses_separators()
    {
        var card = new CardInfo("Galax", "GTX 750");
        var name = FileNameBuilder.BuildBaseName("{brand}_{model}_{variant}_FurMark_10_Mins", card, CaseStyle.TitleCase);
        Assert.Equal("Galax_GTX_750_FurMark_10_Mins", name);
    }

    [Fact]
    public void TitleCase_uppercases_first_letter_and_keeps_the_rest()
    {
        var card = new CardInfo("galax", "gtx 750", "slim");
        var name = FileNameBuilder.BuildBaseName("{brand}_{model}_{variant}_FurMark", card, CaseStyle.TitleCase);
        Assert.Equal("Galax_Gtx_750_Slim_FurMark", name);
    }

    [Fact]
    public void LowerSnake_lowercases_literals_too()
    {
        var name = FileNameBuilder.BuildBaseName("GPU_Z_{brand}", Galax, CaseStyle.LowerSnake);
        Assert.Equal("gpu_z_galax", name);
    }

    [Theory]
    [InlineData("RTX 3060-Ti", "Asus_RTX_3060_Ti_Dual")]
    [InlineData("  RTX   3060  Ti ", "Asus_RTX_3060_Ti_Dual")]
    [InlineData("RTX 3060 Ti (LHR)", "Asus_RTX_3060_Ti_LHR_Dual")]
    [InlineData("RTX/3060:Ti?*", "Asus_RTX_3060_Ti_Dual")]
    public void Separators_and_invalid_characters_become_single_underscores(string model, string expected)
    {
        var card = new CardInfo("Asus", model, "Dual");
        Assert.Equal(expected, FileNameBuilder.BuildBaseName("{brand}_{model}_{variant}", card, CaseStyle.TitleCase));
    }

    [Fact]
    public void Dots_and_plus_inside_words_are_kept_but_edge_dots_are_trimmed()
    {
        var card = new CardInfo("Zotac", "GT 1030 2.0GB", "LP+", "..OC..");
        var name = FileNameBuilder.BuildBaseName("{brand}_{model}_{variant}_{suffix}", card, CaseStyle.TitleCase);
        Assert.Equal("Zotac_GT_1030_2.0GB_LP+_OC", name);
    }

    [Fact]
    public void Tokens_are_case_insensitive_and_may_have_spaces()
    {
        var name = FileNameBuilder.BuildBaseName("{Brand}_{ MODEL }", Galax, CaseStyle.TitleCase);
        Assert.Equal("Galax_GTX_750", name);
    }

    [Fact]
    public void Result_is_a_valid_windows_file_name()
    {
        var card = new CardInfo("A<B>", "C:D\"E", "F|G", "H\\I/J");
        var name = FileNameBuilder.BuildFileName("{brand}_{model}_{variant}_{suffix}", card, CaseStyle.TitleCase);
        Assert.Equal(-1, name.IndexOfAny(Path.GetInvalidFileNameChars()));
        Assert.Equal("A_B_C_D_E_F_G_H_I_J.png", name);
    }

    [Theory]
    [InlineData("{brand}_{color}")]
    [InlineData("{}")]
    public void Unknown_token_is_rejected(string template)
    {
        var ex = Assert.Throws<FileNameTemplateException>(() => FileNameBuilder.Validate(template));
        Assert.Contains("Unknown token", ex.Message);
    }

    [Theory]
    [InlineData("{brand")]
    [InlineData("brand}")]
    [InlineData("{{brand}}")]
    public void Unbalanced_braces_are_rejected(string template)
    {
        Assert.Throws<FileNameTemplateException>(() => FileNameBuilder.Validate(template));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Empty_template_is_rejected(string? template)
    {
        Assert.Throws<FileNameTemplateException>(() => FileNameBuilder.Validate(template));
    }

    [Fact]
    public void Template_that_produces_nothing_is_rejected()
    {
        var card = new CardInfo("", "", "", "");
        Assert.Throws<FileNameTemplateException>(
            () => FileNameBuilder.BuildBaseName("{brand}_{model}_{suffix}", card, CaseStyle.TitleCase));
    }

    [Fact]
    public void BuildPath_combines_folder_and_file_name()
    {
        var path = FileNameBuilder.BuildPath(@"D:\GpuBench\FurMark", "{brand}_{model}_{variant}_FurMark_10_Mins", Galax, CaseStyle.TitleCase);
        Assert.Equal(@"D:\GpuBench\FurMark\Galax_GTX_750_Slim_FurMark_10_Mins.png", path);
    }

    [Fact]
    public void BuildPath_rejects_empty_folder()
    {
        Assert.Throws<ArgumentException>(
            () => FileNameBuilder.BuildPath(" ", "{brand}", Galax, CaseStyle.TitleCase));
    }
}
