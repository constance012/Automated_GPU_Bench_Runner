using System.IO.Compression;
using System.Net;
using System.Text;
using GpuBenchRunner.Core.Drivers;
using Microsoft.Win32;

namespace GpuBenchRunner.Core.Tests.Drivers;

public sealed class DriverTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerDriverTests", Guid.NewGuid().ToString("N")[..8]);

    public DriverTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => DriverCache.TryDeleteFolder(_dir);

    // A hand-made display .inf in the shape of NVIDIA's (not a real one).
    private const string NvidiaInf = """
        ; NVIDIA Windows 10 (64 bit) Display INF file
        [Version]
        Signature   = "$Windows NT$"
        Class       = Display
        DriverVer   = 06/25/2026, 32.0.15.8278 ; the release
        [Manufacturer]
        %NVIDIA_A% = NVIDIA_Devices,NTamd64.10.0
        [NVIDIA_Devices.NTamd64.10.0]
        %NVIDIA_DEV.1B06%           = Section021, PCI\VEN_10DE&DEV_1B06
        %NVIDIA_DEV.1B06.3751.1458% = Section021, pci\ven_10de&dev_1b06&SUBSYS_37511458
        %NVIDIA_DEV.1401%           = Section022, PCI\VEN_10DE&DEV_1401
        ; %NVIDIA_DEV.2882% = Section099, PCI\VEN_10DE&DEV_2882
        """;

    // ---------------------------------------------------------------- hardware IDs and versions

    [Theory]
    [InlineData(@"PCI\VEN_10DE&DEV_1B06&SUBSYS_37511458&REV_A1\4&2A6C8E6&0&0008", @"PCI\VEN_10DE&DEV_1B06")]
    [InlineData(@"pci\ven_1002&dev_67df", @"PCI\VEN_1002&DEV_67DF")]
    [InlineData(@"ROOT\BasicDisplay\0000", null)]
    [InlineData(null, null)]
    public void Hardware_ids_are_cut_to_vendor_and_device(string? id, string? expected) =>
        Assert.Equal(expected, HardwareIds.Normalize(id));

    [Theory]
    [InlineData(@"PCI\VEN_10DE&DEV_1B06", DriverVendor.Nvidia)]
    [InlineData(@"PCI\VEN_1002&DEV_67DF", DriverVendor.Amd)]
    [InlineData(@"PCI\VEN_8086&DEV_3E92", null)]
    public void The_vendor_comes_from_the_vendor_id(string id, DriverVendor? expected) =>
        Assert.Equal(expected, HardwareIds.VendorOf(id));

    [Theory]
    [InlineData("32.0.15.8278", "582.78")]
    [InlineData("21.21.13.4201", "342.01")]
    [InlineData("23.21.13.9135", "391.35")]
    [InlineData("9.18.13.908", "309.08")]
    [InlineData("31.0.15.4757", "547.57")]
    public void NVIDIAs_release_number_comes_from_the_windows_driver_version(string windows, string release) =>
        Assert.Equal(release, DriverVersions.NvidiaRelease(Version.Parse(windows)));

    [Fact]
    public void An_AMD_version_is_shown_as_windows_reports_it() =>
        Assert.Equal("31.0.21921.1000", DriverVersions.Display(DriverVendor.Amd, Version.Parse("31.0.21921.1000")));

    [Theory]
    [InlineData("582.78", "475.14", 1)]
    [InlineData("391.35", "582.78", -1)]
    [InlineData("582.78", "582.78", 0)]
    public void Release_numbers_compare_as_numbers(string a, string b, int sign) =>
        Assert.Equal(sign, Math.Sign(DriverVersions.CompareRelease(a, b)));

    // ---------------------------------------------------------------- .inf files

    [Fact]
    public void An_inf_gives_its_class_version_date_and_cards_without_commented_lines()
    {
        var inf = InfFile.Parse("nv_dispi.inf", NvidiaInf);

        Assert.True(inf.IsDisplay);
        Assert.Equal(new Version(32, 0, 15, 8278), inf.Version);
        Assert.Equal(new DateOnly(2026, 6, 25), inf.Date);
        Assert.Equal([@"PCI\VEN_10DE&DEV_1401", @"PCI\VEN_10DE&DEV_1B06"], inf.HardwareIds.Order());
    }

    // In the shape of one of NVIDIA's board makers' .inf files: every card with its board's SUBSYS.
    private const string NvidiaBoardMakerInf = """
        [Version]
        Class = Display
        DriverVer = 06/25/2026, 32.0.15.8278
        [Manufacturer]
        %NVIDIA_A% = NVIDIA_Devices,NTamd64.10.0
        [NVIDIA_Devices.NTamd64.10.0]
        %NVIDIA_DEV.1D01.0001.1043% = Section001, PCI\VEN_10DE&DEV_1D01&SUBSYS_00011043
        [Section001]
        CopyFiles = nv_files
        """;

    [Fact]
    public void Only_NVIDIAs_inf_for_any_board_is_kept_for_cards_swapped_in_later()
    {
        File.WriteAllText(Path.Combine(_dir, "nv_dispi.inf"), NvidiaInf);
        File.WriteAllText(Path.Combine(_dir, "nvaki.inf"), NvidiaBoardMakerInf);

        Assert.False(InfFile.Parse("nvaki.inf", NvidiaBoardMakerInf).ForAnyBoard);
        Assert.Equal([Path.Combine(_dir, "nv_dispi.inf")], DriverInstaller.InfsForOtherCards(DriverVendor.Nvidia, _dir));
        Assert.Empty(DriverInstaller.InfsForOtherCards(DriverVendor.Amd, _dir));
    }

    // In the shape of an AMD display .inf (not a real one): the models sections list the cards it installs for; other
    // sections may name older cards it doesn't support.
    private const string AmdGcnInf = """
        [Version]
        Class=Display
        DriverVer=05/18/2022, 30.0.13025.1000
        [Manufacturer]
        %ATI% = ATI.Mfg, NTamd64.10.0...16299, NTamd64.10.0
        [ControlFlags]
        ExcludeFromSelect = PCI\VEN_1002&DEV_6738
        [ATI.Mfg.NTamd64.10.0...16299]
        "AMD Radeon HD 7900 Series" = ati2mtag_R575, PCI\VEN_1002&DEV_6798
        "ATI Radeon HD 5800 Series" = ati2mtag_Legacy, PCI\VEN_1002&DEV_6898
        "ATI Radeon HD 4800 Series" = ati2mtag_Legacy, PCI\VEN_1002&DEV_9440&SUBSYS_00000000
        [ATI.Mfg.NTamd64.10.0]
        "AMD Radeon R9 200 Series" = ati2mtag_R575, PCI\VEN_1002&DEV_6810&SUBSYS_00000000
        [ati2mtag_R575]
        FeatureScore=CF
        CopyFiles=DS.Graphics
        AddReg = ati2mtag_SoftwareDeviceSettings
        [ati2mtag_R575.Services]
        AddService = amdkmdag, 0x00000002, ati2mtag_Service_Inst
        [ati2mtag_Legacy]
        FeatureScore=CF
        [ati2mtag_Legacy.Services]
        AddService = ,0x00000002
        [Strings]
        ATI = "Advanced Micro Devices, Inc."
        """;

    private const string HdGcn7970 = @"PCI\VEN_1002&DEV_6798";
    private const string R9270 = @"PCI\VEN_1002&DEV_6810";
    private const string Hd5870 = @"PCI\VEN_1002&DEV_6898";
    private const string Hd6870 = @"PCI\VEN_1002&DEV_6738";
    private const string Hd4870 = @"PCI\VEN_1002&DEV_9440";

    [Fact]
    public void Only_cards_the_models_sections_point_at_a_real_install_count_not_excluded_or_null_driver_ones()
    {
        var inf = InfFile.Parse("c0123.inf", AmdGcnInf);

        Assert.Equal([HdGcn7970, R9270], inf.HardwareIds.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_newer_AMD_package_that_dropped_older_cards_leaves_their_package_alone()
    {
        var terascale = Package(@"amd\15.201.1151.1008", DriverVendor.Amd, "15.201.1151.1008", Hd5870, Hd6870, HdGcn7970);
        var gcn = Package(@"amd\30.0.13025.1000", DriverVendor.Amd, "30.0.13025.1000", [.. InfFile.Parse("c0123.inf", AmdGcnInf).HardwareIds]);
        var r600 = Package(@"amd\8.970.100.9001", DriverVendor.Amd, "8.970.100.9001", Hd4870);

        Assert.Empty(DriverCache.Superseded([terascale, gcn, r600]));
    }

    [Fact]
    public void The_package_being_added_is_kept_even_when_a_cached_newer_one_covers_it()
    {
        Directory.CreateDirectory(Path.Combine(_dir, @"amd\new"));
        Directory.CreateDirectory(Path.Combine(_dir, @"amd\old"));
        var cache = DriverCache.Load(_dir);
        cache.Add(Package(@"amd\new", DriverVendor.Amd, "30.0.13025.1000", HdGcn7970, R9270));

        var pruned = cache.Add(Package(@"amd\old", DriverVendor.Amd, "15.201.1151.1008", HdGcn7970));

        Assert.Empty(pruned);
        Assert.Equal(2, cache.Packages.Count);
    }

    [Fact]
    public void A_package_cached_before_the_fix_gets_its_card_list_read_again()
    {
        var folder = Path.Combine(_dir, @"amd\30.0.13025.1000");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "c0123.inf"), AmdGcnInf);
        var stale = Package(@"amd\30.0.13025.1000", DriverVendor.Amd, "30.0.13025.1000", HdGcn7970, R9270, Hd5870, Hd6870, Hd4870);
        File.WriteAllText(Path.Combine(_dir, DriverCache.IndexFileName),
            System.Text.Json.JsonSerializer.Serialize(new { packages = new[] { stale }, latest = new { } }, Core.Config.ConfigLoader.JsonOptions));

        var cache = DriverCache.Load(_dir);

        var package = Assert.Single(cache.Packages);
        Assert.Equal([HdGcn7970, R9270], package.HardwareIds);
        Assert.Equal(DriverPackage.CurrentCardListFormat, package.CardListFormat);
        Assert.Equal(DriverPackage.CurrentCardListFormat, DriverCache.Load(_dir).Packages.Single().CardListFormat); // saved
    }

    [Fact]
    public void A_UTF16_inf_is_read_too()
    {
        var path = Path.Combine(_dir, "c0123.inf");
        File.WriteAllText(path, NvidiaInf.Replace("10DE", "1002"), Encoding.Unicode);

        var inf = InfFile.Read(path);

        Assert.Equal(new Version(32, 0, 15, 8278), inf.Version);
        Assert.Contains(@"PCI\VEN_1002&DEV_1B06", inf.HardwareIds);
    }

    [Fact]
    public void An_audio_inf_is_not_a_display_inf() =>
        Assert.False(InfFile.Parse("nvhda.inf", "[Version]\nClass=MEDIA\nDriverVer=01/01/2026,1.4.5.6\n").IsDisplay);

    // ---------------------------------------------------------------- the cache

    private static DriverPackage Package(string id, DriverVendor vendor, string version, params string[] ids) => new()
    {
        Id = id,
        Vendor = vendor,
        Version = version,
        DisplayVersion = DriverVersions.Display(vendor, Version.Parse(version)),
        HardwareIds = [.. ids],
    };

    private const string Gtx1080Ti = @"PCI\VEN_10DE&DEV_1B06";
    private const string Gtx960 = @"PCI\VEN_10DE&DEV_1401";
    private const string Gtx760 = @"PCI\VEN_10DE&DEV_1187";

    [Fact]
    public void An_older_package_goes_only_once_a_newer_one_lists_all_its_cards()
    {
        var kepler = Package(@"nvidia\475.14", DriverVendor.Nvidia, "30.0.14.7514", Gtx760, Gtx960, Gtx1080Ti);
        var maxwellPascal = Package(@"nvidia\582.78", DriverVendor.Nvidia, "32.0.15.8278", Gtx960, Gtx1080Ti);
        var older = Package(@"nvidia\566.36", DriverVendor.Nvidia, "32.0.15.6636", Gtx960, Gtx1080Ti);
        var amd = Package(@"amd\22.6.1", DriverVendor.Amd, "30.0.13025.1000", @"PCI\VEN_1002&DEV_67DF");

        var superseded = DriverCache.Superseded([kepler, maxwellPascal, older, amd]);

        var only = Assert.Single(superseded); // 475.14 stays: it is still the newest for the GTX 760
        Assert.Same(older, only.Old);
        Assert.Same(maxwellPascal, only.By);
    }

    [Fact]
    public void A_card_gets_the_newest_package_that_lists_it_and_the_index_is_kept()
    {
        Directory.CreateDirectory(Path.Combine(_dir, @"nvidia\475.14"));
        Directory.CreateDirectory(Path.Combine(_dir, @"nvidia\582.78"));
        var cache = DriverCache.Load(_dir);
        cache.Add(Package(@"nvidia\475.14", DriverVendor.Nvidia, "30.0.14.7514", Gtx760, Gtx960));
        cache.Add(Package(@"nvidia\582.78", DriverVendor.Nvidia, "32.0.15.8278", Gtx960, Gtx1080Ti));
        cache.RememberLatest(Gtx760 + "&SUBSYS_12345678", "475.14");
        cache.Save();

        var reloaded = DriverCache.Load(_dir);

        Assert.Equal("582.78", reloaded.Find(Gtx960)?.DisplayVersion);
        Assert.Equal("475.14", reloaded.Find(Gtx760)?.DisplayVersion);
        Assert.Null(reloaded.Find(@"PCI\VEN_10DE&DEV_2882"));
        Assert.Equal("475.14", reloaded.LatestKnown(Gtx760)?.DisplayVersion);
    }

    [Fact]
    public void The_newest_known_driver_is_the_newer_of_the_cache_and_the_last_lookup()
    {
        Directory.CreateDirectory(Path.Combine(_dir, @"nvidia\566.36"));
        var cache = DriverCache.Load(_dir);
        cache.Add(Package(@"nvidia\566.36", DriverVendor.Nvidia, "32.0.15.6636", Gtx1080Ti));

        Assert.Equal("566.36", cache.NewestKnown(Gtx1080Ti));
        cache.RememberLatest(Gtx1080Ti, "582.78");
        Assert.Equal("582.78", cache.NewestKnown(Gtx1080Ti));
        Assert.Null(cache.NewestKnown(Gtx760));
    }

    [Fact]
    public void A_package_whose_folder_is_gone_is_dropped_from_the_index()
    {
        Directory.CreateDirectory(Path.Combine(_dir, @"nvidia\582.78"));
        var cache = DriverCache.Load(_dir);
        cache.Add(Package(@"nvidia\582.78", DriverVendor.Nvidia, "32.0.15.8278", Gtx1080Ti));
        Directory.Delete(Path.Combine(_dir, @"nvidia\582.78"));

        Assert.Empty(DriverCache.Load(_dir).Packages);
    }

    // ---------------------------------------------------------------- adding a package

    private string FakeNvidiaPackage(string version = "32.0.15.8278")
    {
        var root = Path.Combine(_dir, "source-" + Guid.NewGuid().ToString("N")[..4]);
        Directory.CreateDirectory(Path.Combine(root, "Display.Driver"));
        Directory.CreateDirectory(Path.Combine(root, "HDAudio"));
        Directory.CreateDirectory(Path.Combine(root, "NvApp"));
        File.WriteAllText(Path.Combine(root, "Display.Driver", "nv_dispi.inf"), NvidiaInf.Replace("32.0.15.8278", version));
        File.WriteAllText(Path.Combine(root, "HDAudio", "nvhda.inf"), "[Version]\nClass=MEDIA\nDriverVer=01/01/2026,1.4.5.6\nPCI\\VEN_10DE&DEV_10F0\n");
        File.WriteAllText(Path.Combine(root, "NvApp", "app.dll"), "x");
        File.WriteAllText(Path.Combine(root, "setup.exe"), "x");
        File.WriteAllText(Path.Combine(root, "setup.cfg"), "<manifest>\n\t\t<file name=\"setup.exe\" core=\"true\"/>\n\t\t<file name=\"${{EulaHtmlFile}}\"/>\n</manifest>\n");
        return root;
    }

    [Fact]
    public async Task A_folder_is_added_with_its_cards_and_without_NVIDIA_App()
    {
        var cache = DriverCache.Load(Path.Combine(_dir, "cache"));

        var (package, added, _) = await DriverImport.AddAsync(cache, FakeNvidiaPackage(), forWindows8: false, null, null, CancellationToken.None);

        Assert.True(added);
        Assert.Equal(@"nvidia\582.78", package.Id);
        Assert.Equal(DriverVendor.Nvidia, package.Vendor);
        Assert.Equal("582.78", package.DisplayVersion);
        Assert.Equal("setup.exe", package.Installer);
        Assert.Equal([Gtx960, Gtx1080Ti], package.HardwareIds); // the audio .inf's ID isn't a card
        Assert.Equal(["NvApp"], package.Removed);
        var root = cache.PathOf(package);
        Assert.False(Directory.Exists(Path.Combine(root, "NvApp")));
        Assert.DoesNotContain("EulaHtmlFile", File.ReadAllText(Path.Combine(root, "setup.cfg")));
        Assert.Contains("setup.exe", File.ReadAllText(Path.Combine(root, "setup.cfg")));
        Assert.False(Directory.Exists(Path.Combine(cache.Folder, ".incoming")) && Directory.EnumerateFileSystemEntries(Path.Combine(cache.Folder, ".incoming")).Any());
    }

    [Fact]
    public async Task The_same_version_twice_is_not_added_again()
    {
        var cache = DriverCache.Load(Path.Combine(_dir, "cache"));
        await DriverImport.AddAsync(cache, FakeNvidiaPackage(), false, null, null, CancellationToken.None);

        var (_, added, _) = await DriverImport.AddAsync(cache, FakeNvidiaPackage(), false, null, null, CancellationToken.None);

        Assert.False(added);
        Assert.Single(cache.Packages);
    }

    [Fact]
    public async Task A_newer_package_for_the_same_cards_replaces_the_older_one()
    {
        var cache = DriverCache.Load(Path.Combine(_dir, "cache"));
        var (old, _, _) = await DriverImport.AddAsync(cache, FakeNvidiaPackage("32.0.15.6636"), false, null, null, CancellationToken.None);

        var (_, _, pruned) = await DriverImport.AddAsync(cache, FakeNvidiaPackage(), false, null, null, CancellationToken.None);

        Assert.Equal([old.Id], pruned.Select(p => p.Old.Id));
        Assert.Equal("582.78", pruned.Single().By.DisplayVersion);
        Assert.Equal(["582.78"], cache.Packages.Select(p => p.DisplayVersion));
        Assert.False(Directory.Exists(cache.PathOf(old)));
    }

    [Fact]
    public async Task A_zip_holding_one_wrapper_folder_is_unpacked_past_it()
    {
        var zip = Path.Combine(_dir, "driver.zip");
        ZipFile.CreateFromDirectory(FakeNvidiaPackage(), zip, CompressionLevel.Fastest, includeBaseDirectory: true);
        var cache = DriverCache.Load(Path.Combine(_dir, "cache"));

        var (package, _, _) = await DriverImport.AddAsync(cache, zip, false, null, null, CancellationToken.None);

        Assert.Equal("setup.exe", package.Installer);
        Assert.Equal("driver.zip", package.Source);
    }

    [Fact]
    public async Task A_file_that_is_no_driver_package_is_refused()
    {
        var notAPackage = Path.Combine(_dir, "minimalsetup.exe");
        File.WriteAllBytes(notAPackage, new byte[4096]);
        var cache = DriverCache.Load(Path.Combine(_dir, "cache"));

        var ex = await Assert.ThrowsAsync<DriverPackageException>(() => DriverImport.AddAsync(cache, notAPackage, false, null, null, CancellationToken.None));

        Assert.Contains("can't be unpacked", ex.Message);
        Assert.Empty(cache.Packages);
    }

    [Fact]
    public async Task A_folder_without_a_display_inf_is_refused()
    {
        var folder = Path.Combine(_dir, "web-installer");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Setup.exe"), "x");
        var cache = DriverCache.Load(Path.Combine(_dir, "cache"));

        var ex = await Assert.ThrowsAsync<DriverPackageException>(() => DriverImport.AddAsync(cache, folder, false, null, null, CancellationToken.None));

        Assert.Contains("no display driver .inf", ex.Message);
    }

    [Fact]
    public async Task A_folder_holding_two_unpacked_packages_is_refused()
    {
        var parent = Path.Combine(_dir, "AMD");
        Directory.CreateDirectory(parent);
        Directory.Move(FakeNvidiaPackage("32.0.15.6636"), Path.Combine(parent, "older"));
        Directory.Move(FakeNvidiaPackage(), Path.Combine(parent, "newer"));
        var cache = DriverCache.Load(Path.Combine(_dir, "cache"));

        var ex = await Assert.ThrowsAsync<DriverPackageException>(() => DriverImport.AddAsync(cache, parent, false, null, null, CancellationToken.None));

        Assert.Contains("several driver versions", ex.Message);
        Assert.Empty(cache.Packages);
    }

    [Fact]
    public void AMD_Gaming_Evolved_is_left_out_but_the_settings_app_stays()
    {
        var root = Path.Combine(_dir, "amd");
        Directory.CreateDirectory(Path.Combine(root, @"Packages\Apps\Raptr"));
        Directory.CreateDirectory(Path.Combine(root, @"Packages\Apps\CCC2"));
        Directory.CreateDirectory(Path.Combine(root, @"Packages\Drivers\Display\WB6A_INF"));

        var removed = PackageTrim.Apply(DriverVendor.Amd, root);

        Assert.Equal([@"Packages\Apps\Raptr"], removed);
        Assert.True(Directory.Exists(Path.Combine(root, @"Packages\Apps\CCC2")));
    }

    [Fact]
    public void Only_the_manifest_lines_for_NVIDIA_Apps_licence_files_are_removed()
    {
        const string cfg = "<strings>\n<string name=\"EulaHtmlFile\" value=\"NvApp\\EULA.html\"/>\n</strings>\n<manifest>\n\t<file name=\"setup.exe\" core=\"true\"/>\n\t<file name=\"${{EulaHtmlFile}}\"/>\n\t<file name=\"${{FunctionalConsentFile}}\"/>\n\t<file name=\"${{PrivacyPolicyFile}}\"/>\n\t<file name=\"eula.txt\"/>\n</manifest>";

        var edited = PackageTrim.WithoutNvidiaAppFiles(cfg);

        Assert.Equal("<strings>\n<string name=\"EulaHtmlFile\" value=\"NvApp\\EULA.html\"/>\n</strings>\n<manifest>\n\t<file name=\"setup.exe\" core=\"true\"/>\n\t<file name=\"eula.txt\"/>\n</manifest>", edited);
    }

    [Fact]
    public void An_entry_outside_the_target_folder_is_refused() =>
        Assert.Throws<DriverPackageException>(() => PackageUnpacker.SafePath(_dir, @"..\..\evil.dll"));

    [Fact]
    public void Signatures_are_found_across_buffer_edges()
    {
        var path = Path.Combine(_dir, "sig.bin");
        var bytes = new byte[(1 << 20) + 100];
        var signature = new byte[] { (byte)'7', (byte)'z', 0xBC, 0xAF, 0x27, 0x1C };
        signature.CopyTo(bytes, (1 << 20) - 3); // straddles the first read
        signature.CopyTo(bytes, 10);
        File.WriteAllBytes(path, bytes);

        Assert.Equal([10L, (1 << 20) - 3], PackageUnpacker.FindSignatures(path, signature, maxHits: 8));
    }

    // ---------------------------------------------------------------- NVIDIA's lookup

    private const string ProductsXml = """
        <?xml version="1.0" encoding="UTF-8"?>
        <LookupValueSearch><LookupValues>
        <LookupValue ParentID="101">
        <Name>GeForce GTX 1080 Ti</Name>
        <Value>845</Value>
        </LookupValue>
        <LookupValue ParentID="102">
        <Name>GeForce GTX 1080</Name>
        <Value>815</Value>
        </LookupValue>
        <LookupValue ParentID="127">
        <Name>NVIDIA GeForce RTX 4060</Name>
        <Value>1023</Value>
        </LookupValue>
        <LookupValue ParentID="129">
        <Name>GeForce RTX 4060 Laptop GPU</Name>
        <Value>1004</Value>
        </LookupValue>
        <LookupValue ParentID="65">
        <Name>Quadro P2000</Name>
        <Value>915</Value>
        </LookupValue>
        <LookupValue ParentID="2">
        <Name>GeForce 7900 GTX</Name>
        <Value>28</Value>
        </LookupValue>
        </LookupValues></LookupValueSearch>
        """;

    [Theory]
    [InlineData("NVIDIA GeForce GTX 1080 Ti", 101, 845)]
    [InlineData("NVIDIA GeForce GTX 1080", 102, 815)]
    [InlineData("NVIDIA GeForce RTX 4060", 127, 1023)]
    [InlineData("NVIDIA GeForce RTX 4060 Laptop GPU", 129, 1004)]
    [InlineData("NVIDIA Quadro P2000", 65, 915)]
    [InlineData("NVIDIA GeForce 7900 GTX", 2, 28)]
    public void GPU_Zs_name_finds_the_product_in_NVIDIAs_list(string cardName, int series, int product)
    {
        var match = NvidiaDriverLookup.Match(NvidiaDriverLookup.ParseProducts(ProductsXml), cardName);

        Assert.Equal((series, product), (match?.SeriesId, match?.ProductId));
    }

    [Fact]
    public void A_card_NVIDIA_doesnt_list_has_no_product() =>
        Assert.Null(NvidiaDriverLookup.Match(NvidiaDriverLookup.ParseProducts(ProductsXml), "NVIDIA GeForce GT 9999"));

    private const string LookupJson = """
        {"Success":"1","IDS":[{"downloadInfo":{"Success":"1","ID":"249999","Version":"582.78","Name":"GeForce%20Security%20Update%20Driver",
         "ReleaseDateTime":"Wed Sep 30, 2026","DownloadURL":"http://us.download.nvidia.com/Windows/582.78/582.78-desktop-win10-win11-64bit-international-dch-whql.exe",
         "DownloadURLFileSize":"912.74 MB","IsWHQL":"1"}}]}
        """;

    [Fact]
    public void The_lookups_answer_gives_the_version_link_and_size()
    {
        var driver = NvidiaDriverLookup.ParseLookup(LookupJson, NvidiaDriverLookup.Windows10x64);

        Assert.NotNull(driver);
        Assert.Equal("582.78", driver.Version);
        Assert.Equal("GeForce Security Update Driver", driver.Name);
        Assert.Equal(new DateOnly(2026, 9, 30), driver.Released);
        Assert.Equal("https", driver.DownloadUrl.Scheme);
        Assert.Equal((long)(912.74 * 1024 * 1024), driver.SizeBytes);
        Assert.True(driver.Whql);
        Assert.False(driver.ForWindows8);
    }

    [Theory]
    [InlineData("""{"Success":"0"}""")]
    [InlineData("""{"Success":"1","IDS":[]}""")]
    [InlineData("not json")]
    public void An_empty_answer_offers_nothing(string json) =>
        Assert.Null(NvidiaDriverLookup.ParseLookup(json, NvidiaDriverLookup.Windows10x64));

    [Fact]
    public void WHQL_drivers_are_asked_for_first_then_any_for_windows_10_then_windows_8() =>
        Assert.Equal(
            [(57, true, true), (57, true, false), (57, false, true), (57, false, false), (28, true, false), (28, false, false)],
            NvidiaDriverLookup.Attempts);

    [Fact]
    public async Task A_GeForce_7_gets_NVIDIAs_windows_8_driver()
    {
        var asked = new List<string>();
        using var http = new HttpClient(new FakeHandler(url =>
        {
            asked.Add(url);
            return url.Contains("osID=28", StringComparison.Ordinal) && url.Contains("isWHQL=1", StringComparison.Ordinal)
                ? LookupJson.Replace("582.78", "309.08")
                : """{"Success":"0"}""";
        }));
        var lookup = new NvidiaDriverLookup(http);

        var driver = await lookup.LatestAsync(new NvidiaProduct("GeForce 7900 GTX", 2, 28), CancellationToken.None);

        Assert.Equal("309.08", driver?.Version);
        Assert.True(driver?.ForWindows8);
        Assert.Equal(5, asked.Count);
        Assert.All(asked, url => Assert.Contains("psid=2&pfid=28", url));
    }

    // The device lookup's answer, cut to what is read (IsWHQL is a number here, and there is no file size).
    private const string DeviceJson = """
        {"criteria":{"overallState":"true"},"DriverAttributes":{"ID":280034,"Name":"GeForce Security Update Driver","ReleaseDateTime":"2026-09-30T00:00:00+0000",
         "Version":"582.78","IsBeta":0,"IsWHQL":1,"DownloadURLAdmin":"http://us.download.nvidia.com/Windows/582.78/582.78-desktop-dch-whql.exe"}}
        """;

    private const string Gt1030 = @"PCI\VEN_10DE&DEV_1D01&SUBSYS_375C1458&REV_A1\4&1";

    [Fact]
    public async Task A_card_without_a_driver_gets_its_driver_by_device_id()
    {
        var asked = new List<string>();
        using var http = new HttpClient(new FakeHandler(url =>
        {
            asked.Add(Uri.UnescapeDataString(url));
            return DeviceJson;
        }));

        var driver = await new NvidiaDriverLookup(http).LatestForDeviceAsync(Gt1030, CancellationToken.None);

        Assert.Equal("582.78", driver?.Version);
        Assert.Equal("GeForce Security Update Driver", driver?.Name);
        Assert.Equal(new DateOnly(2026, 9, 30), driver?.Released);
        Assert.Equal("https", driver?.DownloadUrl.Scheme);
        Assert.True(driver?.Whql);
        Assert.Equal(DeviceJson.Length, driver?.SizeBytes); // asked from the download server
        Assert.Contains("\"dIDa\":[\"1D01_10DE\"]", asked[0]);
        Assert.Contains("\"dch\":\"1\"", asked[0]);
        Assert.Equal(2, asked.Count);
    }

    [Fact]
    public async Task By_device_id_a_GeForce_7_gets_the_windows_8_driver_after_windows_10_has_none()
    {
        using var http = new HttpClient(new FakeHandler(url =>
            Uri.UnescapeDataString(url).Contains("\"osC\":\"10.0\"", StringComparison.Ordinal) ? null : DeviceJson.Replace("582.78", "309.08")));

        var driver = await new NvidiaDriverLookup(http).LatestForDeviceAsync(@"PCI\VEN_10DE&DEV_0290", CancellationToken.None);

        Assert.Equal("309.08", driver?.Version);
        Assert.True(driver?.ForWindows8);
    }

    [Fact]
    public async Task By_device_id_a_whql_driver_wins_over_one_that_is_not_and_windows_10_over_windows_8()
    {
        static string? Answer(string url, bool standardIsWhql)
        {
            url = Uri.UnescapeDataString(url);
            var dch = url.Contains("\"dch\":\"1\"", StringComparison.Ordinal);
            return dch ? DeviceJson.Replace("\"IsWHQL\":1", "\"IsWHQL\":0").Replace("582.78", "600.00")
                : url.Contains("\"osC\":\"6.2\"", StringComparison.Ordinal) ? DeviceJson.Replace("582.78", "309.08")
                : standardIsWhql ? DeviceJson : null;
        }

        using var whql = new HttpClient(new FakeHandler(url => Answer(url, standardIsWhql: true)));
        using var none = new HttpClient(new FakeHandler(url => Answer(url, standardIsWhql: false)));

        Assert.Equal("582.78", (await new NvidiaDriverLookup(whql).LatestForDeviceAsync(Gt1030, CancellationToken.None))?.Version);
        Assert.Equal("600.00", (await new NvidiaDriverLookup(none).LatestForDeviceAsync(Gt1030, CancellationToken.None))?.Version);
    }

    [Fact]
    public async Task By_device_id_an_unknown_card_or_an_AMD_one_gets_nothing()
    {
        var asked = 0;
        using var http = new HttpClient(new FakeHandler(_ => { asked++; return null; }));
        var lookup = new NvidiaDriverLookup(http);

        Assert.Null(await lookup.LatestForDeviceAsync(@"PCI\VEN_10DE&DEV_FFFF", CancellationToken.None));
        Assert.Equal(3, asked);
        Assert.Null(await lookup.LatestForDeviceAsync(@"PCI\VEN_1002&DEV_67DF", CancellationToken.None));
        Assert.Equal(3, asked); // AMD: NVIDIA isn't asked
    }

    /// <summary>Answers each URL with a body, or 404 for null.</summary>
    private sealed class FakeHandler(Func<string, string?> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request.RequestUri!.AbsoluteUri) is { } body
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    // ---------------------------------------------------------------- DDU, restarts, the installer

    [Theory]
    [InlineData(DriverVendor.Nvidia, "-CleanNvidia")]
    [InlineData(DriverVendor.Amd, "-CleanAmd")]
    public void DDU_runs_silently_without_its_safe_mode_prompt_and_cleans_one_vendor_only(DriverVendor vendor, string clean) =>
        Assert.Equal(["-Silent", "-NoSafeModeMsg", "-PreventWinUpdate", clean], Ddu.Arguments(vendor));

    [Theory]
    [InlineData(Gtx1080Ti, DriverVendor.Nvidia)]
    [InlineData(@"PCI\VEN_1002&DEV_67DF", DriverVendor.Amd)]
    public void An_install_cleans_the_driver_of_the_cards_own_vendor_also_after_the_safe_mode_restart(string hardwareId, DriverVendor vendor)
    {
        new DriverInstallState { Phase = DriverInstallPhase.CleanInSafeMode, PackageId = "p", HardwareId = hardwareId, CardName = "card" }.Save(_dir);

        Assert.Equal(vendor, DriverInstallState.Load(_dir)?.CleanVendor);
    }

    private const string Rx580 = @"PCI\VEN_1002&DEV_67DF&SUBSYS_E3661DA2&REV_E7\4&1";

    private static DisplayAdapter WithoutDriver(string pnpId) => new("Microsoft Basic Display Adapter", pnpId, "10.0.19041.3636");

    [Fact]
    public void A_card_without_a_driver_needs_no_DDU_when_its_vendor_has_none_installed()
    {
        // Only AMD's display driver, an NVIDIA driver that isn't a display one, and a .inf that comes with Windows.
        File.WriteAllText(Path.Combine(_dir, "oem3.inf"), AmdGcnInf);
        File.WriteAllText(Path.Combine(_dir, "oem4.inf"), "[Version]\nClass=MEDIA\nDriverVer=01/01/2026,1.4.5.6\nPCI\\VEN_10DE&DEV_10F0\n");
        File.WriteAllText(Path.Combine(_dir, "display.inf"), NvidiaInf);

        Assert.False(InstalledDrivers.ToRemoveFor(WithoutDriver(Gtx1080Ti), _dir));
        Assert.True(InstalledDrivers.ToRemoveFor(WithoutDriver(Rx580), _dir));
    }

    [Fact]
    public void A_card_without_a_driver_still_needs_DDU_when_another_cards_driver_of_its_vendor_is_installed()
    {
        File.WriteAllText(Path.Combine(_dir, "oem12.inf"), NvidiaInf);

        Assert.True(InstalledDrivers.ToRemoveFor(WithoutDriver(@"PCI\VEN_10DE&DEV_0290"), _dir)); // not in the .inf: a swap
        Assert.False(InstalledDrivers.ToRemoveFor(WithoutDriver(Rx580), _dir));
    }

    [Fact]
    public void A_card_on_its_vendors_driver_needs_DDU() =>
        Assert.True(InstalledDrivers.ToRemoveFor(new DisplayAdapter("NVIDIA GeForce GTX 1080 Ti", Gtx1080Ti, "32.0.15.8278"), _dir));

    [Fact]
    public void A_driver_file_that_cannot_be_read_counts_as_installed()
    {
        var path = Path.Combine(_dir, "oem5.inf");
        File.WriteAllText(path, AmdGcnInf);
        using var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.True(InstalledDrivers.ToRemoveFor(WithoutDriver(Gtx1080Ti), _dir));
    }

    [Fact]
    public void Windows_is_kept_from_fetching_drivers_both_ways_and_only_the_first_time_is_a_change()
    {
        // A scratch key of this test's own stands in for HKLM.
        var path = $@"Software\GpuBenchRunner.Tests\{Guid.NewGuid():N}";
        using var root = Registry.CurrentUser.CreateSubKey(path, writable: true);
        try
        {
            root.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching").SetValue("SearchOrderConfig", 1);

            Assert.True(WindowsDriverUpdates.Block(root));
            Assert.Equal(0, root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching")!.GetValue("SearchOrderConfig"));
            Assert.Equal(1, root.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate")!.GetValue("ExcludeWUDriversInQualityUpdate"));
            Assert.False(WindowsDriverUpdates.Block(root));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path);
        }
    }

    [Fact]
    public void Safe_mode_is_set_and_cleared_on_the_current_boot_entry()
    {
        Assert.Equal(["/set", "{current}", "safeboot", "minimal"], WindowsBoot.SafeBootArguments(on: true));
        Assert.Equal(["/deletevalue", "{current}", "safeboot"], WindowsBoot.SafeBootArguments(on: false));
    }

    [Fact]
    public void The_resume_task_runs_at_sign_in_as_administrator_without_a_password() =>
        Assert.Equal(
            ["/Create", "/F", "/TN", "GpuBenchRunner driver install", "/SC", "ONLOGON", "/RL", "HIGHEST", "/IT", "/RU", @"BENCH\tech",
             "/TR", "\"C:\\GpuBench\\GpuBenchRunner.exe\" --driver-resume"],
            ResumeTask.CreateArguments(@"C:\GpuBench\GpuBenchRunner.exe", @"BENCH\tech"));

    [Fact]
    public void The_installers_run_silently()
    {
        Assert.Equal(["-s", "-noreboot", "-noeula", "-clean"], DriverInstaller.InstallerArguments(DriverVendor.Nvidia));
        Assert.Equal(["-install"], DriverInstaller.InstallerArguments(DriverVendor.Amd));
    }

    [Fact]
    public void A_card_on_windows_basic_driver_shows_no_driver_version()
    {
        var basic = new DisplayAdapter("Microsoft Basic Display Adapter", @"PCI\VEN_10DE&DEV_1B06&SUBSYS_37511458\4&1", "10.0.19041.5794");
        var installed = new DisplayAdapter("NVIDIA GeForce GTX 1080 Ti", @"PCI\VEN_10DE&DEV_1B06&SUBSYS_37511458\4&1", "32.0.15.8278");

        Assert.Equal(string.Empty, basic.DisplayDriverVersion);
        Assert.Equal("582.78", installed.DisplayDriverVersion);
        Assert.Equal(Gtx1080Ti, basic.HardwareId);
    }

    [Fact]
    public void The_driver_card_skips_GPU_Zs_integrated_GPUs()
    {
        IReadOnlyList<DisplayAdapter> adapters =
        [
            new("AMD Radeon(TM) Graphics", @"PCI\VEN_1002&DEV_1638\3&1", "31.0.21921.1000"),
            new("Intel(R) UHD Graphics 630", @"PCI\VEN_8086&DEV_3E92\3&1", "31.0.101.2111"),
            new("AMD Radeon RX 580 Series", @"PCI\VEN_1002&DEV_67DF\4&1", "31.0.21921.1000"),
        ];

        Assert.Equal("AMD Radeon RX 580 Series", DisplayAdapters.Card(adapters, ["AMD Radeon(TM) Graphics"])?.Name);
    }

    [Fact]
    public void The_install_state_survives_a_restart()
    {
        var state = new DriverInstallState
        {
            Phase = DriverInstallPhase.Install,
            PackageId = @"nvidia\582.78",
            HardwareId = Gtx1080Ti,
            CardName = "NVIDIA GeForce GTX 1080 Ti",
            StartedUtc = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc),
        };

        state.Save(_dir);

        Assert.Equal(state, DriverInstallState.Load(_dir));
        DriverInstallState.Delete(_dir);
        Assert.Null(DriverInstallState.Load(_dir));
    }
}
