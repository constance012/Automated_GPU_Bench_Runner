using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Naming;

namespace GpuBenchRunner.Core.Jobs;

/// <summary>Checks everything Start needs. The form keeps Start disabled while this returns problems.</summary>
public static class JobValidator
{
    public const string GameStepId = "game";

    public static IReadOnlyList<string> Validate(
        AppConfig config,
        CardInfo card,
        IReadOnlyCollection<string> checkedStepIds,
        Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(card.Brand))
            problems.Add("Brand is empty.");
        if (string.IsNullOrWhiteSpace(card.Model))
            problems.Add("Model is empty.");
        if (checkedStepIds.Count == 0)
            problems.Add("No step is checked.");

        foreach (var id in checkedStepIds)
        {
            var step = config.GetStep(id);
            if (step is null)
            {
                problems.Add($"Unknown step '{id}'.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(step.ExePath))
                problems.Add($"{step.DisplayName}: choose its executable.");
            else if (!fileExists(step.ExePath))
                problems.Add($"{step.DisplayName}: executable not found at {step.ExePath}.");

            if (string.IsNullOrWhiteSpace(step.LocalFolder))
                problems.Add($"{step.DisplayName}: choose its output folder.");

            if (step.Id.Equals(GameStepId, StringComparison.OrdinalIgnoreCase))
            {
                if (Steam.SteamGames.Find(step.GetOption("game", string.Empty)) is null)
                    problems.Add($"{step.DisplayName}: choose a game.");
                if (string.IsNullOrWhiteSpace(step.GetOption("preset", string.Empty)))
                    problems.Add($"{step.DisplayName}: save a graphics preset for the game (Save preset), then pick it.");
            }

            if (string.IsNullOrWhiteSpace(card.Brand) || string.IsNullOrWhiteSpace(card.Model))
                continue;

            try
            {
                var final = Path.GetFullPath(step.BuildOutputPath(card));
                var staging = Path.GetFullPath(config.ResolveStagingFolder());
                if (final.StartsWith(staging.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    problems.Add($"{step.DisplayName}: the output folder is inside the staging folder.");
            }
            catch (Exception ex) when (ex is ArgumentException or FileNameTemplateException or NotSupportedException)
            {
                problems.Add($"{step.DisplayName}: {ex.Message}");
            }
        }

        foreach (var error in config.Validate())
        {
            if (!problems.Contains(error))
                problems.Add(error);
        }

        return problems;
    }
}
