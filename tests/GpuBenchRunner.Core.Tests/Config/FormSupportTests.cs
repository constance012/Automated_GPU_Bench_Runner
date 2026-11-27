using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Jobs;
using GpuBenchRunner.Core.Naming;

namespace GpuBenchRunner.Core.Tests.Config;

/// <summary>Saving config.local.json, the autofill history and the pre-start checks behind the job form.</summary>
public sealed class FormSupportTests : IDisposable
{
    private static readonly CardInfo Card = new("Galax", "GTX 750", "Slim", "OC");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static AppConfig Example() =>
        ConfigLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "config", ConfigLoader.ExampleFileName));

    private void CopyExampleToDir() =>
        File.Copy(Path.Combine(AppContext.BaseDirectory, "config", ConfigLoader.ExampleFileName),
            Path.Combine(Directory.CreateDirectory(_dir).FullName, ConfigLoader.ExampleFileName));

    [Fact]
    public void Local_values_are_laid_over_the_example()
    {
        CopyExampleToDir();
        ConfigLoader.SetLocalStepValue(_dir, "furmark", "exePath", @"I:\Tools\FurMark_win64\furmark.exe");
        ConfigLoader.SetLocalStepValue(_dir, "furmark", "localFolder", @"E:\Synced\FurMark");
        ConfigLoader.SetLocalValue(_dir, ["teraBox", "clientExePath"], @"I:\TeraBox\terabox.exe");

        var (loaded, source) = ConfigLoader.Load(_dir, _dir);
        var furmark = loaded.GetStep("furmark")!;

        Assert.EndsWith(" + " + Path.Combine(_dir, ConfigLoader.LocalFileName), source);
        Assert.Equal(@"I:\Tools\FurMark_win64\furmark.exe", furmark.ExePath);
        Assert.Equal(@"E:\Synced\FurMark", furmark.LocalFolder);
        Assert.Equal(@"I:\TeraBox\terabox.exe", loaded.TeraBox.ClientExePath);
        // Everything the local file does not set still comes from the example.
        Assert.Equal(Example().GetStep("furmark")!.Args, furmark.Args);
        Assert.Equal(CaseStyle.AsTyped, furmark.CaseStyle);
        Assert.Equal(["gpuz", "furmark", "occt", "heaven", "game"], loaded.Steps.Select(s => s.Id));
        Assert.Empty(loaded.Validate());
    }

    [Fact]
    public void Local_file_only_holds_the_values_set_from_the_form()
    {
        ConfigLoader.SetLocalStepValue(_dir, "furmark", "exePath", @"I:\a.exe");
        ConfigLoader.SetLocalStepValue(_dir, "furmark", "localFolder", @"E:\out");
        ConfigLoader.SetLocalStepValue(_dir, "gpuz", "exePath", @"I:\g.exe");

        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, ConfigLoader.LocalFileName)))!;
        var steps = json["steps"]!.AsArray();

        Assert.Equal(2, steps.Count);
        Assert.Equal(["id", "exePath", "localFolder"], steps[0]!.AsObject().Select(p => p.Key));
        Assert.Null(json["watchdog"]);
    }

    [Fact]
    public void Hand_edited_local_keys_survive_a_save()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, ConfigLoader.LocalFileName), """
            // bench PC overrides
            { "watchdog": { "pollSeconds": 5 }, "steps": [ { "id": "FurMark", "durationSeconds": 900 } ] }
            """);

        ConfigLoader.SetLocalStepValue(_dir, "furmark", "exePath", @"I:\f.exe");
        CopyExampleToDir();
        var (loaded, _) = ConfigLoader.Load(_dir, _dir);

        Assert.Equal(5, loaded.Watchdog.PollSeconds);
        Assert.Equal(95, loaded.Watchdog.MaxTemperatureC);
        Assert.Equal(900, loaded.GetStep("furmark")!.DurationSeconds);
        Assert.Equal(@"I:\f.exe", loaded.GetStep("furmark")!.ExePath);
    }

    [Fact]
    public void Local_file_alone_is_enough()
    {
        File.Copy(Path.Combine(AppContext.BaseDirectory, "config", ConfigLoader.ExampleFileName),
            Path.Combine(Directory.CreateDirectory(_dir).FullName, ConfigLoader.LocalFileName));

        var (loaded, source) = ConfigLoader.Load(_dir, _dir);

        Assert.EndsWith(ConfigLoader.LocalFileName, source);
        Assert.Equal(5, loaded.Steps.Count);
    }

    [Fact]
    public void History_keeps_the_latest_value_first_without_duplicates()
    {
        var history = new FormHistory();
        FormHistory.Remember(history.Variants, "Slim");
        FormHistory.Remember(history.Variants, "Dual");
        FormHistory.Remember(history.Variants, " slim ");
        FormHistory.Remember(history.Variants, "  ");

        Assert.Equal(["slim", "Dual"], history.Variants);
    }

    [Fact]
    public void History_is_capped()
    {
        var list = new List<string>();
        for (var i = 0; i < FormHistory.MaxEntriesPerField + 5; i++)
            FormHistory.Remember(list, "v" + i);

        Assert.Equal(FormHistory.MaxEntriesPerField, list.Count);
        Assert.Equal("v" + (FormHistory.MaxEntriesPerField + 4), list[0]);
    }

    [Fact]
    public void History_saves_and_loads()
    {
        var history = new FormHistory();
        FormHistory.Remember(history.Suffixes, "OC");
        history.Save(_dir);

        Assert.Equal(["OC"], FormHistory.Load(_dir).Suffixes);
    }

    [Fact]
    public void Missing_or_broken_history_loads_empty()
    {
        Assert.Empty(FormHistory.Load(_dir).Brands);
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, FormHistory.FileName), "{ not json");
        Assert.Empty(FormHistory.Load(_dir).Brands);
    }

    [Fact]
    public void Validator_accepts_a_complete_job()
    {
        Assert.Empty(JobValidator.Validate(Example(), Card, ["gpuz", "furmark"], _ => true));
    }

    [Fact]
    public void Validator_reports_missing_card_fields_steps_and_executables()
    {
        var problems = JobValidator.Validate(Example(), new CardInfo("", ""), [], _ => true);
        Assert.Contains("Brand is empty.", problems);
        Assert.Contains("Model is empty.", problems);
        Assert.Contains("No step is checked.", problems);

        problems = JobValidator.Validate(Example(), Card, ["furmark"], _ => false);
        Assert.Contains(problems, p => p.StartsWith("FurMark 2: executable not found"));
    }

    [Fact]
    public void Unchecked_steps_do_not_need_an_executable()
    {
        var config = Example();
        config.GetStep("occt")!.ExePath = "";

        Assert.Empty(JobValidator.Validate(config, Card, ["furmark"], p => p.EndsWith("furmark.exe")));
    }

    [Fact]
    public void Output_folder_inside_staging_is_rejected()
    {
        var config = Example();
        config.StagingFolder = @"D:\GpuBench";

        Assert.Contains(JobValidator.Validate(config, Card, ["furmark"], _ => true), p => p.Contains("inside the staging folder"));
    }

    [Fact]
    public void Empty_staging_folder_uses_local_app_data()
    {
        Assert.Equal(AppConfig.DefaultStagingFolder, new AppConfig().ResolveStagingFolder());
        Assert.EndsWith(@"GpuBenchRunner\staging", AppConfig.DefaultStagingFolder);
    }
}
