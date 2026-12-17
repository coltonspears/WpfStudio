using WpfStudio.App.Features.Refactoring;
using WpfStudio.Contracts;

namespace WpfStudio.Shell.Tests;

/// <summary>The change signature form: the preview as the list changes, what it refuses before asking the worker, and what it sends.</summary>
public sealed class ChangeSignatureFormTests
{
    private static readonly ChangeSignatureRequest Request = new(@"C:\App\Orders.cs", 120, 4);

    private static ChangeSignatureInfo Info(params ChangeSignatureParameter[] parameters) =>
        new(4, "Method", "Save", "public void Save", "(", ")", parameters, 3, 2, ["IStore.Save(int, string)"], ["int", "string", "Customer"]);

    private static ChangeSignatureFormViewModel Open(ChangeSignatureInfo info, Func<ChangeSignatureFormViewModel, Task<string?>>? submit = null)
    {
        var form = new ChangeSignatureFormViewModel(submit ?? (_ => Task.FromResult<string?>(null)));
        form.Open(null!, Request, "class Orders { }", info);
        return form;
    }

    [Fact]
    public void OpeningShowsTheSignatureAndHowFarTheChangeReaches()
    {
        var form = Open(Info(new("id", "int", "", null, false, false), new("name", "string", "", "\"\"", false, false)));
        Assert.True(form.IsOpen);
        Assert.Equal("Change signature: Save", form.Title);
        Assert.Equal("public void Save(int id, string name = \"\")", form.Preview);
        Assert.Equal("3 calls in 2 files change · also changes IStore.Save(int, string)", form.Reach);
        Assert.Equal(["int", "string", "Customer"], form.TypeNames);
        Assert.False(form.HasChanges);
        Assert.False(form.ReviewCommand.CanExecute(null));
    }

    [Fact]
    public void ReorderingRenamingAndRemovingUpdateThePreviewAndTheEdits()
    {
        var form = Open(Info(new("id", "int", "", null, false, false), new("name", "string", "", null, false, false), new("flag", "bool", "", null, false, false)));
        form.Rows[1].MoveUpCommand.Execute(null);
        Assert.Equal("public void Save(string name, int id, bool flag)", form.Preview);
        form.Rows[1].Name = "orderId";
        Assert.Equal("Was id", form.Rows[1].Note);
        form.Rows[2].ToggleRemoveCommand.Execute(null);
        Assert.Equal("public void Save(string name, int orderId)", form.Preview);
        Assert.True(form.ReviewCommand.CanExecute(null));
        Assert.Equal([new ChangeSignatureParameterEdit(1, "name"), new ChangeSignatureParameterEdit(0, "orderId")], form.Edits());
        form.Rows[2].ToggleRemoveCommand.Execute(null);
        Assert.Equal(3, form.Edits().Count);
    }

    [Fact]
    public void ProblemsAreShownBeforeTheWorkerIsAsked()
    {
        var form = Open(Info(new("id", "int", "", null, false, false), new("name", "string", "", "\"\"", false, false)));
        form.Rows[0].Name = "class";
        Assert.Contains("keyword", form.Problem);
        Assert.False(form.ReviewCommand.CanExecute(null));
        form.Rows[0].Name = "name";
        Assert.Equal("Two parameters are named name.", form.Problem);
        form.Rows[0].Name = "id";
        form.Rows[1].MoveUpCommand.Execute(null);
        Assert.Contains("cannot follow a parameter that has one", form.Problem);

        var extension = Open(Info(new("text", "string", "this", null, false, true), new("count", "int", "", null, false, false)));
        extension.Rows[1].MoveUpCommand.Execute(null);
        Assert.Equal("The 'this' parameter of an extension method stays first.", extension.Problem);
    }

    [Fact]
    public void AddingAParameterChecksTheTypeAndNameAsTypedAndKeepsParamsLast()
    {
        var form = Open(Info(new("id", "int", "", null, false, false), new("rest", "object[]", "params", null, true, false)));
        Assert.False(form.AddParameterCommand.CanExecute(null));
        form.NewType = "List<";
        form.NewName = "items";
        Assert.Contains("not a type name", form.AddProblem);
        form.NewType = "List<Customer>";
        Assert.Equal("Give the calls a value, or the parameter a default value.", form.AddProblem);
        form.NewCallSiteValue = "null";
        form.NewNamed = true;
        Assert.True(form.AddParameterCommand.CanExecute(null));
        form.AddParameterCommand.Execute(null);

        Assert.Equal("public void Save(int id, List<Customer> items, params object[] rest)", form.Preview);
        Assert.Equal("New · calls pass items: null", form.Rows[1].Note);
        Assert.Equal("", form.NewType);
        Assert.Equal(new ChangeSignatureParameterEdit(null, "items", "List<Customer>", null, "null", true), form.Edits()[1]);
        form.Rows[1].ToggleRemoveCommand.Execute(null);
        Assert.Equal(2, form.Rows.Count);
    }

    [Fact]
    public async Task AWorkerRefusalStaysOnTheFormAndSuccessIsLeftToTheShell()
    {
        var calls = 0;
        var form = Open(Info(new("id", "int", "", null, false, false), new("name", "string", "", null, false, false)), _ =>
        {
            calls++;
            return Task.FromResult<string?>(calls == 1 ? "Parameter 'name' is still used in Save." : null);
        });
        form.Rows[1].ToggleRemoveCommand.Execute(null);
        await form.ReviewCommand.ExecuteAsync(null);
        Assert.True(form.IsOpen);
        Assert.Equal("Parameter 'name' is still used in Save.", form.Error);
        form.Rows[1].ToggleRemoveCommand.Execute(null);
        Assert.Equal("", form.Error);
        form.Rows[1].Name = "title";
        await form.ReviewCommand.ExecuteAsync(null);
        Assert.Equal(2, calls);
        Assert.Equal("", form.Error);
        form.CancelCommand.Execute(null);
        Assert.False(form.IsOpen);
    }
}
