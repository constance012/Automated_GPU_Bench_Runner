namespace GpuBenchRunner.Core.Naming;

/// <summary>How the words of a generated file name are cased. Words are always joined with "_".</summary>
public enum CaseStyle
{
    /// <summary>Every word lowercased: <c>gpu_z_galax_gtx_750_slim_oc</c>.</summary>
    LowerSnake,

    /// <summary>
    /// Every word kept exactly as typed in the form and the template, so the operator decides the case:
    /// <c>Galax_GTX_750_Slim_OC_FurMark_10_Mins</c>.
    /// </summary>
    AsTyped,
}
