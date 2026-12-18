using WpfStudio.Core.Packages;

namespace WpfStudio.Core.Tests.Packages;

/// <summary>
/// The reader and the sentences against real <c>dotnet package search --format json</c> output, captured with SDK 10.0.405 (see
/// VALIDATION.md). Only the folder paths of the captures were shortened.
/// </summary>
public sealed class PackageFeedSearchTests
{
    // dotnet package search Demo --source <folder> --format json --verbosity detailed --prerelease
    private const string FolderHit = """
        {
          "version": 2,
          "problems": [],
          "searchResult": [
            {
              "sourceName": "/feeds/local",
              "packages": [
                {
                  "id": "Demo.Feed.Pkg",
                  "latestVersion": "2.0.0-beta.1",
                  "description": "A tiny package for a folder feed."
                }
              ]
            }
          ]
        }
        """;

    // The same without --verbosity detailed: no description.
    private const string FolderHitNormal = """
        {
          "version": 2,
          "problems": [],
          "searchResult": [
            {
              "sourceName": "folder",
              "packages": [
                {
                  "id": "Demo.Feed.Pkg",
                  "latestVersion": "1.2.4"
                }
              ]
            }
          ]
        }
        """;

    private const string NoHit = """
        {
          "version": 2,
          "problems": [],
          "searchResult": [
            {
              "sourceName": "/feeds/local",
              "packages": []
            }
          ]
        }
        """;

    // dotnet package search Demo.Feed.Pkg --exact-match --source <folder> --format json --prerelease
    private const string ExactMatch = """
        {
          "version": 2,
          "problems": [],
          "searchResult": [
            {
              "sourceName": "/feeds/local",
              "packages": [
                {
                  "id": "Demo.Feed.Pkg",
                  "version": "1.2.3"
                },
                {
                  "id": "Demo.Feed.Pkg",
                  "version": "1.2.4"
                },
                {
                  "id": "Demo.Feed.Pkg",
                  "version": "2.0.0-beta.1"
                }
              ]
            }
          ]
        }
        """;

    private const string MissingFolder = """
        {
          "version": 2,
          "problems": [],
          "searchResult": [
            {
              "sourceName": "/feeds/missing",
              "problems": [
                {
                  "text": "The path \u0027/feeds/missing\u0027 for the selected source could not be resolved.",
                  "problemType": "Error"
                }
              ],
              "packages": []
            }
          ]
        }
        """;

    // A source in nuget.config whose service index answers 401 (or 403, or does not answer at all): the SDK says the same for each.
    private const string ServiceIndexFailed = """
        {
          "version": 2,
          "problems": [],
          "searchResult": [
            {
              "sourceName": "needs-auth",
              "problems": [
                {
                  "text": "Unable to load the service index for source http://127.0.0.1:18431/v3/index.json.",
                  "problemType": "Error"
                }
              ],
              "packages": []
            }
          ]
        }
        """;

    // An http address passed with --source and no allowInsecureConnections: exit code 1, a problem of the command, no searchResult.
    private const string HttpRefused = """
        {
          "version": 2,
          "problems": [
            {
              "text": "You are running the \u0027search\u0027 operation with an \u0027HTTP\u0027 source, \u0027http://127.0.0.1:18431/v3/index.json [http://127.0.0.1:18431/v3/index.json]\u0027. NuGet requires HTTPS sources. To use HTTP sources, you must explicitly set \u0027allowInsecureConnections\u0027 to true in your NuGet.Config file. Refer to https://aka.ms/nuget-https-everywhere for more information.",
              "problemType": "Error"
            }
          ],
          "searchResult": []
        }
        """;

    // nuget.org whose search service host could not be reached.
    private const string SearchServiceDown = """
        {
          "version": 2,
          "problems": [],
          "searchResult": [
            {
              "sourceName": "nuget.org",
              "problems": [
                {
                  "text": "Failed to retrieve metadata from source \u0027https://azuresearch-ussc.nuget.org/query?q=Newtonsoft.Json\u0026skip=0\u0026take=2\u0026prerelease=false\u0026semVerLevel=2.0.0\u0027.",
                  "problemType": "Error"
                }
              ],
              "packages": []
            }
          ]
        }
        """;

    private const string UnknownSource = """
        {
          "version": 2,
          "problems": [
            {
              "text": "The specified source \u0027needs-auth\u0027 is invalid. Provide a valid source.",
              "problemType": "Error"
            }
          ],
          "searchResult": []
        }
        """;

    // ------------------------------------------------------------------ arguments

    [Fact]
    public void SearchArgumentsAreOneListWithJsonAndDetail()
    {
        Assert.Equal(["package", "search", "mvvm toolkit", "--source", @"C:\My feeds\local", "--format", "json", "--verbosity", "detailed", "--take", "40", "--skip", "0"],
            PackageFeedSearch.Arguments(@"C:\My feeds\local", "  mvvm toolkit ", prerelease: false));
    }

    [Fact]
    public void SearchArgumentsAddPrereleaseAndPaging()
    {
        var args = PackageFeedSearch.Arguments("https://feed.example.test/v3/index.json", "Demo", prerelease: true, take: 10, skip: 20);
        Assert.Equal("--prerelease", args[^1]);
        Assert.Equal("10", args[args.ToList().IndexOf("--take") + 1]);
        Assert.Equal("20", args[args.ToList().IndexOf("--skip") + 1]);
    }

    [Fact]
    public void AnEmptyTermIsLeftOutSoTheSourceListsItsPackages() =>
        Assert.Equal("--source", PackageFeedSearch.Arguments("feed", "   ", false)[2]);

    [Theory]
    [InlineData("--interactive", "interactive")]
    [InlineData("-x demo", "x demo")]
    [InlineData("--", null)]
    public void ATermCannotBecomeAnOption(string term, string? expected)
    {
        var args = PackageFeedSearch.Arguments("feed", term, false);
        Assert.DoesNotContain("--interactive", args);
        if (expected is null) Assert.Equal("--source", args[2]); else Assert.Equal(expected, args[2]);
    }

    [Fact]
    public void VersionArgumentsAskForAnExactMatch()
    {
        Assert.Equal(["package", "search", "Demo.Feed.Pkg", "--exact-match", "--source", "folder", "--format", "json", "--prerelease"],
            PackageFeedSearch.VersionArguments("folder", "Demo.Feed.Pkg", prerelease: true));
        Assert.DoesNotContain("--prerelease", PackageFeedSearch.VersionArguments("folder", "Demo.Feed.Pkg", prerelease: false));
    }

    [Theory]
    [InlineData("", "Demo")]
    [InlineData("--source", "Demo")]
    [InlineData("folder", "--interactive")]
    [InlineData("folder", " ")]
    public void ArgumentsRefuseValuesThatWouldBeReadAsOptions(string source, string id) =>
        Assert.Throws<ArgumentException>(() => PackageFeedSearch.VersionArguments(source, id, false));

    // ------------------------------------------------------------------ the reader

    [Fact]
    public void AFolderHitIsRead()
    {
        var output = PackageFeedSearch.Parse(FolderHit)!;
        var source = Assert.Single(output.Sources);
        Assert.Equal("/feeds/local", source.SourceName);
        var hit = Assert.Single(output.Packages);
        Assert.Equal(("Demo.Feed.Pkg", "2.0.0-beta.1", "A tiny package for a folder feed."), (hit.Id, hit.Version, hit.Description));
        Assert.Empty(output.AllProblems);
    }

    [Fact]
    public void AHitWithoutDetailHasAnEmptyDescription()
    {
        var hit = Assert.Single(PackageFeedSearch.Parse(FolderHitNormal)!.Packages);
        Assert.Equal(("1.2.4", "", 0L), (hit.Version, hit.Description, hit.Downloads));
    }

    [Fact]
    public void NoHitIsAnEmptyAnswerWithoutProblems()
    {
        var output = PackageFeedSearch.Parse(NoHit)!;
        Assert.Empty(output.Packages);
        Assert.Empty(output.AllProblems);
        Assert.Single(output.Sources);
    }

    [Fact]
    public void ExactMatchGivesEveryVersionNewestFirst()
    {
        var output = PackageFeedSearch.Parse(ExactMatch)!;
        Assert.Equal(["2.0.0-beta.1", "1.2.4", "1.2.3"], PackageFeedSearch.Versions(output, "demo.feed.pkg", prerelease: true));
        Assert.Equal(["1.2.4", "1.2.3"], PackageFeedSearch.Versions(output, "Demo.Feed.Pkg", prerelease: false));
    }

    [Theory]
    [InlineData(nameof(MissingFolder))]
    [InlineData(nameof(ServiceIndexFailed))]
    [InlineData(nameof(SearchServiceDown))]
    public void AProblemOfOneSourceIsKeptWithThatSource(string sample)
    {
        var output = PackageFeedSearch.Parse(Sample(sample))!;
        Assert.Empty(output.Problems);
        Assert.Single(Assert.Single(output.Sources).Problems);
        Assert.Single(output.AllProblems);
    }

    [Theory]
    [InlineData(nameof(HttpRefused))]
    [InlineData(nameof(UnknownSource))]
    public void AProblemOfTheCommandHasNoSource(string sample)
    {
        var output = PackageFeedSearch.Parse(Sample(sample))!;
        Assert.Empty(output.Sources);
        Assert.Single(output.Problems);
    }

    [Fact]
    public void ANoticeBeforeTheJsonIsSkipped() =>
        Assert.Single(PackageFeedSearch.Parse("Welcome to .NET!\nA notice {with braces} mid-line\n" + FolderHit)!.Packages);

    [Theory]
    [InlineData("")]
    [InlineData("error: The specified source is invalid.")]
    [InlineData("{ not json")]
    [InlineData("[1, 2]")]
    public void OutputWithoutAJsonObjectReadsAsNothing(string output) => Assert.Null(PackageFeedSearch.Parse(output));

    [Fact]
    public void FieldNamesOfOtherSdkVersionsAreRead()
    {
        const string other = """
            {"SearchResults":[{"Source":"feed","Packages":[{"PackageId":"A","Version":"1.0.0","Authors":["One","Two"],"TotalDownloads":12,"ProjectUrl":"https://a.example.test"}],
             "Problems":["Stopped early"]}],"Errors":[{"message":"Whole command"}]}
            """;
        var output = PackageFeedSearch.Parse(other)!;
        var hit = Assert.Single(output.Packages);
        Assert.Equal(("A", "1.0.0", "One, Two", 12L, "https://a.example.test"), (hit.Id, hit.Version, hit.Authors, hit.Downloads, hit.ProjectUrl));
        Assert.Equal("feed", output.Sources[0].SourceName);
        Assert.Equal(["Whole command", "Stopped early"], output.AllProblems);
    }

    [Fact]
    public void APackageWithoutAnIdIsDropped() =>
        Assert.Empty(PackageFeedSearch.Parse("""{"searchResult":[{"sourceName":"s","packages":[{"latestVersion":"1.0.0"},"text"]}]}""")!.Packages);

    // ------------------------------------------------------------------ problems as sentences

    [Fact]
    public void AFailedServiceIndexAfterA401IsSignIn()
    {
        var text = Assert.Single(PackageFeedSearch.Parse(ServiceIndexFailed)!.AllProblems);
        var problem = PackageFeedSearch.Describe(text, sawSignInChallenge: true);
        Assert.True(problem.NeedsSignIn);
        Assert.Equal(PackageFeedSearch.SignInSentence, problem.Sentence);
        Assert.Equal(text, problem.Detail);
    }

    [Fact]
    public void AFailedServiceIndexWithoutAChallengeIsUnreachable()
    {
        var problem = PackageFeedSearch.Describe(Assert.Single(PackageFeedSearch.Parse(ServiceIndexFailed)!.AllProblems));
        Assert.Equal(PackageFeedProblemKind.Unreachable, problem.Kind);
        Assert.Contains("could not be reached", problem.Sentence);
    }

    [Theory]
    [InlineData("Response status code does not indicate success: 401 (Unauthorized).")]
    [InlineData("Response status code does not indicate success: 403 (Forbidden).")]
    [InlineData("Unable to load the service index for source https://pkgs.example.test/v3/index.json. No credentials are available for it.")]
    [InlineData("The plugin credential provider could not acquire credentials. Authentication may require manual action.")]
    public void StatusWordsAndCredentialsMeanSignIn(string text) => Assert.Equal(PackageFeedProblemKind.SignIn, PackageFeedSearch.Describe(text).Kind);

    [Fact]
    public void APortThatLooksLikeAStatusIsNotSignIn() =>
        Assert.Equal(PackageFeedProblemKind.Unreachable, PackageFeedSearch.Describe("Unable to load the service index for source https://feed.example.test:401/v3/index.json.").Kind);

    [Theory]
    [InlineData(nameof(HttpRefused), PackageFeedProblemKind.InsecureHttp)]
    [InlineData(nameof(MissingFolder), PackageFeedProblemKind.MissingFolder)]
    [InlineData(nameof(SearchServiceDown), PackageFeedProblemKind.Unreachable)]
    [InlineData(nameof(UnknownSource), PackageFeedProblemKind.UnknownSource)]
    public void EachCapturedProblemHasItsSentence(string sample, PackageFeedProblemKind kind)
    {
        var problem = PackageFeedSearch.Describe(Assert.Single(PackageFeedSearch.Parse(Sample(sample))!.AllProblems));
        Assert.Equal(kind, problem.Kind);
        Assert.EndsWith(".", problem.Sentence);
        Assert.DoesNotContain("problemType", problem.Sentence);
        Assert.NotNull(problem.Detail);
    }

    [Fact]
    public void AnUnknownProblemIsShortenedAndKeptInFull()
    {
        var text = new string('x', 500);
        var problem = PackageFeedSearch.Describe(text);
        Assert.Equal(PackageFeedProblemKind.Other, problem.Kind);
        Assert.True(problem.Sentence.Length < 330);
        Assert.Equal(text, problem.Detail);
    }

    // ------------------------------------------------------------------ old SDKs

    [Theory]
    [InlineData("8.0.100", false)]
    [InlineData("7.0.410", false)]
    [InlineData("8.0.200", true)]
    [InlineData("10.0.405", true)]
    [InlineData("9.0.100-preview.1", true)]
    [InlineData(null, true)]
    [InlineData("not a version", true)]
    public void OnlyAKnownOldSdkIsRefusedBeforeTrying(string? sdk, bool supported) => Assert.Equal(supported, PackageFeedSearch.SupportsSdkSearch(sdk));

    [Theory]
    [InlineData("Could not execute because the specified command or file was not found.\nPossible reasons for this include:\n  * You misspelled a built-in dotnet command.", true)]
    [InlineData("Could not execute because dotnet-package was not found.", true)]
    [InlineData("Unrecognized command or argument 'package'", true)]
    [InlineData("error: The specified source 'x' is invalid.", false)]
    public void AMissingCommandIsRecognised(string text, bool missing) => Assert.Equal(missing, PackageFeedSearch.IsMissingCommand(text));

    // ------------------------------------------------------------------ direct or SDK

    [Theory]
    [InlineData("https://api.nuget.org/v3/index.json", PackageFeedProbe.NotProbed, PackageFeedRoute.Probe)]
    [InlineData("https://api.nuget.org/v3/index.json", PackageFeedProbe.Searchable, PackageFeedRoute.Direct)]
    [InlineData("http://feed.example.test/v3/index.json", PackageFeedProbe.Searchable, PackageFeedRoute.Direct)]
    [InlineData("https://pkgs.example.test/v3/index.json", PackageFeedProbe.NeedsSignIn, PackageFeedRoute.Sdk)]
    [InlineData("https://pkgs.example.test/v3/index.json", PackageFeedProbe.NoSearchService, PackageFeedRoute.Sdk)]
    [InlineData("https://www.myget.example.test/F/feed/api/v2", PackageFeedProbe.NotV3, PackageFeedRoute.Sdk)]
    [InlineData("https://pkgs.example.test/v3/index.json", PackageFeedProbe.Failed, PackageFeedRoute.Sdk)]
    [InlineData(@"C:\Packages", PackageFeedProbe.NotProbed, PackageFeedRoute.Sdk)]
    [InlineData(@"\\server\share\packages", PackageFeedProbe.NotProbed, PackageFeedRoute.Sdk)]
    [InlineData("/home/me/packages", PackageFeedProbe.Searchable, PackageFeedRoute.Sdk)]
    [InlineData("../feed", PackageFeedProbe.NotProbed, PackageFeedRoute.Sdk)]
    public void TheRouteFollowsTheAddressAndTheProbe(string address, PackageFeedProbe probe, PackageFeedRoute route) =>
        Assert.Equal(route, PackageFeedSearch.Choose(address, probe));

    // ------------------------------------------------------------------ All sources

    [Fact]
    public void MergeKeepsOneRowPerIdWithTheHighestVersionAndEverySource()
    {
        var merged = PackageFeedSearch.Merge([
            ("nuget.org", [new("Shared", "1.0.0", "Public build"), new("OnlyPublic", "2.0.0")]),
            ("company", [new("shared", "1.2.0", "Internal build", Versions: ["1.2.0", "1.1.0"]), new("OnlyInternal", "0.1.0")]),
        ]);
        Assert.Equal(["Shared", "OnlyPublic", "OnlyInternal"], merged.Select(row => row.Hit.Id));
        var shared = merged[0];
        Assert.Equal(("1.2.0", "Internal build"), (shared.Hit.Version, shared.Hit.Description));
        Assert.Equal(["nuget.org", "company"], shared.Sources);
        Assert.Equal(["1.2.0", "1.1.0", "1.0.0"], shared.Versions);
        Assert.Equal("From nuget.org, company", shared.SourcesText);
    }

    [Fact]
    public void MergeKeepsTheDescriptionWhenTheHigherVersionHasNone()
    {
        var row = Assert.Single(PackageFeedSearch.Merge([("a", [new("P", "1.0.0", "Described", "Someone", 50)]), ("b", [new("P", "2.0.0")])]));
        Assert.Equal(("2.0.0", "Described", "Someone", 50L), (row.Hit.Version, row.Hit.Description, row.Hit.Authors, row.Hit.Downloads));
    }

    [Fact]
    public void MergeOrdersByTheBestRankAnySourceGave()
    {
        var merged = PackageFeedSearch.Merge([("a", [new("First", "1.0.0"), new("Second", "1.0.0"), new("Third", "1.0.0")]), ("b", [new("Third", "1.0.0")])]);
        Assert.Equal(["First", "Third", "Second"], merged.Select(row => row.Hit.Id));
    }

    [Fact]
    public void MergeIsBoundedAndSkipsEmptyIds()
    {
        var hits = Enumerable.Range(0, 300).Select(i => new PackageFeedHit($"P{i}", "1.0.0")).Append(new PackageFeedHit("", "1.0.0")).ToArray();
        Assert.Equal(200, PackageFeedSearch.Merge([("a", hits)]).Count);
        Assert.Equal(5, PackageFeedSearch.Merge([("a", hits)], limit: 5).Count);
    }

    [Fact]
    public void MergeOfNothingIsEmpty() => Assert.Empty(PackageFeedSearch.Merge([("a", []), ("b", [])]));

    private static string Sample(string name) => name switch
    {
        nameof(MissingFolder) => MissingFolder,
        nameof(ServiceIndexFailed) => ServiceIndexFailed,
        nameof(SearchServiceDown) => SearchServiceDown,
        nameof(HttpRefused) => HttpRefused,
        nameof(UnknownSource) => UnknownSource,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };
}
