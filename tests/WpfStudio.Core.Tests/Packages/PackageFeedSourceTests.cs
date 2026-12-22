using System.IO.Compression;
using System.Diagnostics;
using WpfStudio.Core.Packages;

namespace WpfStudio.Core.Tests.Packages;

/// <summary>The source list, the checks for a new source, the source commands, the config chain and package source mapping.</summary>
public sealed class PackageFeedSourceTests
{
    // dotnet nuget list source --format Detailed, captured with SDK 10.0.405 (the folder path shortened).
    private const string Detailed = """
        Registered Sources:
          1.  needs-auth [Enabled]
              http://127.0.0.1:18431/v3/index.json
          2.  forbidden [Enabled]
              http://127.0.0.1:18432/v3/index.json
          3.  down [Disabled]
              http://127.0.0.1:9/v3/index.json
          4.  folder [Enabled]
              /feeds/local
          5.  nuget.org [Enabled]
              https://api.nuget.org/v3/index.json
        """;

    // ------------------------------------------------------------------ the list

    [Fact]
    public void TheDetailedListGivesNamesAddressesAndStates()
    {
        var sources = PackageFeedList.Parse(Detailed);
        Assert.Equal(["needs-auth", "forbidden", "down", "folder", "nuget.org"], sources.Select(source => source.Name));
        Assert.Equal("/feeds/local", sources[3].Address);
        Assert.Equal([true, true, false, true, true], sources.Select(source => source.Enabled));
        Assert.True(sources[3].IsFolder);
        Assert.False(sources[4].IsFolder);
    }

    [Fact]
    public void NamesWithSpacesAndBracketsAreKept()
    {
        var source = Assert.Single(PackageFeedList.Parse("Registered Sources:\r\n  1.  Company feed [beta] [Disabled]\r\n      https://pkgs.example.test/v3/index.json\r\n"));
        Assert.Equal(("Company feed [beta]", false), (source.Name, source.Enabled));
    }

    [Fact]
    public void TheShortListIsReadAsBefore()
    {
        var sources = PackageFeedList.Parse("Registered Sources:\nE https://packages.example.test/v3/index.json\nD https://api.nuget.org/v3/index.json\nE C:\\Shared packages\\\n");
        Assert.Equal(3, sources.Count);
        Assert.Equal(("nuget.org", false), (sources[1].Name, sources[1].Enabled));
        Assert.Equal(@"C:\Shared packages\", sources[2].Address);
        Assert.Equal(sources[2].Address, sources[2].Name);
    }

    [Theory]
    [InlineData("No sources found.")]
    [InlineData("")]
    [InlineData("Registered Sources:\n  1.  orphan [Enabled]\n")]
    public void NoSourcesReadsAsAnEmptyList(string output) => Assert.Empty(PackageFeedList.Parse(output));

    [Fact]
    public void TwoNamesForOneAddressAreBothListedWithTheirOwnState()
    {
        // Layered nuget.config files can define one feed twice under different names, one of them disabled.
        var sources = PackageFeedList.Parse("  1.  mirror [Disabled]\n      https://x.example.test/v3/index.json\n  2.  company [Enabled]\n      HTTPS://X.example.test/v3/index.json\n");
        Assert.Equal([("mirror", false), ("company", true)], sources.Select(source => (source.Name, source.Enabled)));
    }

    [Fact]
    public void AnEntryRepeatedExactlyIsListedOnce() =>
        Assert.Single(PackageFeedList.Parse("  1.  a [Enabled]\n      https://x.example.test/v3/index.json\n  1.  a [Enabled]\n      https://x.example.test/v3/index.json\n"));

    [Fact]
    public void FilesComeFromTheConfigChain()
    {
        var chain = PackageFeedConfig.Read([new("/repo/nuget.config", "<configuration><packageSources><add key=\"folder\" value=\"../feed\"/></packageSources></configuration>"),
            new("/user/NuGet.Config", "<configuration><packageSources><add key=\"nuget.org\" value=\"https://api.nuget.org/v3/index.json\"/></packageSources></configuration>")]);
        var sources = PackageFeedList.WithFiles(PackageFeedList.Parse(Detailed), chain);
        Assert.Equal("/repo/nuget.config", sources.Single(source => source.Name == "folder").ConfigFile);
        Assert.Equal("/user/NuGet.Config", sources.Single(source => source.Name == "nuget.org").ConfigFile);
        Assert.Null(sources.Single(source => source.Name == "down").ConfigFile);
    }

    // ------------------------------------------------------------------ checks as the user types

    [Theory]
    [InlineData("", "Enter a name")]
    [InlineData("   ", "Enter a name")]
    [InlineData("NUGET.ORG", "already exists")]
    [InlineData("-x", "hyphen")]
    [InlineData("two\nlines", "line breaks")]
    [InlineData("Company feed", null)]
    public void TheNameIsChecked(string name, string? problem)
    {
        var result = PackageFeedList.NameProblem(name, ["nuget.org", "folder"]);
        if (problem is null) Assert.Null(result); else Assert.Contains(problem, result);
    }

    [Fact]
    public void AnHttpsAddressIsFine() => Assert.Equal(new PackageFeedAddressCheck(null, null), PackageFeedList.CheckAddress("https://pkgs.example.test/v3/index.json", _ => false));

    [Fact]
    public void AnHttpAddressIsAllowedWithAWarning()
    {
        var check = PackageFeedList.CheckAddress("http://feed.example.test/v3/index.json", _ => false);
        Assert.Null(check.Problem);
        Assert.Contains("allowInsecureConnections", check.Warning);
    }

    [Fact]
    public void AnAddressWithAUserInItIsRefused()
    {
        // Built at run time so that no address with credentials is written in the source.
        var address = "https://" + string.Concat("someone", ":", "x1") + "@" + "pkgs.example.test/v3/index.json";
        Assert.Contains("boxes below", PackageFeedList.CheckAddress(address, _ => true).Problem);
    }

    [Fact]
    public void AnExistingFolderIsFineAndAMissingOneIsNot()
    {
        var existing = Path.GetTempPath();
        Assert.Equal(new PackageFeedAddressCheck(null, null), PackageFeedList.CheckAddress(existing, Directory.Exists));
        Assert.Contains("does not exist", PackageFeedList.CheckAddress(Path.Combine(existing, Guid.NewGuid().ToString("N")), Directory.Exists).Problem);
    }

    [Theory]
    [InlineData("", "Enter the source's address")]
    [InlineData("packages", "full folder path")]
    [InlineData("../feed", "full folder path")]
    [InlineData("ftp://feed.example.test/", "https URL or a folder")]
    [InlineData("--configfile", "hyphen")]
    public void OtherAddressesAreRefused(string address, string problem) => Assert.Contains(problem, PackageFeedList.CheckAddress(address, _ => true).Problem);

    [Fact]
    public void ANetworkFolderIsNotCheckedButNoted()
    {
        var probed = false;
        var check = PackageFeedList.CheckAddress(@"\\server\share\packages", _ => probed = true);
        Assert.False(probed);
        Assert.Null(check.Problem);
        Assert.Contains("Network folders", check.Warning);
    }

    [Theory]
    [InlineData("https://pkgs.example.test/v3/index.json", "", false, null)]
    [InlineData("https://pkgs.example.test/v3/index.json", "me", true, null)]
    [InlineData("https://pkgs.example.test/v3/index.json", "me", false, "Enter the password")]
    [InlineData("https://pkgs.example.test/v3/index.json", "", true, "Enter the user name")]
    [InlineData("https://pkgs.example.test/v3/index.json", "-me", true, "hyphen")]
    [InlineData(@"C:\Packages", "me", true, "folder source")]
    public void CredentialsGoTogether(string address, string user, bool hasPassword, string? problem)
    {
        var result = PackageFeedList.CredentialProblem(address, user, hasPassword);
        if (problem is null) Assert.Null(result); else Assert.Contains(problem, result);
    }

    // ------------------------------------------------------------------ commands

    [Fact]
    public void ListAsksForTheDetailedFormat() => Assert.Equal(["nuget", "list", "source", "--format", "Detailed"], PackageFeedCommand.List());

    [Fact]
    public void EnableDisableAndRemoveNameTheSourceAndTheFile()
    {
        Assert.Equal(["nuget", "enable", "source", "Company feed", "--configfile", @"C:\repo\nuget.config"], PackageFeedCommand.Enable("Company feed", @"C:\repo\nuget.config"));
        Assert.Equal(["nuget", "disable", "source", "Company feed"], PackageFeedCommand.Disable("Company feed", null));
        Assert.Equal(["nuget", "remove", "source", "x", "--configfile", "/u/NuGet.Config"], PackageFeedCommand.Remove("x", "/u/NuGet.Config"));
    }

    [Fact]
    public void AddPassesTheCredentialsAsArgumentsAndNeverInClearText()
    {
        var password = Secret();
        var args = PackageFeedCommand.Add(" Company ", " https://pkgs.example.test/v3/index.json ", "/repo/nuget.config", "me", password);
        Assert.Equal(["nuget", "add", "source", "https://pkgs.example.test/v3/index.json", "--name", "Company", "--configfile", "/repo/nuget.config", "--username", "me", "--password", password], args);
        Assert.DoesNotContain("--store-password-in-clear-text", args);
    }

    [Fact]
    public void AddWithoutAUserNameSendsNoPassword()
    {
        var args = PackageFeedCommand.Add("local", @"C:\Packages", null, "", Secret());
        Assert.Equal(["nuget", "add", "source", @"C:\Packages", "--name", "local"], args);
    }

    [Theory]
    [InlineData("-n", "https://x.example.test/")]
    [InlineData("n", "--interactive")]
    [InlineData("", "https://x.example.test/")]
    public void CommandsRefuseValuesThatWouldBeReadAsOptions(string name, string address)
    {
        Assert.Throws<ArgumentException>(() => PackageFeedCommand.Add(name, address, null, null, null));
        if (name.Length > 0 && address.StartsWith('-')) return;
        Assert.Throws<ArgumentException>(() => PackageFeedCommand.Remove(name, null));
    }

    [Fact]
    public void TheDisplayedCommandHidesThePassword()
    {
        var password = Secret();
        var shown = PackageFeedCommand.Display(PackageFeedCommand.Add("Company feed", "https://pkgs.example.test/v3/index.json", null, "me", password));
        Assert.Equal("dotnet nuget add source https://pkgs.example.test/v3/index.json --name \"Company feed\" --username me --password ***", shown);
        Assert.DoesNotContain(password, shown);
    }

    [Fact]
    public void ScrubRemovesTheSecretFromOutput()
    {
        var password = Secret();
        Assert.Equal("error: bad value *** for ***", PackageFeedCommand.Scrub($"error: bad value {password} for {password}", password));
        Assert.Equal("unchanged", PackageFeedCommand.Scrub("unchanged", null));
    }

    [Fact]
    public void SignInRestoresTheProjectInteractively() =>
        Assert.Equal(["restore", @"C:\src\App\App.csproj", "--interactive"], PackageFeedCommand.SignIn(@"C:\src\App\App.csproj"));

    // ------------------------------------------------------------------ the config chain

    [Fact]
    public void ACloserFileClearsAndRedefinesSources()
    {
        var chain = PackageFeedConfig.Read([
            new("/repo/nuget.config", "<configuration><packageSources><clear/><add key=\"company\" value=\"https://pkgs.example.test/v3/index.json\"/><remove key=\"gone\"/></packageSources></configuration>"),
            new("/NuGet.Config", "<configuration><packageSources><add key=\"nuget.org\" value=\"https://api.nuget.org/v3/index.json\"/><add key=\"gone\" value=\"x\"/></packageSources></configuration>"),
        ]);
        Assert.Equal(["company"], chain.SourceFiles.Keys);
        Assert.Equal("/repo/nuget.config", chain.SourceFiles["COMPANY"]);
    }

    [Fact]
    public void TheClosestDefinitionOfASourceWins()
    {
        var chain = PackageFeedConfig.Read([new("/a/nuget.config", "<configuration><packageSources><add key=\"x\" value=\"1\"/></packageSources></configuration>"),
            new("/nuget.config", "<configuration><packageSources><add key=\"x\" value=\"2\"/><add key=\"y\" value=\"3\"/></packageSources></configuration>")]);
        Assert.Equal("/a/nuget.config", chain.SourceFiles["x"]);
        Assert.Equal("/nuget.config", chain.SourceFiles["y"]);
    }

    [Fact]
    public void AnUnreadableFileIsNamedAndTheRestRead()
    {
        var chain = PackageFeedConfig.Read([new("/bad/nuget.config", "<configuration><packageSources>"), new("/nuget.config", "<configuration><packageSources><add key=\"y\" value=\"3\"/></packageSources></configuration>")]);
        Assert.Equal(["/bad/nuget.config"], chain.Unreadable);
        Assert.Single(chain.SourceFiles);
    }

    [Fact]
    public void DiscoveryFindsEveryNugetConfigUpwardsClosestFirstThenTheUserConfig()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio-feed-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var project = Directory.CreateDirectory(Path.Combine(root, "repo", "src", "App")).FullName;
            File.WriteAllText(Path.Combine(root, "repo", "NuGet.Config"), "<configuration/>");
            File.WriteAllText(Path.Combine(root, "nuget.config"), "<configuration/>");
            var user = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "user")).FullName, "NuGet.Config");
            File.WriteAllText(user, "<configuration/>");
            var found = PackageFeedConfig.Discover(project, user);
            Assert.Equal([Path.Combine(root, "repo", "NuGet.Config"), Path.Combine(root, "nuget.config"), user], found.Where(path => path.StartsWith(root, StringComparison.Ordinal)));
            Assert.Equal(user, found[^1]);
            Assert.Equal(Path.Combine(root, "repo", "NuGet.Config"), PackageFeedConfig.Nearest(project, user));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void TheUserConfigLivesWhereNuGetLooks() =>
        Assert.EndsWith(Path.Combine("NuGet", "NuGet.Config"), PackageFeedConfig.UserConfigPath(), StringComparison.Ordinal);

    // ------------------------------------------------------------------ package source mapping

    private static PackageFeedMapping Mapping(string xml) => PackageFeedConfig.Read([new("/nuget.config", xml)]).Mapping;

    private const string MappingXml = """
        <configuration>
          <packageSources><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/><add key="company" value="https://pkgs.example.test/v3/index.json"/></packageSources>
          <packageSourceMapping>
            <packageSource key="nuget.org"><package pattern="*"/><package pattern="Microsoft.*"/></packageSource>
            <packageSource key="company"><package pattern="Contoso.*"/><package pattern="Contoso.Public.Exact"/><package pattern="Microsoft.Extensions.*"/></packageSource>
          </packageSourceMapping>
        </configuration>
        """;

    [Theory]
    [InlineData("Newtonsoft.Json", "*", "nuget.org")]
    [InlineData("Contoso.Core", "Contoso.*", "company")]
    [InlineData("contoso.public.exact", "Contoso.Public.Exact", "company")]
    [InlineData("Microsoft.Extensions.Logging", "Microsoft.Extensions.*", "company")]
    [InlineData("Microsoft.Data.Sqlite", "Microsoft.*", "nuget.org")]
    public void TheMostSpecificPatternWins(string id, string pattern, string source)
    {
        var match = Mapping(MappingXml).Find(id)!;
        Assert.Equal(pattern, match.Pattern);
        Assert.Equal([source], match.Sources);
    }

    [Fact]
    public void SourcesThatShareTheWinningPatternAreAllAllowed()
    {
        var mapping = Mapping("<configuration><packageSourceMapping><packageSource key=\"a\"><package pattern=\"Lib.*\"/></packageSource><packageSource key=\"b\"><package pattern=\"Lib.*\"/></packageSource></packageSourceMapping></configuration>");
        Assert.Equal(["a", "b"], mapping.Find("Lib.Core")!.Sources);
        Assert.False(mapping.Excludes("Lib.Core", "b"));
    }

    [Fact]
    public void NoMappingFindsNothingAndExcludesNothing()
    {
        var mapping = Mapping("<configuration><packageSources><add key=\"a\" value=\"x\"/></packageSources></configuration>");
        Assert.True(mapping.IsEmpty);
        Assert.Null(mapping.Find("Anything"));
        Assert.Null(mapping.Describe("Anything"));
        Assert.False(mapping.Excludes("Anything", "a"));
    }

    [Fact]
    public void AnIdNoPatternMatchesIsExcludedEverywhere()
    {
        var mapping = Mapping("<configuration><packageSourceMapping><packageSource key=\"company\"><package pattern=\"Contoso.*\"/></packageSource></packageSourceMapping></configuration>");
        Assert.Null(mapping.Find("Newtonsoft.Json"));
        Assert.True(mapping.Excludes("Newtonsoft.Json", "company"));
        Assert.Contains("no pattern matches Newtonsoft.Json", mapping.Describe("Newtonsoft.Json"));
    }

    [Fact]
    public void TheDetailSaysWhereAnIdIsRestoredFromAndASearchOfAnotherSourceIsExcluded()
    {
        var mapping = Mapping(MappingXml);
        Assert.Equal("Source mapping: Contoso.Core is restored only from company (pattern Contoso.*).", mapping.Describe("Contoso.Core"));
        Assert.True(mapping.Excludes("Contoso.Core", "nuget.org"));
        Assert.False(mapping.Excludes("Contoso.Core", "COMPANY"));
    }

    [Fact]
    public void MappingsOfSeveralFilesAddUpAndClearStartsAgain()
    {
        var added = PackageFeedConfig.Read([
            new("/repo/nuget.config", "<configuration><packageSourceMapping><packageSource key=\"company\"><package pattern=\"Contoso.*\"/></packageSource></packageSourceMapping></configuration>"),
            new("/NuGet.Config", "<configuration><packageSourceMapping><packageSource key=\"nuget.org\"><package pattern=\"*\"/></packageSource></packageSourceMapping></configuration>"),
        ]).Mapping;
        Assert.Equal(["company"], added.Find("Contoso.X")!.Sources);
        Assert.Equal(["nuget.org"], added.Find("Other")!.Sources);
        var cleared = PackageFeedConfig.Read([
            new("/repo/nuget.config", "<configuration><packageSourceMapping><clear/><packageSource key=\"company\"><package pattern=\"Contoso.*\"/></packageSource></packageSourceMapping></configuration>"),
            new("/NuGet.Config", "<configuration><packageSourceMapping><packageSource key=\"nuget.org\"><package pattern=\"*\"/></packageSource></packageSourceMapping></configuration>"),
        ]).Mapping;
        Assert.Null(cleared.Find("Other"));
    }

    // ------------------------------------------------------------------ one real search of a folder feed, no network

    [Fact]
    public async Task TheRealSdkSearchesAFolderFeed()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio-feed-tests", Guid.NewGuid().ToString("N"));
        var feed = Directory.CreateDirectory(Path.Combine(root, "feed")).FullName;
        try
        {
            foreach (var version in new[] { "1.0.0", "1.1.0" })
            {
                using var archive = ZipFile.Open(Path.Combine(feed, $"WpfStudio.FeedTest.{version}.nupkg"), ZipArchiveMode.Create);
                using var writer = new StreamWriter(archive.CreateEntry("WpfStudio.FeedTest.nuspec").Open());
                writer.Write($"<package><metadata><id>WpfStudio.FeedTest</id><version>{version}</version><authors>WpfStudio</authors><description>Disposable feed test package</description></metadata></package>");
            }
            // Its own config, so the machine's sources (and the network) are never asked.
            File.WriteAllText(Path.Combine(root, "nuget.config"), "<configuration><packageSources><clear/><add key=\"local\" value=\"feed\"/></packageSources></configuration>");
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var search = await RunDotnetAsync(root, PackageFeedSearch.Arguments(feed, "FeedTest", prerelease: false), timeout.Token);
            if (PackageFeedSearch.IsMissingCommand(search.Output + search.Error)) return; // An SDK without `dotnet package search` (before 8.0.200).
            var output = PackageFeedSearch.Parse(search.Output) ?? throw new InvalidOperationException("No JSON: " + search.Output + search.Error);
            var hit = Assert.Single(output.Packages);
            Assert.Equal(("WpfStudio.FeedTest", "1.1.0", "Disposable feed test package"), (hit.Id, hit.Version, hit.Description));
            var versions = await RunDotnetAsync(root, PackageFeedSearch.VersionArguments("local", "WpfStudio.FeedTest", prerelease: false), timeout.Token);
            Assert.Equal(["1.1.0", "1.0.0"], PackageFeedSearch.Versions(PackageFeedSearch.Parse(versions.Output)!, "WpfStudio.FeedTest", false));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static async Task<(string Output, string Error)> RunDotnetAsync(string directory, IReadOnlyList<string> arguments, CancellationToken token)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(token);
        var error = process.StandardError.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        return (await output, await error);
    }

    /// <summary>A stand-in secret made at run time from harmless parts, so no literal that looks like a password is in the source.</summary>
    private static string Secret() => string.Concat("not", "-a-", "real", "-value-", Guid.NewGuid().ToString("N")[..6]);
}
