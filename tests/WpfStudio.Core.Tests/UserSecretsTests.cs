using System.Text;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Projects.UserSecrets;

namespace WpfStudio.Core.Tests;

/// <summary>
/// User secrets: where the file is, how it is read and written, which keys may be added, which appsettings values look like
/// secrets, and the project file edit. Every test uses its own temporary root; none reads or writes the machine's real
/// user secrets folder.
/// </summary>
public sealed class UserSecretsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wpfstudio-usersecrets-").FullName;
    private readonly UserSecretsStore _store;

    public UserSecretsTests() => _store = new(new UserSecretsLocation(Path.Combine(_root, "secrets-root")));

    public void Dispose() => Directory.Delete(_root, true);

    private string SecretsPath(string id) => Path.Combine(_root, "secrets-root", id, "secrets.json");

    // ------------------------------------------------------------------ Location

    [Fact]
    public void TheRootFollowsTheConfigurationLibrary()
    {
        static string None(Environment.SpecialFolder _) => "";
        Assert.Equal(Path.Combine("C:\\Users\\me\\AppData\\Roaming", "Microsoft", "UserSecrets"),
            UserSecretsLocation.DefaultRoot(name => name == "APPDATA" ? "C:\\Users\\me\\AppData\\Roaming" : "/home/me", None));
        Assert.Equal(Path.Combine("/home/me", ".microsoft", "usersecrets"), UserSecretsLocation.DefaultRoot(name => name == "HOME" ? "/home/me" : null, None));
        Assert.Equal(Path.Combine("/srv/fallback", ".microsoft", "usersecrets"),
            UserSecretsLocation.DefaultRoot(name => name == "DOTNET_USER_SECRETS_FALLBACK_DIR" ? "/srv/fallback" : null, None));
        Assert.Throws<InvalidOperationException>(() => UserSecretsLocation.DefaultRoot(_ => null, None));
    }

    [Theory]
    [InlineData("6f1c3c39-8a1d-4b58-9f39-7d3c5f0a3e21")]
    [InlineData("my-app-secrets")]
    [InlineData("Contoso.Shop 2024")]
    public void AnyPlainStringIsAnId(string id)
    {
        Assert.Null(UserSecretsLocation.CheckId(id));
        var location = new UserSecretsLocation(_root);
        Assert.Equal(Path.Combine(_root, id, "secrets.json"), location.PathFor(id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("../escape")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("C:x")]
    [InlineData("name.")]
    [InlineData(" padded")]
    [InlineData("tab\there")]
    public void AnIdWithPathCharactersIsRefused(string id)
    {
        Assert.NotNull(UserSecretsLocation.CheckId(id));
        Assert.Throws<InvalidOperationException>(() => new UserSecretsLocation(_root).PathFor(id));
    }

    // ------------------------------------------------------------------ Reading and flattening

    [Fact]
    public void NestedObjectsAndArraysAreFlattenedAsConfigurationReadsThem()
    {
        const string Text = """
            {
              // a comment
              "Smtp": { "Host": "mail", "Port": 25, "Tls": true, "Empty": null },
              "Items": [ "a", { "Name": "b" } ],
              "Flat:Key": "v",
              "Section": {},
            }
            """;

        var parsed = UserSecretsJson.Parse(Text, "secrets.json");

        Assert.True(parsed.IsValid);
        Assert.True(parsed.IsNested);
        Assert.Equal(
            [new("Smtp:Host", "mail"), new("Smtp:Port", "25"), new("Smtp:Tls", "True"), new("Smtp:Empty", ""), new("Items:0", "a"), new("Items:1:Name", "b"), new("Flat:Key", "v"), new("Section", "")],
            parsed.Pairs);
    }

    [Theory]
    [InlineData("{ \"a\": ", "near line 1")]
    [InlineData("[1, 2]", "JSON object")]
    [InlineData("{ \"Key\": \"x\", \"KEY\": \"y\" }", "'KEY' more than once")]
    [InlineData("{ \"A\": { \"B\": \"1\" }, \"a:b\": \"2\" }", "more than once")]
    public void AMalformedFileSaysWhyWithoutQuotingAValue(string text, string expected)
    {
        var parsed = UserSecretsJson.Parse(text, "secrets.json");

        Assert.False(parsed.IsValid);
        Assert.Contains(expected, parsed.Problem);
        Assert.DoesNotContain("\"x\"", parsed.Problem);
    }

    [Fact]
    public void AnInvalidCharacterIsNotQuotedInTheProblem()
    {
        var parsed = UserSecretsJson.Parse("{\n  \"Key\": hunter2\n}", "secrets.json");

        Assert.Equal("secrets.json is not valid JSON near line 2.", parsed.Problem);
    }

    [Fact]
    public void AnEmptyFileHasNoKeys()
    {
        Assert.Empty(UserSecretsJson.Parse("", "secrets.json").Pairs);
        Assert.True(UserSecretsJson.Parse(" \r\n", "secrets.json").IsValid);
    }

    [Fact]
    public void WritingProducesTheFlatFormInTheGivenOrderAndLineBreaks()
    {
        var text = UserSecretsJson.Write([new("Zeta", "1"), new("Db:Password", "p\"w<é>")], "\r\n");

        Assert.Equal("{\r\n  \"Zeta\": \"1\",\r\n  \"Db:Password\": \"p\\\"w<é>\"\r\n}\r\n", text);
        Assert.Equal([new("Zeta", "1"), new("Db:Password", "p\"w<é>")], UserSecretsJson.Parse(text, "secrets.json").Pairs);
    }

    // ------------------------------------------------------------------ Keys

    [Fact]
    public void AKeyThatIsBothAValueAndASectionIsRefusedWithTheReason()
    {
        string[] existing = ["Smtp:Host", "ApiKey"];

        Assert.Null(UserSecretsKeys.Check("Smtp:Port", existing));
        Assert.Contains("already a section", UserSecretsKeys.Check("smtp", existing));
        Assert.Contains("already holds a value", UserSecretsKeys.Check("ApiKey:Primary", existing));
        Assert.Contains("already a secret", UserSecretsKeys.Check("APIKEY", existing));
        Assert.Null(UserSecretsKeys.Check("ApiKey", existing, ignore: "ApiKey"));
        Assert.Contains("empty part", UserSecretsKeys.Check("A::B", existing));
        Assert.Contains("empty part", UserSecretsKeys.Check(":A", existing));
        Assert.Equal("Type a key.", UserSecretsKeys.Check("  ", existing));
        Assert.Equal("Smtp:User", UserSecretsKeys.Normalize(" Smtp : User "));
    }

    // ------------------------------------------------------------------ Store

    [Fact]
    public async Task AMissingFileReadsAsEmptyAndTheFirstSaveCreatesItInTheFlatForm()
    {
        var snapshot = await _store.ReadAsync("app-id", CancellationToken.None);
        Assert.False(snapshot.Exists);
        Assert.Empty(snapshot.Content.Pairs);

        var written = await _store.WriteAsync(snapshot, [new("Jwt:Key", "s3cr3t"), new("Name", "x")], overwrite: false, CancellationToken.None);

        Assert.True(written.Exists);
        Assert.Equal(SecretsPath("app-id"), written.Path);
        var text = File.ReadAllText(SecretsPath("app-id"));
        Assert.Contains("\"Jwt:Key\": \"s3cr3t\"", text);
        Assert.Equal([new("Jwt:Key", "s3cr3t"), new("Name", "x")], written.Content.Pairs);
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(SecretsPath("app-id")));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(SecretsPath("app-id"))!, "*.tmp"));
    }

    [Fact]
    public async Task ANestedFileIsReadAndSavedFlatKeepingItsEncodingAndLineBreaks()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SecretsPath("nested"))!);
        var original = "{\r\n  \"Db\": { \"Password\": \"pässword\" }\r\n}";
        File.WriteAllBytes(SecretsPath("nested"), [.. new UTF8Encoding(true).GetPreamble(), .. Encoding.UTF8.GetBytes(original)]);

        var snapshot = await _store.ReadAsync("nested", CancellationToken.None);
        Assert.True(snapshot.Content.IsNested);
        Assert.Equal([new UserSecretsPair("Db:Password", "pässword")], snapshot.Content.Pairs);

        await _store.WriteAsync(snapshot, [.. snapshot.Content.Pairs, new("Db:User", "sa")], overwrite: false, CancellationToken.None);

        var bytes = File.ReadAllBytes(SecretsPath("nested"));
        Assert.Equal(new UTF8Encoding(true).GetPreamble(), bytes[..3]);
        Assert.Equal("{\r\n  \"Db:Password\": \"pässword\",\r\n  \"Db:User\": \"sa\"\r\n}", Encoding.UTF8.GetString(bytes[3..]));
    }

    [Fact]
    public async Task AFileChangedOnDiskIsNotOverwrittenWithoutBeingAsked()
    {
        var snapshot = await _store.WriteAsync(await _store.ReadAsync("app", CancellationToken.None), [new("A", "1")], false, CancellationToken.None);
        File.WriteAllText(SecretsPath("app"), "{ \"A\": \"changed elsewhere\" }");

        Assert.True(await UserSecretsStore.ChangedSinceAsync(snapshot, CancellationToken.None));
        var refused = await Assert.ThrowsAsync<UserSecretsChangedOnDiskException>(() => _store.WriteAsync(snapshot, [new("A", "2")], false, CancellationToken.None));
        Assert.DoesNotContain("changed elsewhere", refused.Message);
        Assert.Equal("{ \"A\": \"changed elsewhere\" }", File.ReadAllText(SecretsPath("app")));

        await _store.WriteAsync(snapshot, [new("A", "2")], overwrite: true, CancellationToken.None);
        Assert.Equal([new UserSecretsPair("A", "2")], (await _store.ReadAsync("app", CancellationToken.None)).Content.Pairs);
    }

    [Fact]
    public async Task AFileCreatedOnDiskAfterReadingCountsAsChanged()
    {
        var snapshot = await _store.ReadAsync("late", CancellationToken.None);
        Directory.CreateDirectory(Path.GetDirectoryName(SecretsPath("late"))!);
        File.WriteAllText(SecretsPath("late"), "{}");

        await Assert.ThrowsAsync<UserSecretsChangedOnDiskException>(() => _store.WriteAsync(snapshot, [new("A", "1")], false, CancellationToken.None));
    }

    [Fact]
    public async Task AMalformedFileIsNeverRewrittenEvenWhenOverwriting()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SecretsPath("bad"))!);
        File.WriteAllText(SecretsPath("bad"), "{ \"A\": ");
        var snapshot = await _store.ReadAsync("bad", CancellationToken.None);
        Assert.True(snapshot.IsMalformed);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.WriteAsync(snapshot, [new("A", "1")], false, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.WriteAsync(snapshot, [new("A", "1")], true, CancellationToken.None));
        Assert.Equal("{ \"A\": ", File.ReadAllText(SecretsPath("bad")));
    }

    [Fact]
    public async Task DuplicateKeysAreNotWritten()
    {
        var snapshot = await _store.ReadAsync("dup", CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.WriteAsync(snapshot, [new("A", "1"), new("a", "2")], false, CancellationToken.None));
        Assert.False(File.Exists(SecretsPath("dup")));
    }

    [Fact]
    public async Task EnsureFileCreatesAnEmptyObjectOnlyWhenMissing()
    {
        var path = await _store.EnsureFileAsync("open-me", CancellationToken.None);
        Assert.Equal("{}", File.ReadAllText(path).Trim());

        File.WriteAllText(path, "{ \"Kept\": \"1\" }");
        await _store.EnsureFileAsync("open-me", CancellationToken.None);
        Assert.Equal("{ \"Kept\": \"1\" }", File.ReadAllText(path));
    }

    // ------------------------------------------------------------------ Looks like a secret

    [Theory]
    [InlineData("Jwt:Secret", "my-signing-secret-value", "name contains 'secret'")]
    [InlineData("Smtp:Password", "hunter2", "name contains 'password'")]
    [InlineData("Db:Pwd", "hunter2", "name contains 'pwd'")]
    [InlineData("Stripe:Api_Key", "abc", "name contains 'apikey'")]
    [InlineData("GitHub:Token", "abc", "name contains 'token'")]
    [InlineData("ConnectionStrings:Default", "Server=db;Database=Shop;User Id=sa;Password=Pa55word!;", "connection string")]
    [InlineData("Storage", "DefaultEndpointsProtocol=https;AccountName=shop;AccountKey=abc123==;EndpointSuffix=core.windows.net", "connection string")]
    [InlineData("Bus", "amqp://shop:s3cret@rabbit:5672/", "URL with a user name and password")]
    [InlineData("Payments:Endpoint", "q8ZrT2vYx7LpW3nK9sDf4Hj6Gm1Bc5Xe0Ra", "long random")]
    [InlineData("Ai", "sk-proj-abcdefghij0123456789", "long random")]
    public void ValuesThatLookLikeSecretsAreFlagged(string key, string value, string reason)
    {
        Assert.Contains(reason, UserSecretsDetector.Reason(key, value));
    }

    [Theory]
    [InlineData("Jwt:Secret", "")]
    [InlineData("Jwt:Secret", "   ")]
    [InlineData("Jwt:Secret", "<your key>")]
    [InlineData("Jwt:Secret", "changeme")]
    [InlineData("Jwt:Secret", "CHANGE_ME")]
    [InlineData("Jwt:Secret", "your-signing-key")]
    [InlineData("Jwt:Secret", "${JWT_SECRET}")]
    [InlineData("Jwt:Secret", "%JWT_SECRET%")]
    [InlineData("Jwt:Secret", "xxxxxxxx")]
    [InlineData("Jwt:Secret", "********")]
    [InlineData("Api:Token", "PUT_TOKEN_HERE")]
    [InlineData("ConnectionStrings:Default", "Server=(localdb)\\mssqllocaldb;Database=Shop;Trusted_Connection=True")]
    [InlineData("ConnectionStrings:Sqlite", "Data Source=shop.db")]
    [InlineData("ConnectionStrings:Default", "Server=db;User Id=sa;Password=<password>")]
    [InlineData("Auth:TokenLifetime", "00:30:00")]
    [InlineData("Auth:TokenEndpoint", "https://login.example.com/token")]
    [InlineData("Auth:RequireToken", "true")]
    [InlineData("Auth:TokenLength", "64")]
    [InlineData("Logging:LogLevel:Default", "Information")]
    [InlineData("ClientId", "6f1c3c39-8a1d-4b58-9f39-7d3c5f0a3e21")]
    [InlineData("Assembly", "Microsoft.Extensions.Configuration.UserSecrets")]
    [InlineData("Endpoint", "https://shop.example.com/api/v1/orders")]
    public void PlaceholdersAndOrdinarySettingsAreNotFlagged(string key, string value)
    {
        Assert.Null(UserSecretsDetector.Reason(key, value));
    }

    [Fact]
    public void AReasonNeverQuotesTheValue()
    {
        foreach (var (key, value) in new[] { ("A", "Server=x;Password=Zq8w!"), ("B", "amqp://u:Zq8w@h/"), ("C:Secret", "Zq8w-plain"), ("D", "q8ZrT2vYx7LpW3nK9sDf4Hj6Gm1Bc5Xe0Ra") })
            Assert.DoesNotContain("Zq8w", UserSecretsDetector.Reason(key, value) ?? "", StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ appsettings files

    [Fact]
    public void AppSettingsFilesAreReadInOrderWithCommentsAndTrailingCommas()
    {
        var project = Directory.CreateDirectory(Path.Combine(_root, "Shop")).FullName;
        File.WriteAllText(Path.Combine(project, "appsettings.Development.json"), "{ \"Logging\": { \"Level\": \"Debug\" }, }");
        File.WriteAllText(Path.Combine(project, "appsettings.json"), "{\n  // comment\n  \"Jwt\": { \"Secret\": \"abc\" },\n}");
        File.WriteAllText(Path.Combine(project, "appsettings.Broken.json"), "{ nope");
        File.WriteAllText(Path.Combine(project, "settings.json"), "{ \"Ignored\": 1 }");

        var configuration = UserSecretsAppSettings.Read(project, CancellationToken.None);

        Assert.Equal(["Jwt:Secret", "Logging:Level"], configuration.Keys.Select(key => key.Key));
        Assert.Equal("appsettings.json", configuration.Keys[0].FileName);
        Assert.Contains(configuration.Problems, problem => problem.StartsWith("appsettings.Broken.json is not valid JSON", StringComparison.Ordinal));
    }

    [Fact]
    public void EmptyingAValueChangesOnlyThatValue()
    {
        const string Text = "{\r\n  // keep me\r\n  \"Jwt\": {\r\n    \"Issuer\": \"shop\",\r\n    \"Secret\": \"s3cr\\\"et-é\",   /* trailing */\r\n  },\r\n  \"Items\": [ { \"Token\": 12345 } ],\r\n}\r\n";

        var after = UserSecretsAppSettings.EmptyValue(Text, "jwt:secret");

        Assert.Equal(Text.Replace("\"s3cr\\\"et-é\"", "\"\"", StringComparison.Ordinal), after);
        Assert.Null(UserSecretsAppSettings.VerifyEmptied(Text, after!, "Jwt:Secret", "appsettings.json"));
        var numbered = UserSecretsAppSettings.EmptyValue(Text, "Items:0:Token");
        Assert.Contains("\"Token\": \"\" }", numbered);
        Assert.Null(UserSecretsAppSettings.VerifyEmptied(Text, numbered!, "Items:0:Token", "appsettings.json"));
    }

    [Fact]
    public void EmptyingAKeyTheFileDoesNotDeclareChangesNothing()
    {
        Assert.Null(UserSecretsAppSettings.EmptyValue("{ \"Jwt\": { \"Secret\": \"x\" } }", "Jwt"));
        Assert.Null(UserSecretsAppSettings.EmptyValue("{ \"Jwt\": { \"Secret\": \"x\" } }", "Other"));
        Assert.Null(UserSecretsAppSettings.EmptyValue("{ broken", "Jwt:Secret"));
    }

    [Fact]
    public void VerifyingCatchesAnEditThatChangesAnotherValue()
    {
        const string Before = "{ \"A\": \"1\", \"B\": \"2\" }";

        Assert.Contains("alter B", UserSecretsAppSettings.VerifyEmptied(Before, "{ \"A\": \"\", \"B\": \"3\" }", "A", "appsettings.json"));
        Assert.Contains("not empty", UserSecretsAppSettings.VerifyEmptied(Before, Before, "A", "appsettings.json"));
    }

    // ------------------------------------------------------------------ Project file

    private const string Project = "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <PropertyGroup>\r\n    <OutputType>WinExe</OutputType>\r\n    <TargetFramework>net10.0-windows</TargetFramework>\r\n  </PropertyGroup>\r\n  <ItemGroup>\r\n    <PackageReference Include=\"Microsoft.Extensions.Hosting\" Version=\"10.0.0\" />\r\n  </ItemGroup>\r\n</Project>\r\n";

    [Fact]
    public void EnablingAddsTheIdBesideTheOtherPropertiesAndNothingElse()
    {
        var document = ProjectPropertyDocument.Parse(Project);
        Assert.Null(UserSecretsProjectFile.Read(document, null).Id);

        var after = UserSecretsProjectFile.PlanEnable(document, "6f1c3c39-8a1d-4b58-9f39-7d3c5f0a3e21");

        Assert.Equal(Project.Replace("</TargetFramework>\r\n", "</TargetFramework>\r\n    <UserSecretsId>6f1c3c39-8a1d-4b58-9f39-7d3c5f0a3e21</UserSecretsId>\r\n", StringComparison.Ordinal), after);
        var info = UserSecretsProjectFile.Read(ProjectPropertyDocument.Parse(after), null);
        Assert.Equal("6f1c3c39-8a1d-4b58-9f39-7d3c5f0a3e21", info.Id);
        Assert.Equal(PropertySource.Project, info.Source);
        Assert.Throws<InvalidOperationException>(() => UserSecretsProjectFile.PlanEnable(ProjectPropertyDocument.Parse(after), "other"));
        Assert.True(Guid.TryParse(UserSecretsProjectFile.NewId(), out _));
    }

    [Fact]
    public void AnIdFromDirectoryBuildPropsCounts()
    {
        var inherited = new InheritedProperties("Directory.Build.props", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["UserSecretsId"] = "shared-id" });

        var info = UserSecretsProjectFile.Read(ProjectPropertyDocument.Parse(Project, inherited), null);

        Assert.Equal("shared-id", info.Id);
        Assert.Equal(PropertySource.Inherited, info.Source);
    }

    [Fact]
    public void ThePackageNoteSaysHowTheProjectCanReadSecrets()
    {
        Assert.Equal(UserSecretsPackageUse.Indirect, UserSecretsProjectFile.FindPackage(Project, null).Use);
        Assert.Equal(UserSecretsPackageUse.Direct, UserSecretsProjectFile.FindPackage(Project.Replace("Microsoft.Extensions.Hosting", "Microsoft.Extensions.Configuration.UserSecrets", StringComparison.Ordinal), null).Use);
        Assert.Equal(UserSecretsPackageUse.Indirect, UserSecretsProjectFile.FindPackage("<Project Sdk=\"Microsoft.NET.Sdk.Web\" />", null).Use);
        const string Bare = "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Contoso.Host\" /></ItemGroup></Project>";
        Assert.Equal(UserSecretsPackageUse.Missing, UserSecretsProjectFile.FindPackage(Bare, null).Use);
        Assert.Equal(UserSecretsPackageUse.Indirect, UserSecretsProjectFile.FindPackage(Bare, "{ \"libraries\": { \"Microsoft.Extensions.Configuration.UserSecrets/10.0.0\": {} } }").Use);
    }
}
