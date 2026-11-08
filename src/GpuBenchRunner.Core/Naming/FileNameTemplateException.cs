namespace GpuBenchRunner.Core.Naming;

/// <summary>Thrown when a filename template is invalid or produces an empty name.</summary>
public sealed class FileNameTemplateException(string message) : Exception(message);
