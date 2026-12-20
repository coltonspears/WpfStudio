using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Xml.Linq;
using WpfStudio.Core.Tests.LiveDataFixtures;
using WpfStudio.Core.Wpf;
using WpfStudio.Core.Wpf.PreviewData;
using WpfStudio.Inspection.DataCapture;
using WpfStudio.Inspection.Protocol;
using WpfStudio.PreviewData;

namespace WpfStudio.Core.Tests
{
    /// <summary>
    /// Capturing a running view model as preview data: the walker that reads it in the inspected application, the writer that
    /// turns it into a d:DesignData file, and the reader the preview host uses for a file that cannot be built from XAML.
    /// </summary>
    public sealed class LiveDataCaptureTests
    {
        private const string ProjectAssembly = "WpfStudio.Core.Tests";

        private static LiveDataValue Walk(object? root, int depth = 4, int items = 20, LiveDataGraphWalker? walker = null) =>
            (walker ?? new LiveDataGraphWalker(new LiveDataWalkerOptions { MaximumDepth = depth, MaximumItems = items })).Walk(root);

        private static LiveDataValue Member(LiveDataValue value, string name) => value.Members!.Single(member => member.Name == name).Value;

        [Fact]
        public void WalkerReadsNestedObjectsToTheDepthLimit()
        {
            var chain = new Node { Name = "0", Next = new Node { Name = "1", Next = new Node { Name = "2", Next = new Node { Name = "3", Next = new Node { Name = "4", Next = new Node { Name = "5" } } } } } };
            var walker = new LiveDataGraphWalker(new LiveDataWalkerOptions { MaximumDepth = 4 });
            var root = walker.Walk(chain);
            var level = root;
            for (int depth = 1; depth <= 4; depth++)
            {
                level = Member(level, nameof(Node.Next));
                Assert.Equal(LiveDataKinds.Object, level.Kind);
                Assert.Equal(depth.ToString(CultureInfo.InvariantCulture), Member(level, nameof(Node.Name)).Text);
            }
            var cut = Member(level, nameof(Node.Next));
            Assert.Equal(LiveDataKinds.Omitted, cut.Kind);
            Assert.Contains("deeper than 4", cut.Note, StringComparison.Ordinal);
            Assert.True(walker.Truncated);
        }

        [Fact]
        public void WalkerRecordsTheRealCountOfAListPastTheItemLimit()
        {
            var model = new SimpleViewModel();
            for (int index = 0; index < 25; index++) model.Items.Add(new Order { Id = index });
            var walker = new LiveDataGraphWalker(new LiveDataWalkerOptions { MaximumItems = 20 });
            var items = Member(walker.Walk(model), nameof(SimpleViewModel.Items));
            Assert.Equal(LiveDataKinds.List, items.Kind);
            Assert.Equal(25, items.Count);
            Assert.Equal(20, items.Items!.Count);
            Assert.True(items.CanAdd);
            Assert.Equal("19", Member(items.Items[19], nameof(Order.Id)).Text);
            Assert.True(walker.Truncated);
        }

        [Fact]
        public void WalkerCutsCyclesAndKeepsSharedObjects()
        {
            var customer = new Customer { Name = "Ada" };
            var order = new Order { Id = 7, Customer = customer };
            customer.Orders.Add(order);
            var root = Walk(order);
            var captured = Member(root, nameof(Order.Customer));
            Assert.Equal("Ada", Member(captured, nameof(Customer.Name)).Text);
            var back = Member(captured, nameof(Customer.Orders)).Items!.Single();
            Assert.Equal(LiveDataKinds.Omitted, back.Kind);
            Assert.Contains("refers back", back.Note, StringComparison.Ordinal);

            // The same object in two places that do not contain each other is not a cycle.
            var shared = new Customer { Name = "Grace" };
            var pair = new Pair { First = shared, Second = shared };
            var both = Walk(pair);
            Assert.Equal("Grace", Member(Member(both, nameof(Pair.First)), nameof(Customer.Name)).Text);
            Assert.Equal("Grace", Member(Member(both, nameof(Pair.Second)), nameof(Customer.Name)).Text);
        }

        [Fact]
        public void WalkerWritesValuesAsInvariantTextWhateverTheCulture()
        {
            var previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                var model = new OrdersViewModel(new object()) { Title = "Orders", Ratio = 1.5, Total = 1234.56m, Status = OrderStatus.Shipped, Flags = Access.Read | Access.Write,
                    Created = new DateTime(2026, 12, 17, 9, 30, 0, DateTimeKind.Utc), Wait = TimeSpan.FromMinutes(90), Note = null };
                var root = Walk(model);
                Assert.Equal("1.5", Member(root, nameof(OrdersViewModel.Ratio)).Text);
                Assert.Equal("1234.56", Member(root, nameof(OrdersViewModel.Total)).Text);
                Assert.Equal("Shipped", Member(root, nameof(OrdersViewModel.Status)).Text);
                Assert.True(Member(root, nameof(OrdersViewModel.Status)).IsEnum);
                Assert.Equal("Read, Write", Member(root, nameof(OrdersViewModel.Flags)).Text);
                Assert.Equal("2026-12-17T09:30:00.0000000Z", Member(root, nameof(OrdersViewModel.Created)).Text);
                Assert.Equal("01:30:00", Member(root, nameof(OrdersViewModel.Wait)).Text);
                Assert.Equal(LiveDataKinds.Null, Member(root, nameof(OrdersViewModel.Note)).Kind);
            }
            finally
            {
                CultureInfo.CurrentCulture = previous;
            }
        }

        [Fact]
        public void WalkerLeavesSecretsEmptyWithoutReadingThem()
        {
            var model = new OrdersViewModel(new object());
            var walker = new LiveDataGraphWalker(new LiveDataWalkerOptions());
            var root = walker.Walk(model);
            // Both getters throw if called: the values come from the names alone.
            var password = model.GetType().GetProperty(nameof(OrdersViewModel.Password))!;
            Assert.Throws<System.Reflection.TargetInvocationException>(() => password.GetValue(model));
            Assert.Equal("", Member(root, nameof(OrdersViewModel.Password)).Text);
            Assert.True(root.Members!.Single(member => member.Name == nameof(OrdersViewModel.Password)).Redacted);
            Assert.Equal(LiveDataKinds.Omitted, Member(root, nameof(OrdersViewModel.ApiKeyBytes)).Kind);
            Assert.Equal(["ApiKeyBytes", "ConnectionString", "Password"], walker.Redacted.Order(StringComparer.Ordinal));
            Assert.True(LiveDataGraphWalker.LooksSecret("refreshToken"));
            Assert.True(LiveDataGraphWalker.LooksSecret("API_KEY"));
            Assert.False(LiveDataGraphWalker.LooksSecret("Title"));
        }

        [Fact]
        public void WalkerRecordsGettersThatThrowAndNeverRunsCommandsOrQueries()
        {
            var model = new OrdersViewModel(new object());
            var root = Walk(model);
            Assert.Equal("(threw) InvalidOperationException", Member(root, nameof(OrdersViewModel.Broken)).Note);
            Assert.Contains("commands", Member(root, nameof(OrdersViewModel.SaveCommand)).Note, StringComparison.Ordinal);
            Assert.Equal(0, model.CommandReads);
            Assert.Contains("computed when enumerated", Member(root, nameof(OrdersViewModel.Lazy)).Note, StringComparison.Ordinal);
            Assert.Equal(0, model.LazyRuns);
            Assert.Contains("dictionaries", Member(root, nameof(OrdersViewModel.Lookup)).Note, StringComparison.Ordinal);
            Assert.Contains("tasks", Member(root, nameof(OrdersViewModel.Loading)).Note, StringComparison.Ordinal);
            Assert.Contains("framework object", Member(root, nameof(OrdersViewModel.Culture)).Note, StringComparison.Ordinal);
        }

        [Fact]
        public void WalkerCutsLongTextAndStopsAtItsTimeBudget()
        {
            var model = new OrdersViewModel(new object()) { Title = new string('a', 5000) };
            Assert.Equal(LiveDataCaptureRequest.MaximumTextLength, Member(Walk(model), nameof(OrdersViewModel.Title)).Text!.Length);

            var walker = new LiveDataGraphWalker(new LiveDataWalkerOptions { TimeBudget = TimeSpan.Zero });
            var cut = walker.Walk(new SimpleViewModel());
            Assert.True(walker.Truncated);
            Assert.All(cut.Members!, member => Assert.Contains("ran out of time", member.Value.Note, StringComparison.Ordinal));
        }

        [Fact]
        public void WriterWritesPlainDesignDataWhenEveryObjectCanBeBuiltFromXaml()
        {
            var model = new SimpleViewModel { Title = "Inbox", Count = 2, Owner = new Customer { Name = "Ada" } };
            model.Items.Add(new Order { Id = 1, Total = 9.5m, Note = "{first}" });
            model.Items.Add(new Order { Id = 2 });
            model.Tags.Add("red");
            model.Tags.Add(" two  spaces ");
            var result = LiveDataSnapshotWriter.Write(new(Walk(model), ProjectAssembly, new HashSet<string>()));
            Assert.True(result.Success, result.Error);
            Assert.True(result.Creatable, string.Join(" ", result.Notes));
            Assert.DoesNotContain("IsDesignTimeCreatable", result.Text, StringComparison.Ordinal);
            string expected = string.Join("\r\n",
                "<!-- " + LiveDataSnapshotWriter.Header(true).Trim() + " -->",
                "<liveDataFixtures:SimpleViewModel xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\" xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" xmlns:liveDataFixtures=\"clr-namespace:WpfStudio.Core.Tests.LiveDataFixtures\" xmlns:sys=\"clr-namespace:System;assembly=mscorlib\" mc:Ignorable=\"d\" Count=\"2\" Title=\"Inbox\">",
                "    <liveDataFixtures:SimpleViewModel.Items>",
                "        <liveDataFixtures:Order Customer=\"{x:Null}\" Id=\"1\" Note=\"{}{first}\" Total=\"9.5\" />",
                "        <liveDataFixtures:Order Customer=\"{x:Null}\" Id=\"2\" Note=\"{x:Null}\" Total=\"0\" />",
                "    </liveDataFixtures:SimpleViewModel.Items>",
                "    <liveDataFixtures:SimpleViewModel.Owner>",
                "        <liveDataFixtures:Customer Name=\"Ada\">",
                "            <liveDataFixtures:Customer.Orders />",
                "        </liveDataFixtures:Customer>",
                "    </liveDataFixtures:SimpleViewModel.Owner>",
                "    <liveDataFixtures:SimpleViewModel.Tags>",
                "        <sys:String>red</sys:String>",
                "        <sys:String xml:space=\"preserve\"> two  spaces </sys:String>",
                "    </liveDataFixtures:SimpleViewModel.Tags>",
                "</liveDataFixtures:SimpleViewModel>",
                "");
            Assert.Equal(expected, result.Text);
            // The same data gives the same text.
            Assert.Equal(result.Text, LiveDataSnapshotWriter.Write(new(Walk(model), ProjectAssembly, new HashSet<string>())).Text);
        }

        [Fact]
        public void WriterMarksAViewModelWithoutAParameterlessConstructorToBeReadWithoutConstructors()
        {
            var model = new OrdersViewModel(new object()) { Title = "Orders" };
            var result = LiveDataSnapshotWriter.Write(new(Walk(model), ProjectAssembly, new HashSet<string>()));
            Assert.True(result.Success, result.Error);
            Assert.False(result.Creatable);
            Assert.Contains("d:IsDesignTimeCreatable=\"False\"", result.Text, StringComparison.Ordinal);
            Assert.Contains("OrdersViewModel has no public parameterless constructor, or is not a public type.", result.Notes);
            Assert.Contains("OrdersViewModel.Count has no public setter.", result.Notes);
            // A secret is written empty; what was never read is not written at all.
            Assert.Contains("Password=\"\"", result.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("SaveCommand", result.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("Broken", result.Text, StringComparison.Ordinal);
        }

        [Fact]
        public void WriterLeavesOutUntickedBranchesAndSaysWhatAListHeld()
        {
            var model = new SimpleViewModel { Owner = new Customer { Name = "Ada" } };
            for (int index = 0; index < 25; index++) model.Items.Add(new Order { Id = index });
            var result = LiveDataSnapshotWriter.Write(new(Walk(model), ProjectAssembly, new HashSet<string>(["Owner", "Items[1]"])));
            Assert.DoesNotContain("Ada", result.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("Id=\"1\"", result.Text, StringComparison.Ordinal);
            Assert.Contains("Id=\"0\"", result.Text, StringComparison.Ordinal);
            Assert.Contains("Id=\"19\"", result.Text, StringComparison.Ordinal);
            Assert.Contains("SimpleViewModel.Items holds 25 items; the first 20 were captured.", result.Notes);
        }

        [Fact]
        public void WriterRefusesDataThatCannotBeAViewsDesignData()
        {
            Assert.Contains("null", LiveDataSnapshotWriter.Write(new(LiveDataValue.NullValue, null, new HashSet<string>())).Error, StringComparison.Ordinal);
            Assert.Contains("list", LiveDataSnapshotWriter.Write(new(Walk(new List<int> { 1 }), null, new HashSet<string>())).Error, StringComparison.Ordinal);
            Assert.Contains("nested or generic", LiveDataSnapshotWriter.Write(new(Walk(new Holder.Inner()), null, new HashSet<string>())).Error, StringComparison.Ordinal);
        }

        [Fact]
        public void CapturedDataRoundTripsThroughTheConstructorFreeReader()
        {
            var customer = new Customer { Name = "Ada" };
            var model = new OrdersViewModel(new object())
            {
                Title = "Orders · \"current\"\nsecond line", Ratio = 0.25, Total = 10.01m, Status = OrderStatus.Shipped, Flags = Access.Read | Access.Write,
                Created = new DateTime(2026, 12, 17, 9, 30, 0, DateTimeKind.Utc), Wait = TimeSpan.FromSeconds(5), Customer = customer
            };
            model.Orders.Add(new Order { Id = 1, Customer = customer, Total = 3m });
            model.Orders.Add(new Order { Id = 2, Note = "gift" });
            model.Numbers = [1, 2, 3];
            model.SetCount(42);
            var previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                var result = LiveDataSnapshotWriter.Write(new(Walk(model), ProjectAssembly, new HashSet<string>()));
                Assert.True(result.Success, result.Error);
                var root = XDocument.Parse(result.Text!).Root!;
                Assert.True(DesignDataObjectReader.IsConstructorFree(root));
                var problems = new List<string>();
                var read = Assert.IsType<OrdersViewModel>(DesignDataObjectReader.Read(root, Resolve, problems));
                Assert.False(read.WasConstructed());
                Assert.Equal(model.Title, read.Title);
                Assert.Equal(0.25, read.Ratio);
                Assert.Equal(10.01m, read.Total);
                Assert.Equal(OrderStatus.Shipped, read.Status);
                Assert.Equal(Access.Read | Access.Write, read.Flags);
                Assert.Equal(model.Created, read.Created);
                Assert.Equal(DateTimeKind.Utc, read.Created.Kind);
                Assert.Equal(TimeSpan.FromSeconds(5), read.Wait);
                Assert.Equal(42, read.Count);
                Assert.Equal("", read.StoredSecret());
                Assert.Equal("Ada", read.Customer!.Name);
                Assert.Equal([1, 2], read.Orders.Select(order => order.Id));
                Assert.Equal(3m, read.Orders[0].Total);
                Assert.Equal("Ada", read.Orders[0].Customer!.Name);
                Assert.Equal("gift", read.Orders[1].Note);
                Assert.Equal([1, 2, 3], read.Numbers);
                // Computed members have nothing to hold a value; they derive from the rest.
                Assert.Contains(problems, problem => problem.Contains("Summary", StringComparison.Ordinal));
                Assert.Equal("Orders · \"current\"\nsecond line (2)", read.Summary);
            }
            finally
            {
                CultureInfo.CurrentCulture = previous;
            }
        }

        [Fact]
        public void ReaderCreatesListsForInterfacePropertiesAndReportsWhatItCannotSet()
        {
            const string Text = """
                <f:Catalog xmlns:f="clr-namespace:WpfStudio.Core.Tests.LiveDataFixtures" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                           xmlns:d="http://schemas.microsoft.com/expression/blend/2008" xmlns:sys="clr-namespace:System;assembly=mscorlib" d:IsDesignTimeCreatable="False" Missing="1" Size="big">
                  <f:Catalog.Names><sys:String>a</sys:String><x:Null /><sys:String>b</sys:String></f:Catalog.Names>
                  <f:Catalog.Orders><f:Order Id="5" /><f:Customer Name="wrong" /></f:Catalog.Orders>
                  <f:Catalog.Fixed><sys:Int32>4</sys:Int32></f:Catalog.Fixed>
                </f:Catalog>
                """;
            var problems = new List<string>();
            var catalog = Assert.IsType<Catalog>(DesignDataObjectReader.Read(XDocument.Parse(Text).Root!, Resolve, problems));
            Assert.Equal(["a", null, "b"], catalog.Names);
            Assert.Equal(5, Assert.Single(catalog.Orders).Id);
            Assert.Equal([4], catalog.Fixed);
            Assert.Contains(problems, problem => problem.Contains("no public property 'Missing'", StringComparison.Ordinal));
            Assert.Contains(problems, problem => problem.Contains("'big' is not a Int32", StringComparison.Ordinal));
            Assert.Contains(problems, problem => problem.Contains("wrong type", StringComparison.Ordinal));
            Assert.False(DesignDataObjectReader.IsConstructorFree(XElement.Parse("<a />")));
        }

        [Fact]
        public void ViewDeclaresTheCapturedFileAsItsDesignTimeDataContext()
        {
            const string View = "<UserControl x:Class=\"Shop.OrdersView\"\n    xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n  <Grid />\n</UserControl>";
            var edit = XamlDesignDataEditService.CreateFileEdit(new("/p/OrdersView.xaml", View, 3, "DesignData/OrdersViewModel.xaml"));
            Assert.True(edit.Success, edit.Error);
            string after = WpfStudio.Core.Documents.WorkspaceEditTransaction.ApplyTextEdits(View, edit.Edit!.Edits);
            Assert.Contains("\n    xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\"", after, StringComparison.Ordinal);
            Assert.Contains("\n    mc:Ignorable=\"d\"", after, StringComparison.Ordinal);
            Assert.Contains("\n    d:DataContext=\"{d:DesignData Source=DesignData/OrdersViewModel.xaml}\"", after, StringComparison.Ordinal);
            Assert.Equal("DesignData/OrdersViewModel.xaml", XamlDesignDataEditService.DesignDataSource(after));

            // Capturing again into the same file needs no edit; another declaration is replaced.
            Assert.Empty(XamlDesignDataEditService.CreateFileEdit(new("/p/OrdersView.xaml", after, 4, "DesignData/OrdersViewModel.xaml")).Edit!.Edits);
            const string Declared = "<UserControl xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\" xmlns:vm=\"clr-namespace:Shop\" d:DataContext=\"{d:DesignInstance Type=vm:OrdersViewModel}\" />";
            var replace = XamlDesignDataEditService.CreateFileEdit(new("/p/V.xaml", Declared, 1, "My Data/Orders.xaml"));
            Assert.Equal("<UserControl xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\" xmlns:vm=\"clr-namespace:Shop\" d:DataContext=\"{d:DesignData Source='My Data/Orders.xaml'}\" />",
                WpfStudio.Core.Documents.WorkspaceEditTransaction.ApplyTextEdits(Declared, replace.Edit!.Edits));
            Assert.False(XamlDesignDataEditService.CreateFileEdit(new("/p/D.xaml", "<ResourceDictionary />", 1, "a.xaml")).Success);
        }

        [Fact]
        public void DeclarationInASingleQuotedViewStaysValidXml()
        {
            // The view's last attribute is single-quoted, so the added attributes are too; a path with a space is quoted inside them.
            const string View = "<UserControl xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' x:Class='Shop.OrdersView' />";
            var added = XamlDesignDataEditService.CreateFileEdit(new("/p/OrdersView.xaml", View, 1, "My Data/Orders.xaml"));
            Assert.True(added.Success, added.Error);
            string after = WpfStudio.Core.Documents.WorkspaceEditTransaction.ApplyTextEdits(View, added.Edit!.Edits);
            XNamespace design = "http://schemas.microsoft.com/expression/blend/2008";
            Assert.Equal("{d:DesignData Source='My Data/Orders.xaml'}", XDocument.Parse(after).Root!.Attribute(design + "DataContext")!.Value);
            Assert.Equal("My Data/Orders.xaml", XamlDesignDataEditService.DesignDataSource(after));

            // Replacing a single-quoted declaration keeps its quotes and stays valid too, and capturing again into it needs no edit.
            const string Declared = "<UserControl xmlns:d='http://schemas.microsoft.com/expression/blend/2008' xmlns:vm='clr-namespace:Shop' d:DataContext='{d:DesignInstance Type=vm:OrdersViewModel}' />";
            var replace = XamlDesignDataEditService.CreateFileEdit(new("/p/V.xaml", Declared, 1, "My Data/Orders.xaml"));
            string replaced = WpfStudio.Core.Documents.WorkspaceEditTransaction.ApplyTextEdits(Declared, replace.Edit!.Edits);
            Assert.Equal("{d:DesignData Source='My Data/Orders.xaml'}", XDocument.Parse(replaced).Root!.Attribute(design + "DataContext")!.Value);
            Assert.Equal("My Data/Orders.xaml", XamlDesignDataEditService.DesignDataSource(replaced));
            Assert.Empty(XamlDesignDataEditService.CreateFileEdit(new("/p/V.xaml", replaced, 2, "My Data/Orders.xaml")).Edit!.Edits);
        }

        [Fact]
        public void ValuesOfLooselyDeclaredPropertiesKeepTheirRuntimeType()
        {
            var model = new LooseValues { Value = 42, Flag = true, Rank = 3.5, Kind = OrderStatus.Shipped, Boxed = 7L, Label = "text", Maybe = 5 };
            foreach (bool creatable in new[] { true, false })
            {
                var walked = Walk(model);
                if (!creatable) walked = walked with { CanConstruct = false };
                var result = LiveDataSnapshotWriter.Write(new(walked, ProjectAssembly, new HashSet<string>()));
                Assert.True(result.Success, result.Error);
                Assert.Equal(creatable, result.Creatable);
                var root = XDocument.Parse(result.Text!).Root!;
                // A property whose declared type turns text back into the value stays an attribute.
                Assert.Equal("5", root.Attribute("Maybe")?.Value);
                Assert.Equal("text", root.Attribute("Label")?.Value);
                var problems = new List<string>();
                var read = creatable ? ReadCreatable(root) : Assert.IsType<LooseValues>(DesignDataObjectReader.Read(root, Resolve, problems));
                Assert.Equal(42, Assert.IsType<int>(read.Value));
                Assert.True(Assert.IsType<bool>(read.Flag));
                Assert.Equal(3.5, Assert.IsType<double>(read.Rank));
                Assert.Equal(OrderStatus.Shipped, Assert.IsType<OrderStatus>(read.Kind));
                Assert.Equal(7L, Assert.IsType<long>(read.Boxed));
                Assert.Equal("text", read.Label);
                Assert.Equal(5, read.Maybe);
            }
        }

        /// <summary>Reads a plain file the way the constructor-free reader would, after constructing the root, to check its values' types.</summary>
        private static LooseValues ReadCreatable(XElement root)
        {
            var copy = new XElement(root);
            copy.SetAttributeValue(XName.Get("IsDesignTimeCreatable", "http://schemas.microsoft.com/expression/blend/2008"), "False");
            return Assert.IsType<LooseValues>(DesignDataObjectReader.Read(copy, Resolve, new List<string>()));
        }

        [Fact]
        public void ProjectListsTheCapturedFileAsDesignDataOnce()
        {
            string directory = Path.Combine(Path.GetTempPath(), "capture-" + Guid.NewGuid().ToString("N"));
            string project = Path.Combine(directory, "Shop.csproj"), file = Path.Combine(directory, "Views", "DesignData", "OrdersViewModel.xaml");
            const string Text = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <UseWPF>true</UseWPF>\n  </PropertyGroup>\n</Project>\n";
            var change = new ProjectFileEditor(project, Text).ListDesignData(file, creatable: false);
            Assert.NotNull(change);
            string expectedPath = Path.Combine("Views", "DesignData", "OrdersViewModel.xaml").Replace('/', '\\');
            Assert.Contains($"<Page Remove=\"{expectedPath}\" />", change!.After, StringComparison.Ordinal);
            Assert.Contains($"<DesignData Include=\"{expectedPath}\" />", change.After, StringComparison.Ordinal);
            Assert.Null(new ProjectFileEditor(project, change.After).ListDesignData(file, creatable: false));
            var creatable = new ProjectFileEditor(project, change.After).ListDesignData(file, creatable: true)!;
            Assert.Contains($"<DesignDataWithDesignTimeCreatableTypes Include=\"{expectedPath}\" />", creatable.After, StringComparison.Ordinal);
            Assert.DoesNotContain("<DesignData Include", creatable.After, StringComparison.Ordinal);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(creatable.After, "Page Remove"));
        }

        [Fact]
        public void CapturedFileGoesBesideTheViewAndIsNamedFromIt()
        {
            string project = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "shop"));
            string view = Path.Combine(project, "Views", "OrdersView.xaml");
            string fresh = LiveDataFileLocation.DefaultPath(view, project, null, "Shop.ViewModels.OrdersViewModel");
            Assert.Equal(Path.Combine(project, "Views", "DesignData", "OrdersViewModel.xaml"), fresh);
            Assert.Equal("DesignData/OrdersViewModel.xaml", LiveDataFileLocation.Source(view, project, fresh));
            Assert.Equal("Views/DesignData/OrdersViewModel.xaml", LiveDataFileLocation.ProjectRelative(project, fresh));

            // A view that already reads a file in the project keeps writing that file; one outside the project is not followed.
            Assert.Equal(Path.Combine(project, "Data", "Orders.xaml"), LiveDataFileLocation.DefaultPath(view, project, "/Data/Orders.xaml", "Shop.OrdersViewModel"));
            Assert.Equal(Path.Combine(project, "Views", "Sample.xaml"), LiveDataFileLocation.DefaultPath(view, project, "Sample.xaml", null));
            Assert.Equal(fresh, LiveDataFileLocation.DefaultPath(view, project, "../../elsewhere.xaml", "Shop.ViewModels.OrdersViewModel"));
            Assert.Equal("/Data/Orders.xaml", LiveDataFileLocation.Source(view, project, Path.Combine(project, "Data", "Orders.xaml")));

            Assert.Equal(Path.Combine(project, "Data", "A.xaml"), LiveDataFileLocation.FromProjectRelative(project, view, "Data\\A.xaml").Path);
            Assert.NotNull(LiveDataFileLocation.FromProjectRelative(project, view, "../A.xaml").Error);
            Assert.NotNull(LiveDataFileLocation.FromProjectRelative(project, view, "A.json").Error);
            Assert.NotNull(LiveDataFileLocation.FromProjectRelative(project, view, "Views/OrdersView.xaml").Error);
            Assert.NotNull(LiveDataFileLocation.FromProjectRelative(project, view, "my, data.xaml").Error);
        }

        /// <summary>Resolves element names as the preview host does for a project: a mapping without an assembly is this assembly, mscorlib is the runtime.</summary>
        private static Type? Resolve(XName name)
        {
            const string Prefix = "clr-namespace:";
            if (!name.NamespaceName.StartsWith(Prefix, StringComparison.Ordinal)) return null;
            string[] parts = name.NamespaceName[Prefix.Length..].Split(';');
            string? assembly = parts.FirstOrDefault(part => part.StartsWith("assembly=", StringComparison.Ordinal))?["assembly=".Length..];
            var owner = assembly is null ? typeof(LiveDataCaptureTests).Assembly : assembly == "mscorlib" ? typeof(object).Assembly : null;
            return owner?.GetType(parts[0] + "." + name.LocalName);
        }
    }
}

namespace WpfStudio.Core.Tests.LiveDataFixtures
{
    public enum OrderStatus { Open, Shipped }
    [Flags]
    public enum Access { None = 0, Read = 1, Write = 2 }

    public sealed class Node
    {
        public string? Name { get; set; }
        public Node? Next { get; set; }
    }

    public sealed class Customer
    {
        public string? Name { get; set; }
        public List<Order> Orders { get; } = [];
    }

    public sealed class Order
    {
        public int Id { get; set; }
        public decimal Total { get; set; }
        public string? Note { get; set; }
        public Customer? Customer { get; set; }
    }

    public sealed class Pair
    {
        public Customer? First { get; set; }
        public Customer? Second { get; set; }
    }

    public sealed class Holder
    {
        public sealed class Inner
        {
            public int Value { get; set; }
        }
    }

    /// <summary>A view model XAML can build: a parameterless constructor, setters, and lists it creates itself.</summary>
    public sealed class SimpleViewModel
    {
        public string? Title { get; set; }
        public int Count { get; set; }
        public Customer? Owner { get; set; }
        public ObservableCollection<Order> Items { get; } = [];
        public List<string> Tags { get; } = [];
    }

    /// <summary>A view model XAML cannot build: its constructor takes a service, and some properties have no public setter.</summary>
    public sealed class OrdersViewModel(object service)
    {
        private readonly object _service = service;
        private string _password = "hunter2";
        private readonly bool _constructed = true;
        public bool WasConstructed() => _constructed;
        public string? Title { get; set; }
        public double Ratio { get; set; }
        public decimal Total { get; set; }
        public OrderStatus Status { get; set; }
        public Access Flags { get; set; }
        public DateTime Created { get; set; }
        public TimeSpan Wait { get; set; }
        public string? Note { get; set; }
        public int Count { get; private set; }
        public Customer? Customer { get; set; }
        public ObservableCollection<Order> Orders { get; } = [];
        public IReadOnlyList<int>? Numbers { get; set; }
        public string Summary => Title + " (" + Orders.Count.ToString(CultureInfo.InvariantCulture) + ")";

        public string Password
        {
            get => throw new InvalidOperationException("The password must not be read.");
            set => _password = value;
        }

        public string StoredSecret() => _password;
        public string ConnectionString => throw new InvalidOperationException("Must not be read.");
        public byte[] ApiKeyBytes => throw new InvalidOperationException("Must not be read.");
        public int CommandReads { get; private set; }

        public ICommand SaveCommand
        {
            get
            {
                CommandReads++;
                return null!;
            }
        }

        public int LazyRuns { get; private set; }

        public IEnumerable<int> Lazy
        {
            get
            {
                foreach (int value in new[] { 1, 2 })
                {
                    LazyRuns++;
                    yield return value;
                }
            }
        }

        public Dictionary<string, int> Lookup { get; } = new() { ["a"] = 1 };
        public Task Loading { get; } = Task.CompletedTask;
        public CultureInfo Culture { get; } = CultureInfo.InvariantCulture;
        public string Broken => throw new InvalidOperationException("Not loaded.");
        public object Service => _service;
        public void SetCount(int count) => Count = count;
    }

    /// <summary>Properties whose declared type does not say what they hold.</summary>
    public sealed class LooseValues
    {
        public object? Value { get; set; }
        public object? Flag { get; set; }
        public IComparable? Rank { get; set; }
        public Enum? Kind { get; set; }
        public ValueType? Boxed { get; set; }
        public string? Label { get; set; }
        public int? Maybe { get; set; }
    }

    public sealed class Catalog
    {
        public IList<string?> Names { get; set; } = null!;
        public IEnumerable<Order> Orders { get; set; } = null!;
        public int[] Fixed { get; set; } = null!;
        public int Size { get; set; }
    }
}
