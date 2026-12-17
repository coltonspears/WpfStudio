using System.Text.Json;
using WpfStudio.Core.Projects;

namespace WpfStudio.Core.Tests;

public sealed class LaunchSettingsDocumentTests
{
    // Raw literals take the line endings of the checkout; the tests choose their own.
    private static readonly string Settings = """
        {
          // Written by hand
          "$schema": "https://json.schemastore.org/launchsettings.json",
          "profiles": {
            "App": {
              "commandName": "Project",
              "commandLineArgs": "--verbose",
              "hotReloadEnabled": true, /* unknown to the editor */
              "environmentVariables": {
                "DOTNET_ENVIRONMENT": "Development"
              }
            },
            "Tool": {
              "commandName": "Executable",
              "executablePath": "C:\\Tools\\tool.exe"
            }
          }
        }
        """.ReplaceLineEndings("\n");

    private static LaunchProfileEdit Keep(LaunchProfileData profile) => new(profile.Name, profile);

    private static void AssertValidJson(string text) =>
        JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip }).Dispose();

    [Fact]
    public void ReadsProfilesWithTheirEnvironment()
    {
        var profiles = LaunchSettingsDocument.Parse(Settings).ReadProfiles();

        Assert.Equal(["App", "Tool"], profiles.Select(p => p.Name));
        Assert.Equal("--verbose", profiles[0].CommandLineArgs);
        Assert.Equal([new("DOTNET_ENVIRONMENT", "Development")], profiles[0].Environment);
        Assert.Equal(@"C:\Tools\tool.exe", profiles[1].ExecutablePath);
    }

    [Fact]
    public void NoChangeLeavesTheTextAsItIs()
    {
        var document = LaunchSettingsDocument.Parse(Settings);

        Assert.Equal(Settings, document.With([.. document.ReadProfiles().Select(Keep)]));
    }

    [Fact]
    public void ChangingArgumentsRewritesOnlyThatValue()
    {
        var document = LaunchSettingsDocument.Parse(Settings);
        var profiles = document.ReadProfiles();

        var changed = document.With([Keep(profiles[0] with { CommandLineArgs = "--quiet \"x\"" }), Keep(profiles[1])]);

        Assert.Equal(Settings.Replace("\"--verbose\"", "\"--quiet \\\"x\\\"\""), changed);
    }

    [Fact]
    public void AddingSettingsAndVariablesKeepsCommentsAndUnknownMembers()
    {
        var document = LaunchSettingsDocument.Parse(Settings);
        var profiles = document.ReadProfiles();

        var changed = document.With([
            Keep(profiles[0] with { WorkingDirectory = @"C:\Work Dir", Environment = [new("DOTNET_ENVIRONMENT", "Staging"), new("LOG", "1")] }),
            Keep(profiles[1] with { CommandLineArgs = "a b" })]);

        AssertValidJson(changed);
        Assert.Contains("// Written by hand", changed);
        Assert.Contains("\"hotReloadEnabled\": true, /* unknown to the editor */", changed);
        Assert.Contains("\"$schema\"", changed);
        Assert.Contains("      \"environmentVariables\": {\n        \"DOTNET_ENVIRONMENT\": \"Staging\",\n        \"LOG\": \"1\"\n      },\n      \"workingDirectory\": \"C:\\\\Work Dir\"\n    },", changed);
        Assert.Contains("      \"executablePath\": \"C:\\\\Tools\\\\tool.exe\",\n      \"commandLineArgs\": \"a b\"\n    }", changed);
        var read = LaunchSettingsDocument.Parse(changed).ReadProfiles();
        Assert.Equal(@"C:\Work Dir", read[0].WorkingDirectory);
        Assert.Equal("a b", read[1].CommandLineArgs);
    }

    [Fact]
    public void RemovingEveryVariableRemovesTheListAndClearingASettingRemovesIt()
    {
        var document = LaunchSettingsDocument.Parse(Settings);
        var profiles = document.ReadProfiles();

        var changed = document.With([Keep(profiles[0] with { CommandLineArgs = "", Environment = [] }), Keep(profiles[1])]);

        AssertValidJson(changed);
        Assert.DoesNotContain("environmentVariables", changed);
        Assert.DoesNotContain("commandLineArgs", changed);
        Assert.Contains("\"hotReloadEnabled\": true /* unknown to the editor */\n    },", changed);
    }

    private static readonly string Unusual = """
        {
          "profiles": {
            "App": {
              "commandName": "Project",
              "environmentVariables": {
                "DEBUG_LEVEL": 3,
                "COMPLEX": { "a": 1 },
                "Q": "a\u00e9\/b"
              }
            },
            "Web ": {
              "commandName": "IISExpress",
              "launchBrowser": true, /* keep */
              "environmentVariables": {}
            },
          },
          "iisSettings": { "x": 1 }
        }
        """.ReplaceLineEndings("\n");

    [Fact]
    public void AnUntouchedProfileKeepsEveryByte()
    {
        var document = LaunchSettingsDocument.Parse(Unusual);
        var profiles = document.ReadProfiles();
        IReadOnlyList<LaunchProfileEdit> edits = [Keep(profiles[0]), Keep(profiles[1] with { CommandLineArgs = "--x" })];

        var changed = document.With(edits);

        Assert.Null(LaunchSettingsDocument.Verify(changed, edits));
        var app = Unusual[Unusual.IndexOf("\"App\"", StringComparison.Ordinal)..Unusual.IndexOf("\"Web \"", StringComparison.Ordinal)];
        Assert.Contains(app, changed);
        Assert.Contains("\"Web \": {", changed);
        Assert.Contains("\"environmentVariables\": {}", changed);
        Assert.Equal(Unusual, document.With([Keep(profiles[0]), Keep(profiles[1])]));
    }

    [Fact]
    public void ChangingOneFieldLeavesTheProfilesOtherValuesAsWritten()
    {
        var document = LaunchSettingsDocument.Parse(Unusual);
        var profiles = document.ReadProfiles();
        var environment = profiles[0].Environment.Append(new("NEW", "1")).ToArray();
        IReadOnlyList<LaunchProfileEdit> edits = [Keep(profiles[0] with { CommandLineArgs = "--x", Environment = environment }), Keep(profiles[1])];

        var changed = document.With(edits);

        Assert.Null(LaunchSettingsDocument.Verify(changed, edits));
        Assert.Contains("\"DEBUG_LEVEL\": 3,", changed);
        Assert.Contains("\"COMPLEX\": { \"a\": 1 },", changed);
        Assert.Contains("\"Q\": \"a\\u00e9\\/b\"", changed);
        Assert.Contains("\"NEW\": \"1\"", changed);
    }

    [Fact]
    public void ACopyKeepsItsSourceSettingsWhenTheSourceIsDeletedInTheSameChange()
    {
        var document = LaunchSettingsDocument.Parse(Settings);
        var profiles = document.ReadProfiles();
        IReadOnlyList<LaunchProfileEdit> edits = [
            new(null, profiles[0] with { Name = "App copy" }, CopyOf: "App"),
            Keep(profiles[1]),
        ];

        var changed = document.With(edits);

        AssertValidJson(changed);
        Assert.Null(LaunchSettingsDocument.Verify(changed, edits));
        Assert.Equal(["App copy", "Tool"], LaunchSettingsDocument.Parse(changed).ReadProfiles().Select(p => p.Name));
        Assert.Contains("\"hotReloadEnabled\": true", changed);
    }

    [Fact]
    public void AddRenameDuplicateAndDeleteProfiles()
    {
        var document = LaunchSettingsDocument.Parse(Settings);
        var profiles = document.ReadProfiles();

        var changed = document.With([
            Keep(profiles[0] with { Name = "App (verbose)" }) with { OriginalName = "App" },
            new(null, profiles[0] with { Name = "App copy" }, CopyOf: "App"),
            new(null, new("Plain", "Project", null, null, null, [])),
        ]);

        AssertValidJson(changed);
        IReadOnlyList<LaunchProfileEdit> wanted = [
            Keep(profiles[0] with { Name = "App (verbose)" }) with { OriginalName = "App" },
            new(null, profiles[0] with { Name = "App copy" }, CopyOf: "App"),
            new(null, new("Plain", "Project", null, null, null, [])),
        ];
        Assert.Null(LaunchSettingsDocument.Verify(changed, wanted));
        Assert.NotNull(LaunchSettingsDocument.Verify(Settings, wanted));
        var read = LaunchSettingsDocument.Parse(changed).ReadProfiles();
        Assert.Equal(["App (verbose)", "App copy", "Plain"], read.Select(p => p.Name));
        Assert.Equal("--verbose", read[1].CommandLineArgs);
        Assert.Equal(read[0].Environment, read[1].Environment);
        // The copy keeps the settings the editor does not know about.
        Assert.Equal(2, changed.Split("hotReloadEnabled").Length - 1);
        Assert.DoesNotContain("Tool", changed);
        Assert.Contains("// Written by hand", changed);
    }

    [Fact]
    public void TheFirstEditBecomesTheDefaultProfile()
    {
        var document = LaunchSettingsDocument.Parse(Settings);
        var profiles = document.ReadProfiles();

        var changed = document.With([Keep(profiles[1]), Keep(profiles[0])]);

        AssertValidJson(changed);
        Assert.Equal(["Tool", "App"], LaunchSettingsDocument.Parse(changed).ReadProfiles().Select(p => p.Name));
        Assert.Contains("\"profiles\": {\n    \"Tool\": {", changed);
    }

    [Fact]
    public void SwappingTwoNamesWorks()
    {
        var document = LaunchSettingsDocument.Parse(Settings);
        var profiles = document.ReadProfiles();

        var changed = document.With([Keep(profiles[0] with { Name = "Tool" }) with { OriginalName = "App" }, Keep(profiles[1] with { Name = "App" }) with { OriginalName = "Tool" }]);

        var read = LaunchSettingsDocument.Parse(changed).ReadProfiles();
        Assert.Equal(["Tool", "App"], read.Select(p => p.Name));
        Assert.Equal("--verbose", read[0].CommandLineArgs);
    }

    [Fact]
    public void AMissingFileIsCreatedWithTheFirstProfile()
    {
        var document = LaunchSettingsDocument.Parse("");

        var changed = document.With([new(null, new("App", "Project", null, "--demo", null, [new("A", "1")]))]);

        Assert.Equal("{\r\n  \"profiles\": {\r\n    \"App\": {\r\n      \"commandName\": \"Project\",\r\n      \"commandLineArgs\": \"--demo\",\r\n      \"environmentVariables\": {\r\n        \"A\": \"1\"\r\n      }\r\n    }\r\n  }\r\n}\r\n", changed);
    }

    [Fact]
    public void AFileWithoutProfilesGetsThem()
    {
        var document = LaunchSettingsDocument.Parse("{\n  \"iisSettings\": {}\n}");

        var changed = document.With([new(null, new("App", "Project", null, null, null, []))]);

        AssertValidJson(changed);
        Assert.Contains("\"iisSettings\": {},\n  \"profiles\": {\n    \"App\": {\n      \"commandName\": \"Project\"\n    }\n  }\n}", changed);
    }

    [Fact]
    public void InvalidJsonAndDuplicateNamesAreRefused()
    {
        Assert.ThrowsAny<JsonException>(() => LaunchSettingsDocument.Parse("{ \"profiles\": "));
        var document = LaunchSettingsDocument.Parse(Settings);
        var profiles = document.ReadProfiles();
        Assert.Throws<ArgumentException>(() => document.With([Keep(profiles[0]), Keep(profiles[1] with { Name = "app" }) with { OriginalName = "Tool" }]));
    }
}
