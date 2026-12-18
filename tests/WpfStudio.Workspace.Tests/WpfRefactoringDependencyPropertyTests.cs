using static WpfStudio.Workspace.Tests.WpfRefactoringHarness;

namespace WpfStudio.Workspace.Tests;

public sealed class WpfRefactoringDependencyPropertyTests
{
    private const string Convert = "Convert 'Value' to a dependency property";
    private const string ConvertWithCallback = "Convert 'Value' to a dependency property with a change callback";

    private static string Gauge(string member, string usings = "using System.Windows;\n\n") => usings + $$"""
        namespace Demo;

        public class Gauge : FrameworkElement
        {
            {{member}}
        }
        """;

    [Fact]
    public async Task ValueTypeWithoutInitializerRegistersItsDefault()
    {
        var after = await ApplyAsync(Convert, Gauge("public double Va$$lue { get; set; }"));
        AssertText(Gauge("""
            public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(Gauge), new PropertyMetadata(default(double)));
                public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
            """), after);
    }

    [Fact]
    public async Task ReferenceTypeWithoutInitializerHasNoMetadata()
    {
        var after = await ApplyAsync("Convert 'Title' to a dependency property", Gauge("public string? Ti$$tle { get; set; }"));
        AssertText(Gauge("""
            public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(Gauge));
                public string? Title { get => (string?)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
            """), after);
    }

    [Fact]
    public async Task ConstantInitializerBecomesTheDefault()
    {
        var after = await ApplyAsync("Convert 'Title' to a dependency property", Gauge("public string Ti$$tle { get; set; } = \"Ready\";"));
        AssertText(Gauge("""
            public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(Gauge), new PropertyMetadata("Ready"));
                public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
            """), after);
    }

    [Fact]
    public async Task IntegerConstantForADoubleIsCastSoRegistrationDoesNotThrow()
    {
        var after = await ApplyAsync(Convert, Gauge("public double Va$$lue { get; set; } = 1;"));
        Assert.Contains("new PropertyMetadata((double)1)", after);
    }

    [Fact]
    public async Task NegativeConstantIsCastToThePropertyType()
    {
        var after = await ApplyAsync(Convert, Gauge("public long Va$$lue { get; set; } = -1;"));
        Assert.Contains("new PropertyMetadata((long)-1)", after);
    }

    [Fact]
    public async Task ExplicitDefaultOfAnotherTypeIsCastToThePropertyType()
    {
        // new PropertyMetadata(default(int)) would box an int for a double property, and registration would throw.
        var after = await ApplyAsync(Convert, Gauge("public double Va$$lue { get; set; } = default(int);"));
        Assert.Contains("new PropertyMetadata((double)default(int))", after);
    }

    [Fact]
    public async Task ExplicitDefaultOfThePropertyTypeIsNotCast()
    {
        var after = await ApplyAsync(Convert, Gauge("public double Va$$lue { get; set; } = default(double);"));
        Assert.Contains("new PropertyMetadata(default(double))", after);
    }

    [Fact]
    public async Task ConstantForANullableValueTypeIsCastToTheNullableType()
    {
        var after = await ApplyAsync(Convert, Gauge("public double? Va$$lue { get; set; } = 1;"));
        Assert.Contains("new PropertyMetadata((double?)1)", after);
    }

    [Fact]
    public async Task ConstantOfTheUnderlyingTypeOfANullableIsNotCast()
    {
        var after = await ApplyAsync(Convert, Gauge("public int? Va$$lue { get; set; } = default(int);"));
        Assert.Contains("new PropertyMetadata(default(int))", after);
    }

    [Fact]
    public async Task MatchingConstantIsNotCast()
    {
        var after = await ApplyAsync(Convert, Gauge("public double Va$$lue { get; set; } = 0.5;"));
        Assert.Contains("new PropertyMetadata(0.5)", after);
    }

    [Fact]
    public async Task EnumMemberBecomesTheDefault()
    {
        var after = await ApplyAsync("Convert 'Shown' to a dependency property", Gauge("public Visibility Sh$$own { get; set; } = Visibility.Collapsed;"));
        Assert.Contains("DependencyProperty.Register(nameof(Shown), typeof(Visibility), typeof(Gauge), new PropertyMetadata(Visibility.Collapsed));", after);
    }

    [Fact]
    public async Task DefaultLiteralOnAValueTypeIsWrittenWithItsType()
    {
        var after = await ApplyAsync(Convert, Gauge("public int Va$$lue { get; set; } = default;"));
        Assert.Contains("new PropertyMetadata(default(int))", after);
    }

    [Fact]
    public async Task NullOnAReferenceTypeNeedsNoMetadata()
    {
        var after = await ApplyAsync("Convert 'Title' to a dependency property", Gauge("public string? Ti$$tle { get; set; } = null;"));
        Assert.Contains("typeof(string), typeof(Gauge));", after);
        Assert.DoesNotContain("= null", after);
    }

    [Fact]
    public async Task NullableValueTypeWithoutInitializerNeedsNoMetadata()
    {
        var after = await ApplyAsync(Convert, Gauge("public int? Va$$lue { get; set; }"));
        Assert.Contains("DependencyProperty.Register(nameof(Value), typeof(int?), typeof(Gauge));", after);
        Assert.Contains("get => (int?)GetValue(ValueProperty);", after);
    }

    [Fact]
    public async Task ConstantFieldBecomesTheDefault()
    {
        var after = await ApplyAsync(Convert, Gauge("private const int Start = 3;\n    public int Va$$lue { get; set; } = Start;"));
        Assert.Contains("new PropertyMetadata(Start)", after);
    }

    [Theory]
    [InlineData("public System.Collections.Generic.List<int> Va$$lue { get; set; } = new();")]
    [InlineData("public string Va$$lue { get; set; } = string.Empty;")]
    [InlineData("public static int Va$$lue { get; set; }")]
    [InlineData("public virtual int Va$$lue { get; set; }")]
    [InlineData("public required int Va$$lue { get; set; }")]
    [InlineData("public int Va$$lue { get; init; }")]
    [InlineData("public int Va$$lue { get; }")]
    [InlineData("public int Va$$lue => 1;")]
    [InlineData("private int _v; public int Va$$lue { get => _v; set => _v = value; }")]
    [InlineData("public int Va$$lue { get; set; } public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(\"Other\", typeof(int), typeof(Gauge));")]
    [InlineData("void M() { var v$$ = 1; } public int Value { get; set; }")]
    public async Task NotOfferedWhereTheResultWouldBeWrong(string member)
    {
        var titles = await TitlesAsync(Gauge(member));
        Assert.DoesNotContain(titles, t => t.Contains("dependency property", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("public abstract class Gauge : FrameworkElement { public abstract int Va$$lue { get; set; } }")]
    [InlineData("public class Base : FrameworkElement { public virtual int Value { get; set; } } public class Gauge : Base { public override int Va$$lue { get; set; } }")]
    [InlineData("public struct Gauge { public int Va$$lue { get; set; } }")]
    [InlineData("public record Gauge { public int Va$$lue { get; set; } }")]
    [InlineData("public interface IGauge { int Va$$lue { get; set; } }")]
    [InlineData("public class Gauge { public int Va$$lue { get; set; } }")]
    public async Task NotOfferedOutsideAPlainDependencyObjectClass(string type)
    {
        var titles = await TitlesAsync("using System.Windows;\n" + type);
        Assert.DoesNotContain(titles, t => t.Contains("dependency property", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NeighbourOfAnExcludedPropertyIsOffered()
    {
        var titles = await TitlesAsync(Gauge("public static int Other { get; set; }\n    public int Va$$lue { get; set; }"));
        Assert.Contains(Convert, titles);
        Assert.Contains(ConvertWithCallback, titles);
    }

    [Fact]
    public async Task OfferedThroughABaseClassInAnotherFile()
    {
        var titles = await TitlesAsync("namespace Demo; public class Gauge : Dial { public int Va$$lue { get; set; } }",
            "namespace Demo; public class Dial : System.Windows.Controls.UserControl { }");
        Assert.Contains(Convert, titles);
    }

    [Fact]
    public async Task MemberOfThatNameInABaseClassStopsIt()
    {
        var titles = await TitlesAsync("using System.Windows; public class Dial : FrameworkElement { public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(\"Value\", typeof(int), typeof(Dial)); }"
            + " public class Gauge : Dial { public new int Va$$lue { get; set; } }");
        Assert.DoesNotContain(Convert, titles);
    }

    [Fact]
    public async Task ChangeCallbackIsAddedAndPassedInTheMetadata()
    {
        var after = await ApplyAsync(ConvertWithCallback, Gauge("public double Va$$lue { get; set; }"));
        AssertText(Gauge("""
            public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(Gauge), new PropertyMetadata(default(double), OnValueChanged));
                public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

                private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
                {
                    var self = (Gauge)d;
                }
            """), after);
    }

    [Fact]
    public async Task ChangeCallbackWithoutDefaultPassesOnlyTheCallback()
    {
        var after = await ApplyAsync("Convert 'Title' to a dependency property with a change callback", Gauge("public string Ti$$tle { get; set; }"));
        Assert.Contains("typeof(Gauge), new PropertyMetadata(OnTitleChanged));", after);
    }

    [Fact]
    public async Task ChangeCallbackNotOfferedWhenTheNameIsTaken()
    {
        var titles = await TitlesAsync(Gauge("public double Va$$lue { get; set; }\n    private void OnValueChanged() { }"));
        Assert.Contains(Convert, titles);
        Assert.DoesNotContain(ConvertWithCallback, titles);
    }

    [Fact]
    public async Task PrivateSetterMakesAReadOnlyDependencyProperty()
    {
        var after = await ApplyAsync("Convert 'Value' to a read-only dependency property", Gauge("public double Va$$lue { get; private set; }"));
        AssertText(Gauge("""
            private static readonly DependencyPropertyKey ValuePropertyKey = DependencyProperty.RegisterReadOnly(nameof(Value), typeof(double), typeof(Gauge), new PropertyMetadata(default(double)));
                public static readonly DependencyProperty ValueProperty = ValuePropertyKey.DependencyProperty;
                public double Value { get => (double)GetValue(ValueProperty); private set => SetValue(ValuePropertyKey, value); }
            """), after);
    }

    [Fact]
    public async Task ProtectedSetterKeepsItsAccessibilityOnTheKey()
    {
        var after = await ApplyAsync("Convert 'Title' to a read-only dependency property", Gauge("public string Ti$$tle { get; protected set; }"));
        Assert.Contains("protected static readonly DependencyPropertyKey TitlePropertyKey = DependencyProperty.RegisterReadOnly(nameof(Title), typeof(string), typeof(Gauge), new PropertyMetadata());", after);
        Assert.Contains("protected set => SetValue(TitlePropertyKey, value);", after);
    }

    [Fact]
    public async Task ReadOnlyWithCallback()
    {
        var after = await ApplyAsync("Convert 'Value' to a read-only dependency property with a change callback", Gauge("public int Va$$lue { get; private set; } = 4;"));
        Assert.Contains("DependencyProperty.RegisterReadOnly(nameof(Value), typeof(int), typeof(Gauge), new PropertyMetadata(4, OnValueChanged));", after);
        Assert.Contains("private static void OnValueChanged(", after);
    }

    [Fact]
    public async Task ReadOnlyNotOfferedWhenTheKeyNameIsTaken()
    {
        var titles = await TitlesAsync(Gauge("public int Va$$lue { get; private set; }\n    private int ValuePropertyKey;"));
        Assert.DoesNotContain(titles, t => t.Contains("dependency property", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FieldAccessibilityFollowsTheProperty()
    {
        var after = await ApplyAsync(Convert, Gauge("internal int Va$$lue { get; set; }"));
        Assert.Contains("internal static readonly DependencyProperty ValueProperty", after);
    }

    [Fact]
    public async Task GenericOwnerRegistersTheGenericType()
    {
        var after = await ApplyAsync("Convert 'Item' to a dependency property", """
            using System.Windows;
            public class Picker<T> : FrameworkElement
            {
                public T It$$em { get; set; } = default!;
            }
            """.Replace("= default!;", ""));
        Assert.Contains("DependencyProperty.Register(nameof(Item), typeof(T), typeof(Picker<T>), new PropertyMetadata(default(T)));", after);
    }

    [Fact]
    public async Task NestedClassRegistersItsOwnName()
    {
        var after = await ApplyAsync(Convert, """
            using System.Windows;
            public class Outer
            {
                public class Gauge : FrameworkElement
                {
                    public int Va$$lue { get; set; }
                }
            }
            """);
        Assert.Contains("        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(int), typeof(Gauge), new PropertyMetadata(default(int)));\n        public int Value", after.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task GenericPropertyTypeDropsNullableAnnotationsInTypeof()
    {
        var after = await ApplyAsync("Convert 'Items' to a dependency property", Gauge("public System.Collections.Generic.List<string?>? It$$ems { get; set; }"));
        Assert.Contains("typeof(System.Collections.Generic.List<string>)", after);
        Assert.Contains("get => (System.Collections.Generic.List<string?>?)GetValue(ItemsProperty);", after);
    }

    [Fact]
    public async Task DocumentationAndAttributesStayOnTheWrapperAndBlankLinesAboveTheField()
    {
        var source = Gauge("""
            public int First { get; set; }

                // The reading shown on the dial.
                /// <summary>The value.</summary>
                [System.ComponentModel.Category("Common")]
                public double Va$$lue { get; set; } // in units
            """);
        var after = await ApplyAsync(Convert, source);
        AssertText(Gauge("""
            public int First { get; set; }

                public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(Gauge), new PropertyMetadata(default(double)));
                // The reading shown on the dial.
                /// <summary>The value.</summary>
                [System.ComponentModel.Category("Common")]
                public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); } // in units
            """), after);
    }

    [Fact]
    public async Task MultiLineAccessorsKeepTheirLayout()
    {
        var after = await ApplyAsync(Convert, Gauge("""
            public int Va$$lue
                {
                    get;
                    set;
                }
            """));
        Assert.Contains("""
                public int Value
                {
                    get => (int)GetValue(ValueProperty);
                    set => SetValue(ValueProperty, value);
                }
            """.ReplaceLineEndings("\n"), after.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task MissingUsingIsAddedAmongTheOthers()
    {
        var after = await ApplyAsync(Convert, """
            using System;
            using System.Windows.Controls;

            namespace Demo;

            public class Gauge : UserControl
            {
                public int Va$$lue { get; set; }
            }
            """);
        Assert.StartsWith("using System;\nusing System.Windows;\nusing System.Windows.Controls;\n\nnamespace Demo;", after.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task BlockNamespaceWithUsingsInsideKeepsThemThere()
    {
        var after = await ApplyAsync(Convert, """
            namespace Demo
            {
                using System.Windows.Controls;

                public class Gauge : UserControl
                {
                    public int Va$$lue { get; set; }
                }
            }
            """);
        AssertText("""
            namespace Demo
            {
                using System.Windows;
                using System.Windows.Controls;

                public class Gauge : UserControl
                {
                    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(int), typeof(Gauge), new PropertyMetadata(default(int)));
                    public int Value { get => (int)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
                }
            }
            """, after);
    }

    [Fact]
    public async Task TabsAreKept()
    {
        var after = await ApplyAsync(ConvertWithCallback, "using System.Windows;\nnamespace Demo\n{\n\tpublic class Gauge : FrameworkElement\n\t{\n\t\tpublic int Va$$lue { get; set; }\n\t}\n}\n");
        AssertText("using System.Windows;\nnamespace Demo\n{\n\tpublic class Gauge : FrameworkElement\n\t{\n"
            + "\t\tpublic static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(int), typeof(Gauge), new PropertyMetadata(default(int), OnValueChanged));\n"
            + "\t\tpublic int Value { get => (int)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }\n\n"
            + "\t\tprivate static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)\n\t\t{\n\t\t\tvar self = (Gauge)d;\n\t\t}\n\t}\n}\n", after);
    }

    [Fact]
    public async Task TwoSpaceIndentationIsKept()
    {
        var after = await ApplyAsync(ConvertWithCallback, "using System.Windows;\npublic class Gauge : FrameworkElement\n{\n  public int Va$$lue { get; set; }\n}\n");
        Assert.Contains("\n  private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)\n  {\n    var self = (Gauge)d;\n  }\n", after);
    }

    [Fact]
    public async Task CrlfLineEndingsAreKept()
    {
        var source = Gauge("public int Va$$lue { get; set; }").ReplaceLineEndings("\r\n");
        var after = await ApplyExactAsync(ConvertWithCallback, source);
        Assert.DoesNotContain("\n", after.Replace("\r\n", "", StringComparison.Ordinal));
        Assert.Contains("\r\n\r\n    private static void OnValueChanged", after);
    }

    [Fact]
    public async Task LfLineEndingsAreKept()
    {
        var after = await ApplyAsync(ConvertWithCallback, Gauge("public int Va$$lue { get; set; }").ReplaceLineEndings("\n"));
        Assert.DoesNotContain("\r", after);
    }

    [Fact]
    public async Task NullableDisabledFileStillDropsNothing()
    {
        var after = await ApplyAsync("Convert 'Title' to a dependency property", "#nullable disable\n" + Gauge("public string Ti$$tle { get; set; }"));
        Assert.Contains("public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }", after);
    }

    [Fact]
    public async Task PartialClassAcrossTwoFilesSeesTheBaseClassOfTheOtherPart()
    {
        var after = await ApplyAsync(Convert, "namespace Demo; public partial class Gauge { public int Va$$lue { get; set; } }",
            "namespace Demo; public partial class Gauge : System.Windows.FrameworkElement { }");
        Assert.Contains("using System.Windows;", after);
        Assert.Contains("public static readonly DependencyProperty ValueProperty", after);
    }

    [Fact]
    public async Task PartialClassNameTakenInTheOtherFileStopsIt()
    {
        var titles = await TitlesAsync("namespace Demo; public partial class Gauge : System.Windows.FrameworkElement { public int Va$$lue { get; set; } }",
            "namespace Demo; public partial class Gauge { private static object? ValueProperty; }");
        Assert.DoesNotContain(Convert, titles);
    }

    [Fact]
    public async Task CaretOnTheAccessorListOffersIt()
    {
        var titles = await TitlesAsync(Gauge("public int Value { get; s$$et; }"));
        Assert.Contains(Convert, titles);
    }

    // Rule 2: wrappers for dependency properties registered by hand.

    [Fact]
    public async Task WrapperIsAddedBelowARegisteredField()
    {
        var after = await ApplyAsync("Add property 'Value' for 'ValueProperty'", Gauge("""
            public static readonly DependencyProperty Value$$Property = DependencyProperty.Register("Value", typeof(double), typeof(Gauge));

                public int Other { get; set; }
            """));
        AssertText(Gauge("""
            public static readonly DependencyProperty ValueProperty = DependencyProperty.Register("Value", typeof(double), typeof(Gauge));
                public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

                public int Other { get; set; }
            """), after);
    }

    [Fact]
    public async Task WrapperReadsNameofAndKeepsTheFieldAccessibility()
    {
        var after = await ApplyAsync("Add property 'Title' for 'TitleProperty'", Gauge("internal static readonly DependencyProperty Title$$Property = DependencyProperty.Register(nameof(Title), typeof(string), typeof(Gauge), new PropertyMetadata(\"\"));"));
        Assert.Contains("internal string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }", after);
    }

    [Theory]
    [InlineData("public static readonly DependencyProperty Value$$Property = DependencyProperty.Register(\"Value\", typeof(double), typeof(Gauge)); public double Value { get; set; }")]
    [InlineData("public static readonly DependencyProperty Value$$Property = DependencyProperty.Register(\"Value\", typeof(double), typeof(Other));")]
    [InlineData("public static readonly object Value$$Property = Other.Register(\"Value\", typeof(double), typeof(Gauge));")]
    [InlineData("public static readonly DependencyProperty Value$$Property = DependencyProperty.Register(Name(), typeof(double), typeof(Gauge)); static string Name() => \"Value\";")]
    public async Task WrapperNotOfferedWhenItExistsOrCannotBeRead(string member)
    {
        var titles = await TitlesAsync(Gauge(member) + "\npublic class Other : FrameworkElement { public static DependencyProperty Register(string a, System.Type b, System.Type c) => null!; }");
        Assert.DoesNotContain(titles, t => t.StartsWith("Add property", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AttachedPropertyGetsGetAndSet()
    {
        var source = """
            using System.Windows;

            public static class Help
            {
                public static readonly DependencyProperty Text$$Property = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(Help));
            }
            """;
        var after = await ApplyAsync("Add GetText and SetText for attached property 'Text'", source);
        AssertText("""
            using System.Windows;

            public static class Help
            {
                public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(Help));

                public static string GetText(DependencyObject element) => (string)element.GetValue(TextProperty);

                public static void SetText(DependencyObject element, string value) => element.SetValue(TextProperty, value);
            }
            """, after);
    }

    [Fact]
    public async Task AttachedPropertyGetsOnlyTheMissingAccessor()
    {
        var after = await ApplyAsync("Add SetText for attached property 'Text'", """
            using System.Windows;
            public static class Help
            {
                public static readonly DependencyProperty Text$$Property = DependencyProperty.RegisterAttached(nameof(Text), typeof(string), typeof(Help));
                public static string GetText(DependencyObject element) => (string)element.GetValue(TextProperty);
            }
            """.Replace("nameof(Text)", "\"Text\"", StringComparison.Ordinal));
        Assert.Contains("public static void SetText(DependencyObject element, string value) => element.SetValue(TextProperty, value);", after);
        Assert.Single(after.Split("GetText(").Skip(1));
    }

    [Fact]
    public async Task AttachedPropertyFollowsTheElementTypeOfTheOwnersOtherAccessors()
    {
        var after = await ApplyAsync("Add GetRow and SetRow for attached property 'Row'", """
            using System.Windows;
            public static class Grid
            {
                public static readonly DependencyProperty ColumnProperty = DependencyProperty.RegisterAttached("Column", typeof(int), typeof(Grid));
                public static int GetColumn(UIElement element) => (int)element.GetValue(ColumnProperty);
                public static readonly DependencyProperty Row$$Property = DependencyProperty.RegisterAttached("Row", typeof(int), typeof(Grid));
            }
            """);
        Assert.Contains("public static int GetRow(UIElement element) => (int)element.GetValue(RowProperty);", after);
        Assert.Contains("public static void SetRow(UIElement element, int value) => element.SetValue(RowProperty, value);", after);
    }

    [Fact]
    public async Task AttachedPropertyWithBothAccessorsOffersNothing()
    {
        var titles = await TitlesAsync("""
            using System.Windows;
            public static class Help
            {
                public static readonly DependencyProperty Text$$Property = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(Help));
                public static string GetText(DependencyObject element) => (string)element.GetValue(TextProperty);
                public static void SetText(DependencyObject element, string value) => element.SetValue(TextProperty, value);
            }
            """);
        Assert.Empty(titles);
    }
}
