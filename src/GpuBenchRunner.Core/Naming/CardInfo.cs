namespace GpuBenchRunner.Core.Naming;

/// <summary>
/// The card being tested, as entered (or pre-filled from GPU-Z) in the job form.
/// Example: Brand "Galax", Model "GTX 750", Variant "Slim", Suffix "OC".
/// </summary>
public sealed record CardInfo(string Brand, string Model, string Variant = "", string Suffix = "");
