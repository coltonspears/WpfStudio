using WpfStudio.Core.Text;
using WpfStudio.Core.Xaml;

namespace WpfStudio.Core.Tests.GridEditor;

/// <summary>Planning an edited list of rows and columns: definitions in the file's form, children renumbered, untouched text kept to the byte.</summary>
public sealed class GridEditorPlannerTests
{
    private static readonly string View = """
        <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
            <Grid x:Name="Root">
                <Grid.RowDefinitions>
                    <RowDefinition Height="Auto" />
                    <RowDefinition MinHeight="40" />
                    <RowDefinition Height="2*" SharedSizeGroup="Body" />
                    <RowDefinition Height="32" />
                </Grid.RowDefinitions>
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="200" />
                    <ColumnDefinition />
                </Grid.ColumnDefinitions>
                <TextBlock Text="Title" Grid.ColumnSpan="2" />
                <ListBox x:Name="Items" Grid.Row="1" Grid.RowSpan="2" />
                <StackPanel Grid.Row="1" Grid.Column="1">
                    <TextBox Text="{Binding Query}" />
                </StackPanel>
                <Border Grid.Row="2" Grid.Column="1" />
                <Button Content="Save" Grid.Row="3" Grid.Column="1" />
            </Grid>
        </Window>

        """.ReplaceLineEndings("\n");

    private static GridEditorGrid Read(string text, string marker = "<Grid") => GridEditorReader.ReadAt(text, text.IndexOf(marker, StringComparison.Ordinal) + 1).Grid!;

    private static GridEditorLine Kept(GridEditorGrid grid, GridEditorAxis axis, int index) => GridEditorLine.From(grid.Definitions(axis).Items[index]);

    private static List<GridEditorLine> Lines(GridEditorGrid grid, GridEditorAxis axis) => [.. grid.Definitions(axis).Items.Select(GridEditorLine.From)];

    private static GridEditorPlan Plan(string text, GridEditorGrid grid, IReadOnlyList<GridEditorLine>? rows = null, IReadOnlyList<GridEditorLine>? columns = null,
        GridEditorOrphans orphans = GridEditorOrphans.MoveToNearest)
    {
        var plan = GridEditorPlanner.Plan(text, grid, new(rows ?? Lines(grid, GridEditorAxis.Rows), columns ?? Lines(grid, GridEditorAxis.Columns), orphans));
        Assert.Null(plan.Error);
        Assert.Equal(plan.Text, WhitespaceCleanup.Apply(text, plan.Edits));
        // The editor applies them from the end, one by one: the same text must come out.
        var applied = text;
        foreach (var edit in plan.Edits.OrderByDescending(edit => edit.Start)) applied = applied[..edit.Start] + edit.Text + applied[(edit.Start + edit.Length)..];
        Assert.Equal(plan.Text, applied);
        return plan;
    }

    private static string Replace(string text, params (string Old, string New)[] replacements)
    {
        foreach (var (old, replacement) in replacements)
        {
            Assert.Equal(1, text.Split(old).Length - 1);
            text = text.Replace(old, replacement, StringComparison.Ordinal);
        }
        return text;
    }

    [Fact]
    public void InsertingARowInTheMiddleRenumbersTheChildrenBelowAndGrowsASpanAcrossIt()
    {
        var grid = Read(View);
        List<GridEditorLine> rows = [Kept(grid, GridEditorAxis.Rows, 0), Kept(grid, GridEditorAxis.Rows, 1), new(null, GridEditorSize.Auto), Kept(grid, GridEditorAxis.Rows, 2), Kept(grid, GridEditorAxis.Rows, 3)];

        var plan = Plan(View, grid, rows);

        Assert.Equal(Replace(View,
            ("<RowDefinition MinHeight=\"40\" />\n", "<RowDefinition MinHeight=\"40\" />\n            <RowDefinition Height=\"Auto\" />\n"),
            ("Grid.Row=\"1\" Grid.RowSpan=\"2\"", "Grid.Row=\"1\" Grid.RowSpan=\"3\""),
            ("<Border Grid.Row=\"2\"", "<Border Grid.Row=\"3\""),
            ("Content=\"Save\" Grid.Row=\"3\"", "Content=\"Save\" Grid.Row=\"4\"")), plan.Text);
        Assert.Equal(["ListBox Items spans 3 rows instead of 2", "Border on line 18 moves from row 2 to row 3", "Button \"Save\" moves from row 3 to row 4"], plan.Moves);
        Assert.Equal([new GridEditorDiffLine(GridEditorAxis.Rows, true, "<RowDefinition Height=\"Auto\" />")], plan.Diff);
        Assert.Empty(plan.Notes);
        // Four small edits: the new line and three values.
        Assert.Equal(4, plan.Edits.Count);

        var (rowCounts, columnCounts) = GridEditorPlanner.Counts(grid, new(rows, Lines(grid, GridEditorAxis.Columns)));
        Assert.Equal([1, 2, 1, 2, 1], rowCounts);
        Assert.Equal([2, 4], columnCounts);
    }

    [Fact]
    public void DeletingARowMovesItsChildrenToTheRowAboveOrDeletesThem()
    {
        var grid = Read(View);
        List<GridEditorLine> rows = [Kept(grid, GridEditorAxis.Rows, 0), Kept(grid, GridEditorAxis.Rows, 2), Kept(grid, GridEditorAxis.Rows, 3)];
        Assert.Equal(["StackPanel on line 15"], GridEditorPlanner.Orphans(grid, GridEditorAxis.Rows, rows).Select(child => child.Label));

        var moved = Plan(View, grid, rows);

        var shrunk = Replace(View,
            ("            <RowDefinition MinHeight=\"40\" />\n", ""),
            ("Grid.Row=\"1\" Grid.RowSpan=\"2\"", "Grid.Row=\"1\" Grid.RowSpan=\"1\""),
            ("<Border Grid.Row=\"2\"", "<Border Grid.Row=\"1\""),
            ("Content=\"Save\" Grid.Row=\"3\"", "Content=\"Save\" Grid.Row=\"2\""));
        Assert.Equal(Replace(shrunk, ("<StackPanel Grid.Row=\"1\"", "<StackPanel Grid.Row=\"0\"")), moved.Text);
        Assert.Equal(["ListBox Items spans 1 row instead of 2", "StackPanel on line 15 moves from row 1, which is deleted, to row 0",
            "Border on line 18 moves from row 2 to row 1", "Button \"Save\" moves from row 3 to row 2"], moved.Moves);
        Assert.Equal([new GridEditorDiffLine(GridEditorAxis.Rows, false, "<RowDefinition MinHeight=\"40\" />")], moved.Diff);

        var deleted = Plan(View, grid, rows, orphans: GridEditorOrphans.Delete);

        Assert.Equal(Replace(shrunk, ("""
                    <StackPanel Grid.Row="1" Grid.Column="1">
                        <TextBox Text="{Binding Query}" />
                    </StackPanel>

            """.ReplaceLineEndings("\n"), "")), deleted.Text);
        Assert.Contains("StackPanel on line 15 is deleted with row 1", deleted.Moves);
        Assert.Equal((0, 1), (moved.Deleted, deleted.Deleted));
        Assert.DoesNotContain("TextBox", deleted.Text);

        // The choice can differ for each deleted row; the one made for the child's row wins over the default.
        var chosen = GridEditorPlanner.Plan(View, grid, new(rows, Lines(grid, GridEditorAxis.Columns), GridEditorOrphans.Delete)
        {
            RowOrphans = new Dictionary<int, GridEditorOrphans> { [1] = GridEditorOrphans.MoveToNearest },
        });
        Assert.Equal(moved.Text, chosen.Text);
        // A choice made for the child itself wins over both.
        var stackPanel = grid.Children.Single(child => child.Name == "StackPanel");
        var own = GridEditorPlanner.Plan(View, grid, new(rows, Lines(grid, GridEditorAxis.Columns))
        {
            RowOrphans = new Dictionary<int, GridEditorOrphans> { [1] = GridEditorOrphans.MoveToNearest },
            ChildOrphans = new Dictionary<int, GridEditorOrphans> { [stackPanel.Start] = GridEditorOrphans.Delete },
        });
        Assert.Equal(deleted.Text, own.Text);
        // Counted where they go: the StackPanel in row 0 when it moves, nowhere when it is deleted.
        Assert.Equal([2, 2, 1], GridEditorPlanner.Counts(grid, new(rows, Lines(grid, GridEditorAxis.Columns))).Rows);
        Assert.Equal([1, 2, 1], GridEditorPlanner.Counts(grid, new(rows, Lines(grid, GridEditorAxis.Columns))
        {
            ChildOrphans = new Dictionary<int, GridEditorOrphans> { [stackPanel.Start] = GridEditorOrphans.Delete },
        }).Rows);
    }

    [Fact]
    public void MovingAColumnMovesItsChildrenAndKeepsEveryAttributeTheyWrote()
    {
        var grid = Read(View);

        var plan = Plan(View, grid, columns: [Kept(grid, GridEditorAxis.Columns, 1), Kept(grid, GridEditorAxis.Columns, 0)]);

        Assert.Equal(Replace(View,
            ("""
                        <ColumnDefinition Width="200" />
                        <ColumnDefinition />

            """.ReplaceLineEndings("\n"), """
                        <ColumnDefinition />
                        <ColumnDefinition Width="200" />

            """.ReplaceLineEndings("\n")),
            ("Grid.RowSpan=\"2\" />", "Grid.RowSpan=\"2\" Grid.Column=\"1\" />"),
            ("<StackPanel Grid.Row=\"1\" Grid.Column=\"1\">", "<StackPanel Grid.Row=\"1\" Grid.Column=\"0\">"),
            ("<Border Grid.Row=\"2\" Grid.Column=\"1\" />", "<Border Grid.Row=\"2\" Grid.Column=\"0\" />"),
            ("Grid.Row=\"3\" Grid.Column=\"1\" />", "Grid.Row=\"3\" Grid.Column=\"0\" />")), plan.Text);
        // The title spans both columns before and after, so it is not touched; Grid.Column="0" is written where it was written before, and nowhere else.
        Assert.Contains("<TextBlock Text=\"Title\" Grid.ColumnSpan=\"2\" />", plan.Text);
        Assert.Equal(["ListBox Items moves from column 0 to column 1", "StackPanel on line 15 moves from column 1 to column 0",
            "Border on line 18 moves from column 1 to column 0", "Button \"Save\" moves from column 1 to column 0"], plan.Moves);
    }

    [Fact]
    public void ChangedValuesAreWrittenShortestAndUnchangedOnesKeepTheirText()
    {
        var grid = Read(View);
        List<GridEditorLine> rows =
        [
            Kept(grid, GridEditorAxis.Rows, 0) with { Size = GridEditorSize.OneStar },
            Kept(grid, GridEditorAxis.Rows, 1) with { Min = null, Max = "120", SharedSizeGroup = "Body" },
            Kept(grid, GridEditorAxis.Rows, 2) with { Size = GridEditorSize.Stars(2) },
            Kept(grid, GridEditorAxis.Rows, 3) with { Size = GridEditorSize.Stars(0.5) },
        ];

        var plan = Plan(View, grid, rows);

        Assert.Equal(Replace(View,
            ("<RowDefinition Height=\"Auto\" />", "<RowDefinition />"),
            ("<RowDefinition MinHeight=\"40\" />", "<RowDefinition MaxHeight=\"120\" SharedSizeGroup=\"Body\" />"),
            ("<RowDefinition Height=\"32\" />", "<RowDefinition Height=\"0.5*\" />")), plan.Text);
        Assert.Empty(plan.Moves);

        var unchanged = GridEditorPlanner.Plan(View, grid, GridEditorChange.Unchanged(grid));
        Assert.False(unchanged.HasChanges);
        Assert.Equal(View, unchanged.Text);
    }

    [Fact]
    public void AWpfNamespaceBoundToAPrefixGivesDefinitionsAndAttachedPropertiesThatPrefix()
    {
        var text = """
            <UserControl xmlns="clr-namespace:Shop.Controls" xmlns:p="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <p:Grid>
                <p:Grid.RowDefinitions>
                  <p:RowDefinition Height="Auto"/>
                  <p:RowDefinition/>
                </p:Grid.RowDefinitions>
                <p:Button Content="Top"/>
                <p:TextBlock p:Grid.Row="1" Text="Body"/>
                <Badge p:Grid.Row="1"/>
              </p:Grid>
            </UserControl>

            """.ReplaceLineEndings("\n");
        var grid = Read(text, "<p:Grid>");
        Assert.Equal(1, GridEditorReader.ReadAt(text, text.IndexOf("<Badge", StringComparison.Ordinal) + 1).Grid!.CaretRow);

        var plan = Plan(text, grid, [new(null, GridEditorSize.Pixels(20)), Kept(grid, GridEditorAxis.Rows, 0), Kept(grid, GridEditorAxis.Rows, 1)],
            [Kept(grid, GridEditorAxis.Columns, 0), new(null, GridEditorSize.Auto)]);

        Assert.Equal(Replace(text,
            ("    </p:Grid.RowDefinitions>\n", "    </p:Grid.RowDefinitions>\n    <p:Grid.ColumnDefinitions>\n      <p:ColumnDefinition/>\n      <p:ColumnDefinition Width=\"Auto\"/>\n    </p:Grid.ColumnDefinitions>\n"),
            ("      <p:RowDefinition Height=\"Auto\"/>", "      <p:RowDefinition Height=\"20\"/>\n      <p:RowDefinition Height=\"Auto\"/>"),
            ("<p:Button Content=\"Top\"/>", "<p:Button Content=\"Top\" p:Grid.Row=\"1\"/>"),
            ("<p:TextBlock p:Grid.Row=\"1\"", "<p:TextBlock p:Grid.Row=\"2\""),
            ("<Badge p:Grid.Row=\"1\"/>", "<Badge p:Grid.Row=\"2\"/>")), plan.Text);
        Assert.Equal(["Button \"Top\" moves from row 0 to row 1", "TextBlock \"Body\" moves from row 1 to row 2", "Badge on line 9 moves from row 1 to row 2"], plan.Moves);
    }

    [Fact]
    public void MarkupValuesAreKeptAndAChildPlacedByABindingIsLeftAlone()
    {
        var text = """
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <Grid.RowDefinitions>
                <RowDefinition Height="{Binding HeaderHeight}" />
                <RowDefinition MinHeight="{StaticResource RowMin}" />
              </Grid.RowDefinitions>
              <TextBlock Grid.Row="{Binding Row}" Text="Bound" />
              <Button Grid.Row="1" Content="Fixed" />
            </Grid>

            """.ReplaceLineEndings("\n");
        var grid = Read(text);
        Assert.Equal(GridEditorSize.AsWritten("{Binding HeaderHeight}"), grid.Rows.Items[0].Size);

        var plan = Plan(text, grid, [new(null, GridEditorSize.Auto), Kept(grid, GridEditorAxis.Rows, 0), Kept(grid, GridEditorAxis.Rows, 1) with { Size = GridEditorSize.Auto }]);

        Assert.Equal(Replace(text,
            ("    <RowDefinition Height=\"{Binding HeaderHeight}\" />\n", "    <RowDefinition Height=\"Auto\" />\n    <RowDefinition Height=\"{Binding HeaderHeight}\" />\n"),
            ("<RowDefinition MinHeight=\"{StaticResource RowMin}\" />", "<RowDefinition MinHeight=\"{StaticResource RowMin}\" Height=\"Auto\" />"),
            ("<Button Grid.Row=\"1\"", "<Button Grid.Row=\"2\"")), plan.Text);
        Assert.Equal(["TextBlock \"Bound\": its row is set by {Binding Row}, so it was left where it is."], plan.Notes);
        Assert.Equal(["Button \"Fixed\" moves from row 1 to row 2"], plan.Moves);
    }

    [Fact]
    public void LinesThePlanDoesNotChangeKeepEveryByteOfTheirLayout()
    {
        var text = "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n"
            + "      xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">  \n"
            + "\t<Grid.RowDefinitions>\n"
            + "\t\t<!-- Header -->\n"
            + "\t\t<RowDefinition Height = \"Auto\"   />   <!-- keeps its comment -->\n"
            + "\n"
            + "\t\t<RowDefinition/>\n"
            + "\t</Grid.RowDefinitions>\n"
            + "\t<TextBlock   Text='Hello'\n"
            + "\t             Grid.Row='1'   />\n"
            + "\t<Button\n"
            + "\t\tContent=\"Go\" />\t\n"
            + "</Grid>";
        var grid = Read(text);

        var plan = Plan(text, grid, [Kept(grid, GridEditorAxis.Rows, 1), Kept(grid, GridEditorAxis.Rows, 0)]);

        Assert.Equal("<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n"
            + "      xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">  \n"
            + "\t<Grid.RowDefinitions>\n"
            + "\t\t<!-- Header -->\n"
            + "\n"
            + "\t\t<RowDefinition/>\n"
            + "\t\t<RowDefinition Height = \"Auto\"   />   <!-- keeps its comment -->\n"
            + "\t</Grid.RowDefinitions>\n"
            + "\t<TextBlock   Text='Hello'\n"
            + "\t             Grid.Row='0'   />\n"
            + "\t<Button\n"
            + "\t\tContent=\"Go\"\n"
            + "\t\tGrid.Row=\"1\" />\t\n"
            + "</Grid>", plan.Text);
    }

    [Fact]
    public void ACrlfFileKeepsCrlfInEveryLineItWrites()
    {
        var text = View.ReplaceLineEndings("\r\n");
        var grid = Read(text);

        var plan = Plan(text, grid, [.. Lines(grid, GridEditorAxis.Rows), new(null, GridEditorSize.Pixels(48))], [new(null, GridEditorSize.Auto), .. Lines(grid, GridEditorAxis.Columns)]);

        Assert.DoesNotContain("\n", plan.Text.Replace("\r\n", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("<RowDefinition Height=\"32\" />\r\n            <RowDefinition Height=\"48\" />\r\n        </Grid.RowDefinitions>", plan.Text);
        Assert.Contains("<Grid.ColumnDefinitions>\r\n            <ColumnDefinition Width=\"Auto\" />\r\n            <ColumnDefinition Width=\"200\" />", plan.Text);
        Assert.Equal(Plan(View, Read(View), [.. Lines(Read(View), GridEditorAxis.Rows), new(null, GridEditorSize.Pixels(48))],
            [new(null, GridEditorSize.Auto), .. Lines(Read(View), GridEditorAxis.Columns)]).Text.ReplaceLineEndings("\r\n"), plan.Text);
    }

    [Fact]
    public void TheShortAttributeFormStaysShortUntilARowNeedsMore()
    {
        var text = "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" RowDefinitions=\"Auto,*,2*\" ColumnDefinitions=\"200, *\">\n"
            + "    <TextBlock Grid.Row=\"2\" Grid.Column=\"1\" />\n"
            + "</Grid>\n";
        var grid = Read(text);

        var shortForm = Plan(text, grid, [Kept(grid, GridEditorAxis.Rows, 0), new(null, GridEditorSize.Pixels(30)), Kept(grid, GridEditorAxis.Rows, 1), Kept(grid, GridEditorAxis.Rows, 2)],
            [Kept(grid, GridEditorAxis.Columns, 1), Kept(grid, GridEditorAxis.Columns, 0)]);

        Assert.Equal("<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" RowDefinitions=\"Auto,30,*,2*\" ColumnDefinitions=\"*, 200\">\n"
            + "    <TextBlock Grid.Row=\"3\" Grid.Column=\"0\" />\n"
            + "</Grid>\n", shortForm.Text);
        Assert.Contains(new GridEditorDiffLine(GridEditorAxis.Rows, true, "RowDefinitions=\"Auto,30,*,2*\""), shortForm.Diff);

        var elements = Plan(text, grid, [Kept(grid, GridEditorAxis.Rows, 0), Kept(grid, GridEditorAxis.Rows, 1) with { Min = "20" }, Kept(grid, GridEditorAxis.Rows, 2)]);

        Assert.Equal("<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" ColumnDefinitions=\"200, *\">\n"
            + "    <Grid.RowDefinitions>\n"
            + "        <RowDefinition Height=\"Auto\" />\n"
            + "        <RowDefinition MinHeight=\"20\" />\n"
            + "        <RowDefinition Height=\"2*\" />\n"
            + "    </Grid.RowDefinitions>\n"
            + "    <TextBlock Grid.Row=\"2\" Grid.Column=\"1\" />\n"
            + "</Grid>\n", elements.Text);
        Assert.Contains("short form", Assert.Single(elements.Notes));
    }

    [Fact]
    public void AGridWithoutDefinitionsGetsThemInTheFormItsOtherDefinitionsUse()
    {
        var text = "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" RowDefinitions=\"Auto,*\">\n"
            + "    <TextBlock Text=\"A\" />\n"
            + "</Grid>\n";
        var grid = Read(text);

        var plan = Plan(text, grid, columns: [new(null, GridEditorSize.Pixels(100)), Kept(grid, GridEditorAxis.Columns, 0)]);

        Assert.Equal("<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" RowDefinitions=\"Auto,*\" ColumnDefinitions=\"100,*\">\n"
            + "    <TextBlock Text=\"A\" Grid.Column=\"1\" />\n"
            + "</Grid>\n", plan.Text);

        var empty = "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" />\n";
        var bare = Read(empty);
        Assert.Equal("<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">\n"
            + "    <Grid.RowDefinitions>\n"
            + "        <RowDefinition Height=\"Auto\" />\n"
            + "        <RowDefinition />\n"
            + "    </Grid.RowDefinitions>\n"
            + "</Grid>\n", Plan(empty, bare, [new(null, GridEditorSize.Auto), Kept(bare, GridEditorAxis.Rows, 0)]).Text);
    }

    [Fact]
    public void DefinitionsWrittenOnOneLineStayOnOneLine()
    {
        var text = "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">\n"
            + "  <Grid.RowDefinitions><RowDefinition/><RowDefinition/></Grid.RowDefinitions>\n"
            + "  <Button Grid.Row=\"1\"/>\n"
            + "</Grid>\n";
        var grid = Read(text);

        var plan = Plan(text, grid, [Kept(grid, GridEditorAxis.Rows, 0), new(null, GridEditorSize.Auto), Kept(grid, GridEditorAxis.Rows, 1)]);

        Assert.Equal("<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">\n"
            + "  <Grid.RowDefinitions><RowDefinition/><RowDefinition Height=\"Auto\"/><RowDefinition/></Grid.RowDefinitions>\n"
            + "  <Button Grid.Row=\"2\"/>\n"
            + "</Grid>\n", plan.Text);
    }

    [Fact]
    public void AGridChangedSinceItWasReadIsRefusedAndBadValuesAreRefusedWithAReason()
    {
        var grid = Read(View);
        List<GridEditorLine> rows = [.. Lines(grid, GridEditorAxis.Rows), new(null, GridEditorSize.Auto)];

        var changed = View.Replace("<Border Grid.Row=\"2\"", "<Border Grid.Row=\"3\"", StringComparison.Ordinal);
        var stale = GridEditorPlanner.Plan(changed, grid, new(rows, Lines(grid, GridEditorAxis.Columns)));
        Assert.True(stale.IsStale);
        Assert.Equal(GridEditorPlanner.StaleMessage, stale.Error);
        Assert.Empty(stale.Edits);

        var moved = "<!-- A comment above moves the Grid. -->\n" + View;
        Assert.True(GridEditorPlanner.Plan(moved, grid, new(rows, Lines(grid, GridEditorAxis.Columns))).IsStale);

        // Text after the Grid is not the Grid's: the plan still holds.
        Assert.Null(GridEditorPlanner.Plan(View + "<!-- after -->", grid, new(rows, Lines(grid, GridEditorAxis.Columns))).Error);

        Assert.Contains("at least one row", GridEditorPlanner.Plan(View, grid, new([], Lines(grid, GridEditorAxis.Columns))).Error);
        Assert.Contains("Row 4", GridEditorPlanner.Plan(View, grid, new([.. Lines(grid, GridEditorAxis.Rows), new(null, GridEditorSize.Stars(0))], Lines(grid, GridEditorAxis.Columns))).Error);
        Assert.Contains("minimum", GridEditorPlanner.Plan(View, grid, new([.. Lines(grid, GridEditorAxis.Rows), new(null, GridEditorSize.Auto, Min: "tall")], Lines(grid, GridEditorAxis.Columns))).Error);
        Assert.Contains("smaller than the minimum", GridEditorPlanner.Plan(View, grid, new([.. Lines(grid, GridEditorAxis.Rows), new(null, GridEditorSize.Auto, "50", "10")], Lines(grid, GridEditorAxis.Columns))).Error);
        Assert.Contains("shared size group", GridEditorPlanner.Plan(View, grid, new([.. Lines(grid, GridEditorAxis.Rows), new(null, GridEditorSize.Auto, SharedSizeGroup: "2 Wide")], Lines(grid, GridEditorAxis.Columns))).Error);
        Assert.Contains("no longer match", GridEditorPlanner.Plan(View, grid, new([Kept(grid, GridEditorAxis.Rows, 0), Kept(grid, GridEditorAxis.Rows, 0)], Lines(grid, GridEditorAxis.Columns))).Error);
    }
}
