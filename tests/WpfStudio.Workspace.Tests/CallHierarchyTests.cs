using Microsoft.CodeAnalysis;

namespace WpfStudio.Workspace.Tests;

public sealed class CallHierarchyTests
{
    private const string Services = """
        namespace App.Services;
        public interface IStore { void Save(); }
        public abstract class StoreBase : IStore { public abstract void Save(); }
        public sealed class FileStore : StoreBase
        {
            public override void Save() { Flush(); Count = Count + 1; var copy = new FileStore(); System.Func<int> later = () => Measure(); }
            private void Flush() { }
            private int Measure() => Count;
            public int Count { get; set; }
        }
        public sealed class MemoryStore : IStore { public void Save() { } }
        """;

    private const string Callers = """
        namespace App;
        public class Editor
        {
            private readonly App.Services.IStore _store = new App.Services.MemoryStore();
            public void SaveThroughInterface() => _store.Save();
            public void SaveFile(App.Services.FileStore file) => file.Save();
            public void SaveBase(App.Services.StoreBase store) { store.Save(); store.Save(); }
            public int Total(App.Services.FileStore file) { return file.Count; }
            public System.Action Later(App.Services.FileStore file) => () => file.Save();
        }
        """;

    [Fact]
    public async Task CallersOfAnImplementationIncludeCallsThroughTheInterfaceAndBase()
    {
        using var fixture = RoslynFixture.Create(Services.Replace("public override void Save()", "public override void Sa$$ve()", StringComparison.Ordinal), Callers);
        var member = await CallHierarchy.MemberAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
        Assert.Equal("FileStore.Save", CallHierarchy.Display(member!));

        var calls = await CallHierarchy.FindCallersAsync(member!, fixture.Solution, CancellationToken.None);
        var callers = calls.Select(call => CallHierarchy.Display(call.Member)).ToArray();
        Assert.Equal(["Editor.SaveThroughInterface", "Editor.SaveFile", "Editor.SaveBase", "Editor.SaveBase", "Editor.Later"], callers);
        Assert.Equal("IStore.Save", CallHierarchy.Display(calls[0].Through!));
        Assert.Null(calls[1].Through);
        Assert.Equal("StoreBase.Save", CallHierarchy.Display(calls[2].Through!));
    }

    [Fact]
    public async Task CallersOfAnInterfaceMemberIncludeCallsStraightToItsImplementations()
    {
        using var fixture = RoslynFixture.Create(Services.Replace("IStore { void Save(); }", "IStore { void Sa$$ve(); }", StringComparison.Ordinal), Callers);
        var member = await CallHierarchy.MemberAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
        Assert.Equal("IStore.Save", CallHierarchy.Display(member!));
        var calls = await CallHierarchy.FindCallersAsync(member!, fixture.Solution, CancellationToken.None);
        Assert.Equal(5, calls.Count);
        Assert.Null(calls[0].Through);
        Assert.All(calls.Skip(1), call => Assert.NotNull(call.Through));
    }

    [Fact]
    public async Task APropertyIsAskedAboutFromItsUseAndCallersAreTheMembersAroundThem()
    {
        using var fixture = RoslynFixture.Create(Services, Callers.Replace("return file.Count;", "return file.Co$$unt;", StringComparison.Ordinal));
        var member = await CallHierarchy.MemberAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
        Assert.IsAssignableFrom<IPropertySymbol>(member);
        var calls = await CallHierarchy.FindCallersAsync(member!, fixture.Solution, CancellationToken.None);
        Assert.Equal(["Editor.Total", "FileStore.Save", "FileStore.Save", "FileStore.Measure"],
            calls.OrderBy(call => call.Location.SourceTree!.FilePath.Contains("Source1", StringComparison.Ordinal) ? 0 : 1).ThenBy(call => call.Location.SourceSpan.Start)
                .Select(call => CallHierarchy.Display(call.Member)).ToArray());
    }

    [Fact]
    public async Task CallsFromAMemberListWhatItsBodyCallsIncludingInsideLambdas()
    {
        using var fixture = RoslynFixture.Create(Services.Replace("{ Flush(); Count", "{ Fl$$ush(); Count", StringComparison.Ordinal));
        // The caret on a call names the callee; inside the body but on nothing callable names the member around it.
        var flush = await CallHierarchy.MemberAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
        Assert.Equal("FileStore.Flush", CallHierarchy.Display(flush!));
        var text = (await fixture.Document.GetTextAsync()).ToString();
        var save = await CallHierarchy.MemberAtAsync(fixture.Document, text.IndexOf("var copy", StringComparison.Ordinal), CancellationToken.None);
        Assert.Equal("FileStore.Save", CallHierarchy.Display(save!));

        var calls = await CallHierarchy.FindCallsFromAsync(save!, fixture.Solution, CancellationToken.None);
        Assert.Equal(["FileStore.Flush", "FileStore.Count", "FileStore.Count", "new FileStore", "FileStore.Measure"],
            calls.Select(call => CallHierarchy.Display(call.Member)).ToArray());
    }

    [Fact]
    public async Task AMemberFoundByIdCanBeAskedAboutInTurn()
    {
        using var fixture = RoslynFixture.Create(Services, Callers.Replace("public void SaveFile", "public void Save$$File", StringComparison.Ordinal));
        var member = await CallHierarchy.MemberAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
        var id = CallHierarchy.IdOf(member!);
        Assert.Equal("M:App.Editor.SaveFile(App.Services.FileStore)", id);
        var again = await CallHierarchy.FromIdAsync(fixture.Solution, id!, CancellationToken.None);
        Assert.True(SymbolEqualityComparer.Default.Equals(member, again));
        Assert.Null(await CallHierarchy.FromIdAsync(fixture.Solution, "M:App.Editor.Gone", CancellationToken.None));

        var calls = await CallHierarchy.FindCallsFromAsync(again!, fixture.Solution, CancellationToken.None);
        Assert.Equal("FileStore.Save", CallHierarchy.Display(Assert.Single(calls).Member));
    }

    [Fact]
    public async Task ATypeNameOrFieldIsNotAMemberToAskAbout()
    {
        using var fixture = RoslynFixture.Create(Services, "class Use { int _fi$$eld; }");
        Assert.Null(await CallHierarchy.MemberAtAsync(fixture.Document, fixture.Position, CancellationToken.None));
    }
}
