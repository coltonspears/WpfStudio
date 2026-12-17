namespace WpfStudio.Workspace.Tests;

/// <summary>The members the navigation bar lists after a file's own: other parts of a partial type, and members of source base types.</summary>
public sealed class TypeMembersTests
{
    [Fact]
    public async Task OtherPartsAndSourceBaseTypesAreListedWithWhereTheyAre()
    {
        using var fixture = RoslynFixture.Create(
            """
            namespace Shop;
            public partial class OrderViewModel : ViewModelBase
            {
                public void Sa$$ve() { }
                public override void Refresh() { }
            }
            """,
            """
            namespace Shop;
            public partial class OrderViewModel
            {
                private int _count;
                public string Title { get; set; } = "";
                public OrderViewModel(int count) { _count = count; }
                public class Nested { }
            }
            """,
            """
            namespace Shop;
            public abstract class ViewModelBase : System.ComponentModel.INotifyPropertyChanged
            {
                public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
                public virtual void Refresh() { }
                protected void Raise(string name) { }
                private void Hidden() { }
                protected ViewModelBase() { }
                public int this[int index] => index;
            }
            """);
        var found = await TypeMembers.FindAsync(fixture.Document, fixture.Position, CancellationToken.None);
        Assert.Equal(
            [("_count", "Field", "int", "Source1.cs", false), ("Title", "Property", "string", "Source1.cs", false), ("OrderViewModel(int count)", "Constructor", null, "Source1.cs", false),
             ("PropertyChanged", "Event", "PropertyChangedEventHandler?", "ViewModelBase", true), ("Raise(string name)", "Method", "void", "ViewModelBase", true),
             ("this[int index]", "Property", "int", "ViewModelBase", true)],
            found.Select(member => (member.Name, member.Kind, member.Type, member.Origin, member.Inherited)));
        Assert.All(found, member => Assert.NotEqual(fixture.Document.FilePath, member.Location.SourceTree!.FilePath));
    }

    [Fact]
    public async Task OutsideATypeThereIsNothing()
    {
        using var fixture = RoslynFixture.Create("using Sys$$tem;\nclass Only { void A() { } }");
        Assert.Empty(await TypeMembers.FindAsync(fixture.Document, fixture.Position, CancellationToken.None));
    }
}
