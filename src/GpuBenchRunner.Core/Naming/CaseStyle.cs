namespace GpuBenchRunner.Core.Naming;

/// <summary>How the words of a generated file name are cased. Words are always joined with "_".</summary>
public enum CaseStyle
{
    /// <summary>Every word lowercased: <c>gpu_z_galax_gtx_750_slim_oc</c>.</summary>
    LowerSnake,

    /// <summary>
    /// First letter of each word uppercased, the rest kept as typed, so "GTX" and "FurMark" survive:
    /// <c>Galax_GTX_750_Slim_FurMark_10_Mins</c>.
    /// </summary>
    TitleCase,
}
