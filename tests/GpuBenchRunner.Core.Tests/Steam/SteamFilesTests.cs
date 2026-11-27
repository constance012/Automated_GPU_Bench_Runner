using GpuBenchRunner.Core.Steam;

namespace GpuBenchRunner.Core.Tests.Steam;

/// <summary>Steam's VDF files, written by hand in the format Steam uses (no real account names or IDs).</summary>
public sealed class SteamFilesTests : IDisposable
{
    private const string LibraryFolders = """
        "libraryfolders"
        {
        	"0"
        	{
        		"path"		"I:\\Steam"
        		"label"		""
        		"apps"
        		{
        			"228980"		"417054934"
        		}
        	}
        	"1"
        	{
        		"path"		"H:\\SteamLibrary"
        		"apps"
        		{
        			"391220"		"25640042218"
        		}
        	}
        }
        """;

    private const string OneAccount = "\"users\"\r\n{\r\n\t\"76561190000000001\"\r\n\t{\r\n\t\t\"AccountName\"\t\t\"bench\"\r\n\t\t\"PersonaName\"\t\t\"Bench {PC}\"\r\n\t\t\"RememberPassword\"\t\t\"1\"\r\n\t\t\"WantsOfflineMode\"\t\t\"0\"\r\n\t\t\"SkipOfflineModeWarning\"\t\t\"0\"\r\n\t\t\"AutoLogin\"\t\t\"1\"\r\n\t\t\"timestamp\"\t\t\"1795747841\"\r\n\t}\r\n}\r\n";

    private const string TwoAccounts = """
        "users"
        {
        	"76561190000000001"
        	{
        		"AccountName"		"old"
        		"WantsOfflineMode"		"1"
        		"MostRecent"		"0"
        	}
        	"76561190000000002"
        	{
        		"AccountName"		"bench"
        		"MostRecent"		"1"
        	}
        }
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Vdf_reads_blocks_values_escapes_and_comments()
    {
        var root = Vdf.Parse("// a comment\n\"a\" { \"path\" \"C:\\\\Games\\\\x\" \"quote\" \"say \\\"hi\\\"\" \"b\" { \"c\" \"1\" } }");

        var a = root["A"]!;
        Assert.Equal(@"C:\Games\x", a.Get("path"));
        Assert.Equal("say \"hi\"", a.Get("quote"));
        Assert.Equal("1", a["b"]!.Get("c"));
        Assert.Null(a.Get("missing"));
    }

    [Fact]
    public void Vdf_refuses_an_unbalanced_file()
    {
        Assert.Throws<FormatException>(() => Vdf.Parse("\"a\" { \"b\" \"1\" } }"));
        Assert.Throws<FormatException>(() => Vdf.Parse("\"a\" \"unclosed"));
    }

    [Fact]
    public void Every_library_folder_is_listed()
    {
        Assert.Equal([@"I:\Steam", @"H:\SteamLibrary"], SteamLibrary.LibraryPaths(LibraryFolders));
    }

    [Fact]
    public void A_manifest_names_the_game_folder()
    {
        const string manifest = "\"AppState\"\n{\n\t\"appid\"\t\t\"391220\"\n\t\"name\"\t\t\"Rise of the Tomb Raider\"\n\t\"installdir\"\t\t\"Rise of the Tomb Raider\"\n}\n";

        Assert.Equal("Rise of the Tomb Raider", SteamLibrary.InstallDir(manifest));
        Assert.Null(SteamLibrary.InstallDir("\"AppState\" { \"appid\" \"1\" }"));
    }

    [Fact]
    public void A_game_is_found_in_whichever_library_holds_it()
    {
        var steam = Path.Combine(_root, "Steam");
        var library = Path.Combine(_root, "SteamLibrary");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
            $"\"libraryfolders\" {{ \"0\" {{ \"path\" \"{Escape(steam)}\" }} \"1\" {{ \"path\" \"{Escape(library)}\" }} }}");
        var game = Path.Combine(library, "steamapps", "common", "Rise of the Tomb Raider");
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(library, "steamapps", "appmanifest_391220.acf"), "\"AppState\" { \"installdir\" \"Rise of the Tomb Raider\" }");
        File.WriteAllText(Path.Combine(game, "ROTTR.exe"), string.Empty);

        Assert.Equal(Path.Combine(game, "ROTTR.exe"), SteamLibrary.FindGameExe(steam, SteamGames.RiseOfTheTombRaider));
        Assert.Null(SteamLibrary.FindGameExe(steam, SteamGames.ShadowOfTheTombRaider));
    }

    [Fact]
    public void The_games_have_their_short_names_app_IDs_and_exes()
    {
        Assert.Equal(["TR2013", "RotTR", "SotTR"], SteamGames.All.Select(g => g.Id));
        Assert.Equal([203160, 391220, 750920], SteamGames.All.Select(g => g.AppId));
        Assert.Equal(["TombRaider", "ROTTR", "SOTTR"], SteamGames.All.Select(g => g.ProcessName));
        Assert.Same(SteamGames.RiseOfTheTombRaider, SteamGames.Find(" rottr "));
        Assert.Null(SteamGames.Find(""));
    }

    [Fact]
    public void Offline_mode_is_read_from_the_account_Steam_signs_in_with()
    {
        Assert.False(SteamLoginUsers.IsOffline(OneAccount));
        Assert.True(SteamLoginUsers.IsOffline(OneAccount.Replace("\"WantsOfflineMode\"\t\t\"0\"", "\"WantsOfflineMode\"\t\t\"1\"")));

        // The most recent account counts, not the first one.
        Assert.False(SteamLoginUsers.IsOffline(TwoAccounts));
        Assert.Null(SteamLoginUsers.IsOffline("\"users\" { }"));
    }

    [Fact]
    public void Setting_offline_changes_only_the_two_lines()
    {
        var changed = SteamLoginUsers.SetOffline(OneAccount);

        Assert.Equal(
            OneAccount
                .Replace("\"WantsOfflineMode\"\t\t\"0\"", "\"WantsOfflineMode\"\t\t\"1\"")
                .Replace("\"SkipOfflineModeWarning\"\t\t\"0\"", "\"SkipOfflineModeWarning\"\t\t\"1\""),
            changed);
        Assert.True(SteamLoginUsers.IsOffline(changed));
    }

    [Fact]
    public void Missing_offline_lines_are_added_to_the_right_account()
    {
        var changed = SteamLoginUsers.SetOffline(TwoAccounts);
        var accounts = Vdf.Parse(changed)["users"]!.Children;

        Assert.Equal("1", accounts[1].Get("WantsOfflineMode"));
        Assert.Equal("1", accounts[1].Get("SkipOfflineModeWarning"));
        Assert.Equal("bench", accounts[1].Get("AccountName"));
        Assert.Null(accounts[0].Get("SkipOfflineModeWarning"));
        Assert.Contains("\t\t\"MostRecent\"\t\t\"1\"\n\t\t\"WantsOfflineMode\"\t\t\"1\"\n\t\t\"SkipOfflineModeWarning\"\t\t\"1\"\n\t}", changed.Replace("\r\n", "\n"));
        Assert.True(SteamLoginUsers.IsOffline(changed));
    }

    private static string Escape(string path) => path.Replace(@"\", @"\\");
}
