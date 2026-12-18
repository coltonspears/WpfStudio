using static WpfStudio.Workspace.Tests.WpfRefactoringHarness;

namespace WpfStudio.Workspace.Tests;

public sealed class WpfRefactoringNotifyingPropertyTests
{
    private const string Convert = "Convert 'Name' to a notifying property";

    private const string BaseWithSetProperty = """
        using System.Collections.Generic;
        using System.ComponentModel;
        using System.Runtime.CompilerServices;

        namespace Demo;

        public abstract class ViewModelBase : INotifyPropertyChanged
        {
            public event PropertyChangedEventHandler? PropertyChanged;
            protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
            {
                if (EqualityComparer<T>.Default.Equals(field, value)) return false;
                field = value;
                OnPropertyChanged(propertyName);
                return true;
            }
        }
        """;

    private const string BaseWithRaise = """
        using System.ComponentModel;

        namespace Demo;

        public abstract class Notifier : INotifyPropertyChanged
        {
            public event PropertyChangedEventHandler? PropertyChanged;
            protected void Raise(string propertyName) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
        """;

    private static string Person(string members, string baseType = "ViewModelBase", string usings = "") => usings + $$"""
        namespace Demo;

        public class Person : {{baseType}}
        {
            {{members}}
        }
        """;

    [Fact]
    public async Task SetPropertyFromABaseClassInAnotherFileIsUsed()
    {
        var after = await ApplyAsync(Convert, Person("public string Na$$me { get; set; } = \"\";"), BaseWithSetProperty);
        AssertText(Person("""
            private string _name = "";
                public string Name { get => _name; set => SetProperty(ref _name, value); }
            """), after);
    }

    [Fact]
    public async Task NotifyMethodWithoutCallerMemberNameGetsTheName()
    {
        var after = await ApplyAsync(Convert, Person("public int Na$$me { get; set; }", "Notifier"), BaseWithRaise);
        AssertText(Person("""
            private int _name;
                public int Name
                {
                    get => _name;
                    set
                    {
                        if (EqualityComparer<int>.Default.Equals(_name, value)) return;
                        _name = value;
                        Raise(nameof(Name));
                    }
                }
            """, "Notifier", "using System.Collections.Generic;\n\n"), after);
    }

    [Fact]
    public async Task NotifyMethodWithCallerMemberNameIsCalledWithoutArguments()
    {
        var after = await ApplyAsync(Convert, """
            using System.Collections.Generic;
            using System.ComponentModel;
            using System.Runtime.CompilerServices;
            public class Person : INotifyPropertyChanged
            {
                public event PropertyChangedEventHandler? PropertyChanged;
                private void NotifyChange([CallerMemberName] string? caller = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(caller));
                public string? Na$$me { get; set; }
            }
            """);
        Assert.Contains("            NotifyChange();\n", after.ReplaceLineEndings("\n"));
        Assert.Contains("if (EqualityComparer<string?>.Default.Equals(_name, value)) return;", after);
    }

    [Fact]
    public async Task OwnEventIsRaisedDirectlyWhenThereIsNoHelper()
    {
        var after = await ApplyAsync(Convert, """
            using System.ComponentModel;

            public class Person : INotifyPropertyChanged
            {
                public event PropertyChangedEventHandler? PropertyChanged;

                public string Na$$me { get; set; } = "";
            }
            """);
        AssertText("""
            using System.Collections.Generic;
            using System.ComponentModel;

            public class Person : INotifyPropertyChanged
            {
                public event PropertyChangedEventHandler? PropertyChanged;

                private string _name = "";
                public string Name
                {
                    get => _name;
                    set
                    {
                        if (EqualityComparer<string>.Default.Equals(_name, value)) return;
                        _name = value;
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
                    }
                }
            }
            """, after);
    }

    [Fact]
    public async Task SetPropertyWinsOverANotifyMethod()
    {
        var after = await ApplyAsync(Convert, Person("public int Na$$me { get; set; }"), BaseWithSetProperty);
        Assert.Contains("set => SetProperty(ref _name, value);", after);
    }

    [Fact]
    public async Task SetPropertyWithoutCallerMemberNameGetsTheName()
    {
        var after = await ApplyAsync(Convert, """
            using System.ComponentModel;
            public class Person : INotifyPropertyChanged
            {
                public event PropertyChangedEventHandler? PropertyChanged;
                protected void Set<T>(ref T field, T value, string name) { field = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); }
                public int Na$$me { get; set; }
            }
            """);
        Assert.Contains("set => Set(ref _name, value, nameof(Name));", after);
    }

    [Fact]
    public async Task PrivateSetterStaysPrivate()
    {
        var after = await ApplyAsync(Convert, Person("public int Na$$me { get; private set; }"), BaseWithSetProperty);
        Assert.Contains("public int Name { get => _name; private set => SetProperty(ref _name, value); }", after);
    }

    [Fact]
    public async Task PrivateSetterStaysPrivateInABlockSetter()
    {
        var after = await ApplyAsync(Convert, Person("public int Na$$me { get; protected set; }", "Notifier"), BaseWithRaise);
        Assert.Contains("        protected set\n", after.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData("public static int Na$$me { get; set; }")]
    [InlineData("public virtual int Na$$me { get; set; }")]
    [InlineData("public required int Na$$me { get; set; }")]
    [InlineData("public int Na$$me { get; init; }")]
    [InlineData("public int Na$$me { get; }")]
    [InlineData("public int Na$$me => 1;")]
    [InlineData("private int _n; public int Na$$me { get => _n; set => SetProperty(ref _n, value); }")]
    [InlineData("private int _name; public int Na$$me { get; set; }")]
    [InlineData("void M() { var n$$ = 1; } public int Name { get; set; }")]
    public async Task NotOfferedWhereRuleOneExcludesIt(string member)
    {
        var titles = await TitlesAsync(Person(member), BaseWithSetProperty);
        Assert.DoesNotContain(Convert, titles);
    }

    [Theory]
    [InlineData("public class Person { public int Na$$me { get; set; } }")]
    [InlineData("public struct Person : System.ComponentModel.INotifyPropertyChanged { public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged; public int Na$$me { get; set; } }")]
    [InlineData("public record Person : System.ComponentModel.INotifyPropertyChanged { public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged; public int Na$$me { get; set; } }")]
    // The event is declared in a base class and nothing there raises it: a derived class cannot.
    [InlineData("public class B : System.ComponentModel.INotifyPropertyChanged { public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged; } public class Person : B { public int Na$$me { get; set; } }")]
    // A method taking a string is not enough: it must look like it raises the event.
    [InlineData("public class Person : System.ComponentModel.INotifyPropertyChanged { public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } } protected void Log(string message) { } public int Na$$me { get; set; } }")]
    public async Task NotOfferedWithoutAWayToRaiseTheEvent(string source)
    {
        var titles = await TitlesAsync(source);
        Assert.DoesNotContain(Convert, titles);
    }

    [Fact]
    public async Task NeighbourOfAnExcludedPropertyIsOffered()
    {
        var titles = await TitlesAsync(Person("public static int Count { get; set; }\n    public int Na$$me { get; set; }"), BaseWithSetProperty);
        Assert.Contains(Convert, titles);
    }

    [Theory]
    [InlineData("private int m_count;", "m_name")]
    [InlineData("private int count;", "name")]
    [InlineData("private int _count;", "_name")]
    [InlineData("", "_name")]
    [InlineData("private int m_a; private int m_b; private int _c;", "m_name")]
    public async Task BackingFieldFollowsTheClassesFieldNames(string fields, string expected)
    {
        var after = await ApplyAsync(Convert, Person(fields + "\n    public int Na$$me { get; set; }"), BaseWithSetProperty);
        Assert.Contains($"private int {expected};", after);
        Assert.Contains($"set => SetProperty(ref {expected}, value);", after);
    }

    // A bare field called "value" would be the setter's own parameter, and "field" the accessor's own backing field.
    [Theory]
    [InlineData("Value", "_value")]
    [InlineData("Field", "_field")]
    public async Task BareFieldNameThatAnAccessorWouldShadowGetsAnUnderscore(string property, string expected)
    {
        var camel = char.ToLowerInvariant(property[0]) + property[1..];
        var after = await ApplyAsync($"Convert '{property}' to a notifying property", Person($"private int count;\n    public int {property[..2]}$${property[2..]} {{ get; set; }}"), BaseWithSetProperty);
        Assert.Contains($"private int {expected};", after);
        Assert.Contains($"public int {property} {{ get => {expected}; set => SetProperty(ref {expected}, value); }}", after);
        Assert.DoesNotContain($"ref {camel},", after);
    }

    [Fact]
    public async Task BareValueFieldInABlockSetterGetsAnUnderscore()
    {
        var after = await ApplyAsync("Convert 'Value' to a notifying property", Person("private int count;\n    public int Va$$lue { get; set; }", "Notifier"), BaseWithRaise);
        Assert.Contains("if (EqualityComparer<int>.Default.Equals(_value, value)) return;", after);
        Assert.Contains("_value = value;", after);
    }

    [Fact]
    public async Task KeywordFieldNameIsEscaped()
    {
        var after = await ApplyAsync("Convert 'Event' to a notifying property", Person("private int count;\n    public int Ev$$ent { get; set; }"), BaseWithSetProperty);
        Assert.Contains("private int @event;", after);
    }

    [Fact]
    public async Task CommentsDocumentationAndAttributesStayWithTheProperty()
    {
        var after = await ApplyAsync(Convert, Person("""
            public int Age { get; set; }

                // Shown in the header.
                /// <summary>The name.</summary>
                [System.ComponentModel.Description("Name")]
                public string Na$$me { get; set; } = ""; // required
            """), BaseWithSetProperty);
        AssertText(Person("""
            public int Age { get; set; }

                private string _name = "";
                // Shown in the header.
                /// <summary>The name.</summary>
                [System.ComponentModel.Description("Name")]
                public string Name { get => _name; set => SetProperty(ref _name, value); } // required
            """), after);
    }

    [Fact]
    public async Task BatchConvertsEveryAutoPropertyOfTheClass()
    {
        var after = await ApplyAsync("Convert every auto-property of 'Person' to a notifying property", """
            namespace Demo;

            public class Per$$son : ViewModelBase
            {
                public string Name { get; set; } = "";

                public int Age { get; set; }

                public static int Count { get; set; }
            }
            """, BaseWithSetProperty);
        AssertText("""
            namespace Demo;

            public class Person : ViewModelBase
            {
                private string _name = "";
                public string Name { get => _name; set => SetProperty(ref _name, value); }

                private int _age;
                public int Age { get => _age; set => SetProperty(ref _age, value); }

                public static int Count { get; set; }
            }
            """, after);
    }

    [Fact]
    public async Task BatchNeedsTwoProperties()
    {
        var titles = await TitlesAsync("namespace Demo; public class Per$$son : ViewModelBase { public string Name { get; set; } = \"\"; public static int Count { get; set; } }", BaseWithSetProperty);
        Assert.DoesNotContain(titles, t => t.StartsWith("Convert every", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BatchIsOnlyOfferedOnTheClassName()
    {
        var titles = await TitlesAsync("namespace Demo; public class Person : ViewModelBase { public string Na$$me { get; set; } = \"\"; public int Age { get; set; } }", BaseWithSetProperty);
        Assert.DoesNotContain(titles, t => t.StartsWith("Convert every", StringComparison.Ordinal));
        Assert.Contains(Convert, titles);
    }

    [Fact]
    public async Task TabsAndCrlfAreKeptInABlockSetter()
    {
        var source = "using System.Collections.Generic;\nnamespace Demo\n{\n\tpublic class Person : Notifier\n\t{\n\t\tpublic int Na$$me { get; set; }\n\t}\n}\n";
        var after = await ApplyExactAsync(Convert, source.ReplaceLineEndings("\r\n"), BaseWithRaise);
        Assert.Equal(("using System.Collections.Generic;\nnamespace Demo\n{\n\tpublic class Person : Notifier\n\t{\n\t\tprivate int _name;\n\t\tpublic int Name\n\t\t{\n\t\t\tget => _name;\n\t\t\tset\n\t\t\t{\n"
            + "\t\t\t\tif (EqualityComparer<int>.Default.Equals(_name, value)) return;\n\t\t\t\t_name = value;\n\t\t\t\tRaise(nameof(Name));\n\t\t\t}\n\t\t}\n\t}\n}\n").ReplaceLineEndings("\r\n"), after);
    }

    [Fact]
    public async Task NullableDisabledFileKeepsTheTypeAsWritten()
    {
        var after = await ApplyAsync(Convert, "#nullable disable\n" + Person("public string Na$$me { get; set; }"), BaseWithSetProperty);
        Assert.Contains("private string _name;", after);
    }

    [Fact]
    public async Task PartialClassFieldStyleComesFromTheOtherFile()
    {
        var after = await ApplyAsync(Convert, "namespace Demo; public partial class Person : ViewModelBase { public int Na$$me { get; set; } }",
            "namespace Demo; public partial class Person { private int m_age; }", BaseWithSetProperty);
        Assert.Contains("private int m_name;", after);
    }

    [Fact]
    public async Task GenericAndNestedClassesWork()
    {
        var after = await ApplyAsync("Convert 'Value' to a notifying property", """
            namespace Demo;
            public class Outer
            {
                public class Box<T> : ViewModelBase
                {
                    public T Val$$ue { get; set; } = default!;
                }
            }
            """, BaseWithSetProperty);
        Assert.Contains("        private T _value = default!;\n        public T Value { get => _value; set => SetProperty(ref _value, value); }", after.ReplaceLineEndings("\n"));
    }

    // Rule 4: [ObservableProperty].

    private static string Toolkit(string members, string declaration = "public partial class Person : ObservableObject") => $$"""
        using CommunityToolkit.Mvvm.ComponentModel;

        namespace Demo;

        {{declaration}}
        {
            {{members}}
        }
        """;

    [Fact]
    public async Task ObservablePropertyMovesDocumentationInitializerAndAttributes()
    {
        var after = await ApplyAsync("Convert 'Name' to an [ObservableProperty] field", Toolkit("""
            /// <summary>The name.</summary>
                [System.ComponentModel.Description("Name")]
                public string Na$$me { get; set; } = "";
            """), WpfRefactoringHarness.Toolkit);
        AssertText(Toolkit("""
            /// <summary>The name.</summary>
                [ObservableProperty]
                [property: System.ComponentModel.Description("Name")]
                private string _name = "";
            """), after);
    }

    [Fact]
    public async Task ObservablePropertyNamedValueInABareFieldClassGetsAnUnderscore()
    {
        var after = await ApplyAsync("Convert 'Value' to an [ObservableProperty] field", Toolkit("private int count;\n    public int Va$$lue { get; set; }"), WpfRefactoringHarness.Toolkit);
        Assert.Contains("private int _value;", after);
    }

    [Fact]
    public async Task ObservablePropertyIsOfferedNextToTheNotifyingForm()
    {
        var titles = await TitlesAsync(Toolkit("public int Na$$me { get; set; }"), WpfRefactoringHarness.Toolkit);
        Assert.Contains("Convert 'Name' to an [ObservableProperty] field", titles);
        Assert.Contains(Convert, titles);
    }

    [Fact]
    public async Task ObservablePropertyWorksWithTheClassAttribute()
    {
        var after = await ApplyAsync("Convert 'Name' to an [ObservableProperty] field",
            Toolkit("public int Na$$me { get; set; }", "[INotifyPropertyChanged]\npublic partial class Person"), WpfRefactoringHarness.Toolkit);
        Assert.Contains("[ObservableProperty]\n    private int _name;", after.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task ObservablePropertyAddsTheUsingWhenMissing()
    {
        var after = await ApplyAsync("Convert 'Name' to an [ObservableProperty] field",
            "namespace Demo;\n\npublic partial class Person : CommunityToolkit.Mvvm.ComponentModel.ObservableObject\n{\n    public int Na$$me { get; set; }\n}\n", WpfRefactoringHarness.Toolkit);
        AssertText("using CommunityToolkit.Mvvm.ComponentModel;\n\nnamespace Demo;\n\npublic partial class Person : CommunityToolkit.Mvvm.ComponentModel.ObservableObject\n{\n    [ObservableProperty]\n    private int _name;\n}\n", after);
    }

    [Theory]
    [InlineData("public int Na$$me { get; private set; }", "public partial class Person : ObservableObject")]
    [InlineData("internal int Na$$me { get; set; }", "public partial class Person : ObservableObject")]
    [InlineData("public int Na$$me { get; set; }", "public class Person : ObservableObject")]
    [InlineData("public int Na$$me { get; set; }", "public partial class Person : System.ComponentModel.INotifyPropertyChanged")]
    [InlineData("public int na$$me { get; set; }", "public partial class Person : ObservableObject")]
    [InlineData("public int Na$$me { get; init; }", "public partial class Person : ObservableObject")]
    public async Task ObservablePropertyNotOfferedWhereTheGeneratedOneWouldDiffer(string member, string declaration)
    {
        var titles = await TitlesAsync(Toolkit(member, declaration), WpfRefactoringHarness.Toolkit);
        Assert.DoesNotContain(titles, t => t.Contains("[ObservableProperty]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ObservablePropertyNotOfferedWithoutTheToolkit()
    {
        var titles = await TitlesAsync(Person("public int Na$$me { get; set; }"), BaseWithSetProperty);
        Assert.DoesNotContain(titles, t => t.Contains("[ObservableProperty]", StringComparison.Ordinal));
    }

    // Rule 5: implementing INotifyPropertyChanged.

    private const string Implement = "Implement INotifyPropertyChanged in 'Person'";

    [Fact]
    public async Task ImplementAddsTheInterfaceMembersAndUsings()
    {
        var after = await ApplyAsync(Implement, """
            using System;

            namespace Demo;

            public class Per$$son
            {
                public string Name { get; set; } = "";
            }
            """);
        AssertText("""
            using System;
            using System.Collections.Generic;
            using System.ComponentModel;
            using System.Runtime.CompilerServices;

            namespace Demo;

            public class Person : INotifyPropertyChanged
            {
                public string Name { get; set; } = "";

                public event PropertyChangedEventHandler? PropertyChanged;

                protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

                protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
                {
                    if (EqualityComparer<T>.Default.Equals(field, value)) return false;
                    field = value;
                    OnPropertyChanged(propertyName);
                    return true;
                }
            }
            """, after);
    }

    [Fact]
    public async Task ImplementWithoutNullableAnnotationsWritesNoQuestionMarks()
    {
        var after = await ApplyAsync(Implement, "#nullable disable\nusing System.ComponentModel;\nusing System.Runtime.CompilerServices;\nusing System.Collections.Generic;\npublic class Per$$son\n{\n    public int Age { get; set; }\n}\n");
        Assert.Contains("public event PropertyChangedEventHandler PropertyChanged;", after);
        Assert.Contains("[CallerMemberName] string propertyName = null)", after);
        Assert.DoesNotContain("?;", after);
    }

    [Fact]
    public async Task ImplementAppendsToAnExistingBaseList()
    {
        var after = await ApplyAsync(Implement, "using System;\npublic class Per$$son : IDisposable\n{\n    public void Dispose() { }\n}\n");
        Assert.Contains("public class Person : IDisposable, INotifyPropertyChanged\n{", after.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task ImplementInASealedClassUsesPrivateMembers()
    {
        var after = await ApplyAsync(Implement, "public sealed class Per$$son\n{\n    public int Age { get; set; }\n}\n");
        Assert.Contains("    private void OnPropertyChanged(", after);
        Assert.Contains("    private bool SetProperty<T>(", after);
    }

    [Fact]
    public async Task ImplementInAGenericClassAvoidsItsTypeParameterName()
    {
        var after = await ApplyAsync(Implement, "public class Per$$son<T>\n{\n    public T? Value { get; set; }\n}\n");
        Assert.Contains("bool SetProperty<TValue>(ref TValue field, TValue value,", after);
        Assert.Contains("public class Person<T> : INotifyPropertyChanged", after);
    }

    [Fact]
    public async Task ImplementInAnEmptyClassOnOneLine()
    {
        var after = await ApplyAsync(Implement, "using System.Collections.Generic;\nusing System.ComponentModel;\nusing System.Runtime.CompilerServices;\n\npublic class Per$$son { }\n");
        Assert.Contains("public class Person : INotifyPropertyChanged\n{\n    public event PropertyChangedEventHandler? PropertyChanged;\n", after.ReplaceLineEndings("\n"));
        Assert.EndsWith("        return true;\n    }\n}\n", after.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task ImplementPlacesUsingsInsideABlockNamespace()
    {
        var after = await ApplyAsync(Implement, "namespace Demo\n{\n    using System;\n\n    public class Per$$son\n    {\n        public int Age { get; set; }\n    }\n}\n");
        Assert.StartsWith("namespace Demo\n{\n    using System;\n    using System.Collections.Generic;\n    using System.ComponentModel;\n    using System.Runtime.CompilerServices;\n\n", after.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task ImplementAddsUsingsToAFileWithNone()
    {
        var after = await ApplyAsync(Implement, "namespace Demo;\n\npublic class Per$$son\n{\n    public int Age { get; set; }\n}\n");
        Assert.StartsWith("using System.Collections.Generic;\nusing System.ComponentModel;\nusing System.Runtime.CompilerServices;\n\nnamespace Demo;\n", after.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task ImplementKeepsCrlf()
    {
        var after = await ApplyExactAsync(Implement, "namespace Demo;\n\npublic class Per$$son\n{\n    public int Age { get; set; }\n}\n".ReplaceLineEndings("\r\n"));
        Assert.DoesNotContain("\n", after.Replace("\r\n", "", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("public class Per$$son : System.ComponentModel.INotifyPropertyChanged { public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged; }")]
    [InlineData("public class Base : System.ComponentModel.INotifyPropertyChanged { public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged; } public class Per$$son : Base { }")]
    [InlineData("public static class Per$$son { }")]
    [InlineData("public struct Per$$son { }")]
    [InlineData("public class Per$$son { public void SetProperty() { } }")]
    [InlineData("public class Person { public void M() { var x$$ = 1; } }")]
    public async Task ImplementNotOfferedWhereItWouldClash(string source)
    {
        var titles = await TitlesAsync(source);
        Assert.DoesNotContain(Implement, titles);
    }

    [Fact]
    public async Task ImplementIsOfferedOnAPlainNeighbour()
    {
        var titles = await TitlesAsync("public class Base : System.ComponentModel.INotifyPropertyChanged { public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged; } public class Per$$son { }");
        Assert.Contains(Implement, titles);
    }

    [Fact]
    public async Task ImplementedClassCanThenConvertItsProperties()
    {
        var implemented = await ApplyAsync(Implement, "namespace Demo;\n\npublic class Per$$son\n{\n    public int Age { get; set; }\n}\n");
        var after = await ApplyAsync("Convert 'Age' to a notifying property", implemented.Replace("public int Age", "public int A$$ge", StringComparison.Ordinal));
        Assert.Contains("public int Age { get => _age; set => SetProperty(ref _age, value); }", after);
    }
}
