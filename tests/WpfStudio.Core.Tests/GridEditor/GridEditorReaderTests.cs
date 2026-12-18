using WpfStudio.Core.Xaml;

namespace WpfStudio.Core.Tests.GridEditor;

/// <summary>Finding the Grid around the caret and reading its rows, columns and children in both forms.</summary>
public sealed class GridEditorReaderTests
{
    private static readonly string Nested = """
        <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Grid x:Name="Outer">
            <Grid.ColumnDefinitions>
              <ColumnDefinition Width="120" />
              <ColumnDefinition />
            </Grid.ColumnDefinitions>
            <StackPanel Grid.Column="1">
              <TextBlock Text="Deep" />
            </StackPanel>
            <Grid x:Name="Inner" Grid.Column="1">
              <Grid.RowDefinitions><RowDefinition /><RowDefinition /></Grid.RowDefinitions>
              <Button Grid.Row="1" Content="Inner button" />
            </Grid>
          </Grid>
        </Window>
        """.ReplaceLineEndings("\n");

    private static int At(string text, string marker, int plus = 1) => text.IndexOf(marker, StringComparison.Ordinal) + plus;

    [Fact]
    public void ACaretDeepInsideAChildFindsTheGridAndTheChildsCell()
    {
        var read = GridEditorReader.ReadAt(Nested, At(Nested, "Deep"));

        Assert.Null(read.Error);
        var grid = Assert.IsType<GridEditorGrid>(read.Grid);
        Assert.Equal("Outer", grid.XName);
        Assert.Equal("Grid · Outer", grid.Title);
        Assert.Equal(1, grid.CaretColumn);
        Assert.Equal(0, grid.CaretRow);
        Assert.Equal(["StackPanel on line 7", "Grid Inner"], grid.Children.Select(child => child.Label));
        Assert.Equal(Nested.IndexOf("<Grid x:Name=\"Outer\">", StringComparison.Ordinal), grid.Start);
        Assert.Equal(grid.Source, Nested[grid.Start..grid.End]);
    }

    [Fact]
    public void ACaretInTheDefinitionsSelectsThatColumn()
    {
        var read = GridEditorReader.ReadAt(Nested, At(Nested, "<ColumnDefinition />"));

        Assert.Equal("Outer", read.Grid!.XName);
        Assert.Equal(1, read.Grid.CaretColumn);
        Assert.Null(read.Grid.CaretRow);
    }

    [Fact]
    public void ACaretInANestedGridFindsTheNestedGrid()
    {
        var inChild = GridEditorReader.ReadAt(Nested, At(Nested, "Inner button"));
        Assert.Equal("Inner", inChild.Grid!.XName);
        Assert.Equal(1, inChild.Grid.CaretRow);
        Assert.Equal(2, inChild.Grid.Rows.Count);

        var inStartTag = GridEditorReader.ReadAt(Nested, At(Nested, "x:Name=\"Inner\""));
        Assert.Equal("Inner", inStartTag.Grid!.XName);
        Assert.Null(inStartTag.Grid.CaretRow);

        // The outer Grid's end tag is still the outer Grid.
        Assert.Equal("Outer", GridEditorReader.ReadAt(Nested, Nested.LastIndexOf("</Grid>", StringComparison.Ordinal) + 2).Grid!.XName);
    }

    [Fact]
    public void NoGridAroundTheCaretOrAFileThatIsNotWellFormedSaysWhy()
    {
        var outside = GridEditorReader.ReadAt(Nested, 3);
        Assert.Null(outside.Grid);
        Assert.Equal(GridEditorReader.NoGridMessage, outside.Error);

        var broken = GridEditorReader.ReadAt("<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Button></Grid>", 10);
        Assert.Null(broken.Grid);
        Assert.Contains("not well formed", broken.Error);
    }

    [Fact]
    public void OtherPanelsAndGridsOfOtherNamespacesArePassedOver()
    {
        var text = """
            <p:Grid xmlns:p="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:local="clr-namespace:Shop">
              <local:Grid p:Grid.Row="0">
                <p:StackPanel><p:Button Content="Here" /></p:StackPanel>
              </local:Grid>
            </p:Grid>
            """.ReplaceLineEndings("\n");

        var read = GridEditorReader.ReadAt(text, At(text, "Here"));

        Assert.Equal("p:Grid", read.Grid!.Name);
        Assert.Equal(0, read.Grid.Start);
        Assert.Equal("Grid on line 2", Assert.Single(read.Grid.Children).Label);
    }

    [Fact]
    public void ElementDefinitionsAreReadWithEveryValueTheFormEdits()
    {
        var text = """
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <Grid.RowDefinitions>
                <RowDefinition Height="Auto" MinHeight="24" MaxHeight="{StaticResource HeaderMax}" x:Name="Header" />
                <RowDefinition Height="2*" SharedSizeGroup="Body" />
                <RowDefinition Height="1in" />
                <RowDefinition />
              </Grid.RowDefinitions>
              <Grid.ColumnDefinitions>
                <ColumnDefinition Width="120px" />
              </Grid.ColumnDefinitions>
              <Grid Grid.Row="1">
                <Grid.ColumnDefinitions><ColumnDefinition SharedSizeGroup="Labels" /></Grid.ColumnDefinitions>
              </Grid>
            </Grid>
            """.ReplaceLineEndings("\n");

        var grid = GridEditorReader.ReadAt(text, 1).Grid!;

        Assert.Equal(GridEditorForm.Elements, grid.Rows.Form);
        Assert.True(grid.Rows.CanEdit);
        Assert.Equal([GridEditorSize.Auto, GridEditorSize.Stars(2), GridEditorSize.AsWritten("1in"), GridEditorSize.OneStar], grid.Rows.Items.Select(row => row.Size));
        var header = grid.Rows.Items[0];
        Assert.Equal(("24", "{StaticResource HeaderMax}", "Header"), (header.Min, header.Max, header.Name));
        Assert.Equal("Body", grid.Rows.Items[1].SharedSizeGroup);
        Assert.Equal(GridEditorSize.Pixels(120), Assert.Single(grid.Columns.Items).Size);
        Assert.Equal(["Body", "Labels"], grid.SharedSizeGroups);
        Assert.Equal("1in", grid.Rows.Items[2].Size.Format());
        Assert.Equal("2*", grid.Rows.Items[1].Size.Format());
    }

    [Fact]
    public void TheShortAttributeFormAndAGridWithoutDefinitionsAreRead()
    {
        var text = "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" RowDefinitions=\"Auto, *,2*, 48\"><Button Grid.Row=\"3\" /></Grid>";

        var grid = GridEditorReader.ReadAt(text, 1).Grid!;

        Assert.Equal(GridEditorForm.Attribute, grid.Rows.Form);
        Assert.Equal([GridEditorSize.Auto, GridEditorSize.OneStar, GridEditorSize.Stars(2), GridEditorSize.Pixels(48)], grid.Rows.Items.Select(row => row.Size));
        Assert.Equal(GridEditorForm.None, grid.Columns.Form);
        var only = Assert.Single(grid.Columns.Items);
        Assert.True(only.IsImplicit);
        Assert.Equal(GridEditorSize.OneStar, only.Size);
        Assert.Equal(3, Assert.Single(grid.Children).Row.Index);

        var bound = GridEditorReader.ReadAt("<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" ColumnDefinitions=\"{Binding Columns}\" />", 1).Grid!;
        Assert.False(bound.Columns.CanEdit);
        Assert.Contains("{Binding Columns}", bound.Columns.Problem);
    }

    [Fact]
    public void ChildrenReportMarkupAndValuesThatAreNotWholeNumbers()
    {
        var text = """
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <TextBlock Grid.Row="{Binding Row}" Grid.Column="1" Grid.ColumnSpan="2" />
              <Button Grid.Row="two" />
              <Border Grid.RowSpan="0" />
            </Grid>
            """.ReplaceLineEndings("\n");

        var children = GridEditorReader.ReadAt(text, 1).Grid!.Children;

        Assert.Contains("{Binding Row}", children[0].Row.Problem);
        Assert.True(children[0].Column.IsKnown);
        Assert.Equal((1, 2, true, true), (children[0].Column.Index, children[0].Column.Span, children[0].Column.IndexWritten, children[0].Column.SpanWritten));
        Assert.Contains("\"two\"", children[1].Row.Problem);
        Assert.False(children[2].Row.IsKnown);
        Assert.True(children[2].Column.IsKnown);
    }

    [Fact]
    public void DefinitionsThatShareALineWithACommentCannotBeEdited()
    {
        var text = "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Grid.RowDefinitions><RowDefinition /><!-- body --><RowDefinition /></Grid.RowDefinitions></Grid>";

        var rows = GridEditorReader.ReadAt(text, 1).Grid!.Rows;

        Assert.False(rows.CanEdit);
        Assert.Contains("own line", rows.Problem);
    }
}
