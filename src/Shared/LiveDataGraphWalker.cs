using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Windows.Input;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.Inspection.DataCapture;

/// <summary>
/// The limits and the host's own rules for a <see cref="LiveDataGraphWalker"/>. <see cref="FormatValue"/> writes the host's
/// value types as text (a colour, a brush) and <see cref="SkipType"/> names the kinds it never reads (UI elements), each
/// returning null for anything it does not know.
/// </summary>
internal sealed class LiveDataWalkerOptions
{
    public int MaximumDepth { get; init; } = LiveDataCaptureRequest.DefaultDepth;
    public int MaximumItems { get; init; } = LiveDataCaptureRequest.DefaultItems;
    public int MaximumNodes { get; init; } = 2000;
    public int MaximumTextLength { get; init; } = LiveDataCaptureRequest.MaximumTextLength;
    /// <summary>
    /// The whole walk's allowance. It is checked before each getter: a getter that is already running cannot be stopped, so the
    /// caller's own deadline (the dispatcher's two seconds in the agent) must be longer.
    /// </summary>
    public TimeSpan TimeBudget { get; init; } = TimeSpan.FromMilliseconds(1500);
    public Func<object, string?>? FormatValue { get; init; }
    public Func<Type, string?>? SkipType { get; init; }
}

/// <summary>
/// Reads an object graph the way a view model is inspected: public readable properties only, values as invariant text,
/// nested objects to a depth limit, collections to an item limit with their real count, cycles cut. It never calls a
/// method or a command, never enumerates a sequence that is computed on demand, and never calls the getter of a property
/// whose name looks like it holds a secret. A getter that throws is recorded, not propagated. It reads on the calling
/// thread, which for a WPF object must be the object's dispatcher.
/// </summary>
internal sealed class LiveDataGraphWalker(LiveDataWalkerOptions options)
{
    private static readonly string[] SecretWords = ["password", "secret", "token", "apikey", "connectionstring"];
    private readonly HashSet<object> _ancestors = new(ReferenceEqualityComparer.Instance);
    private readonly List<string> _redacted = [];
    private Stopwatch _watch = new();
    private CancellationToken _token;
    private int _nodes;

    /// <summary>Whether a limit (depth, items, size or time) stopped the walk somewhere.</summary>
    public bool Truncated { get; private set; }
    /// <summary>The properties left empty because their names look secret, as paths from the root: <c>Account.Password</c>.</summary>
    public IReadOnlyList<string> Redacted => _redacted;

    public LiveDataValue Walk(object? root, CancellationToken token = default)
    {
        _token = token;
        _watch = Stopwatch.StartNew();
        _nodes = 0;
        Truncated = false;
        _redacted.Clear();
        _ancestors.Clear();
        return Read(root, 0, "");
    }

    /// <summary>Whether a property name looks like it holds a secret: password, secret, token, API key or connection string, in any case and with or without underscores.</summary>
    public static bool LooksSecret(string name)
    {
        string plain = name.Replace("_", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        return SecretWords.Any(word => plain.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    private LiveDataValue Read(object? value, int depth, string path)
    {
        _token.ThrowIfCancellationRequested();
        if (value is null) return LiveDataValue.NullValue;
        if (++_nodes > options.MaximumNodes) return Limit("Not read: the capture reached its size limit.");
        var type = value.GetType();
        if (options.FormatValue?.Invoke(value) is { } formatted) return Text(type, formatted);
        if (Scalar(value) is { } text) return Text(type, text, type.IsEnum);
        if (SkipReason(type) is { } reason) return LiveDataValue.Omitted(reason);
        if (value is IEnumerable sequence) return List(sequence, type, depth, path);
        if (IsFramework(type.Assembly)) return LiveDataValue.Omitted($"Not read: {Name(type)} is a framework object, not application data.");
        return Object(value, type, depth, path);
    }

    private LiveDataValue Object(object value, Type type, int depth, string path)
    {
        if (depth > options.MaximumDepth) return Limit($"Not read: deeper than {options.MaximumDepth} levels.");
        if (!type.IsValueType && !_ancestors.Add(value)) return LiveDataValue.Omitted("Not read: it refers back to an object above it.");
        try
        {
            var members = new List<LiveDataMember>();
            foreach (var property in Properties(type))
            {
                string memberPath = path.Length == 0 ? property.Name : path + "." + property.Name;
                string declared = Name(property.PropertyType);
                bool canWrite = property.SetMethod is { IsPublic: true };
                if (LooksSecret(property.Name))
                {
                    _redacted.Add(memberPath);
                    members.Add(new(property.Name, declared, canWrite, property.PropertyType == typeof(string)
                        ? new(LiveDataKinds.Value, typeof(string).FullName, typeof(string).Assembly.GetName().Name, "")
                        : LiveDataValue.Omitted("Left empty: the name looks like it holds a secret."), Redacted: true));
                    continue;
                }
                if (DeclaredSkipReason(property.PropertyType) is { } skipped)
                {
                    members.Add(new(property.Name, declared, canWrite, LiveDataValue.Omitted(skipped)));
                    continue;
                }
                if (_watch.Elapsed > options.TimeBudget)
                {
                    members.Add(new(property.Name, declared, canWrite, Limit("Not read: the capture ran out of time.")));
                    continue;
                }
                object? current;
                try
                {
                    current = property.GetValue(value);
                }
                // The getter is the application's code: whatever it throws stays a note on this one value.
                catch (TargetInvocationException exception)
                {
                    members.Add(new(property.Name, declared, canWrite, LiveDataValue.Omitted($"(threw) {exception.InnerException?.GetType().Name ?? nameof(TargetInvocationException)}")));
                    continue;
                }
                catch (Exception exception) when (exception is ArgumentException or MemberAccessException or NotSupportedException or InvalidOperationException)
                {
                    members.Add(new(property.Name, declared, canWrite, LiveDataValue.Omitted($"(threw) {exception.GetType().Name}")));
                    continue;
                }
                members.Add(new(property.Name, declared, canWrite, Read(current, depth + 1, memberPath), TextLosesType: LosesType(property.PropertyType, current)));
            }
            bool constructible = type.IsVisible && !type.IsNested && !type.IsGenericType && !type.IsAbstract
                && (type.IsValueType || type.GetConstructor(Type.EmptyTypes) is { IsPublic: true });
            return new(LiveDataKinds.Object, Name(type), type.Assembly.GetName().Name, Members: members, CanConstruct: constructible);
        }
        finally
        {
            if (!type.IsValueType) _ancestors.Remove(value);
        }
    }

    private LiveDataValue List(IEnumerable sequence, Type type, int depth, string path)
    {
        if (IsDictionary(type)) return LiveDataValue.Omitted("Not read: dictionaries are not captured.");
        // Enumerating a query or an iterator would run the application's code; a collection only hands out what it holds.
        if (CountOf(sequence, type) is not { } count) return LiveDataValue.Omitted($"Not read: {Name(type)} is computed when enumerated, so it was not enumerated.");
        if (depth > options.MaximumDepth) return Limit($"Not read: deeper than {options.MaximumDepth} levels.");
        if (!_ancestors.Add(sequence)) return LiveDataValue.Omitted("Not read: it refers back to a list above it.");
        try
        {
            var items = new List<LiveDataValue>();
            try
            {
                foreach (object? item in sequence)
                {
                    if (items.Count == options.MaximumItems)
                    {
                        Truncated = true;
                        break;
                    }
                    items.Add(Read(item, depth + 1, path + "[" + items.Count.ToString(CultureInfo.InvariantCulture) + "]"));
                }
            }
            // A collection the application changes on another thread, or one whose enumerator is its own code.
            catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or ArgumentException)
            {
                return LiveDataValue.Omitted($"(threw) {exception.GetType().Name} while its items were read.");
            }
            bool canAdd = sequence is IList { IsFixedSize: false, IsReadOnly: false };
            return new(LiveDataKinds.List, Name(type), type.Assembly.GetName().Name, Items: items, Count: count, CanAdd: canAdd);
        }
        finally
        {
            _ancestors.Remove(sequence);
        }
    }

    /// <summary>The number of items a collection holds, or null for a sequence that has no count of its own.</summary>
    private static int? CountOf(IEnumerable sequence, Type type)
    {
        if (sequence is ICollection collection) return collection.Count;
        var counted = type.GetInterfaces().Append(type).FirstOrDefault(candidate => candidate.IsGenericType
            && candidate.GetGenericTypeDefinition() is var definition && (definition == typeof(ICollection<>) || definition == typeof(IReadOnlyCollection<>)));
        if (counted is null) return null;
        try
        {
            return counted.GetProperty("Count")?.GetValue(sequence) is int count ? count : null;
        }
        catch (TargetInvocationException)
        {
            return null;
        }
    }

    private LiveDataValue Limit(string note)
    {
        Truncated = true;
        return LiveDataValue.Omitted(note);
    }

    private LiveDataValue Text(Type type, string text, bool isEnum = false) =>
        new(LiveDataKinds.Value, Name(type), type.Assembly.GetName().Name, text.Length > options.MaximumTextLength ? text[..options.MaximumTextLength] : text, IsEnum: isEnum);

    /// <summary>Invariant text that the type's own converter reads back, or null when the value is not a plain value.</summary>
    internal static string? Scalar(object value) => value switch
    {
        string text => text,
        bool flag => flag ? "True" : "False",
        char character => character.ToString(),
        double number => number.ToString("R", CultureInfo.InvariantCulture),
        float number => number.ToString("R", CultureInfo.InvariantCulture),
        sbyte or byte or short or ushort or int or uint or long or ulong or decimal => Convert.ToString(value, CultureInfo.InvariantCulture),
        Enum member => member.ToString(),
        DateTime date => date.ToString("o", CultureInfo.InvariantCulture),
        DateTimeOffset date => date.ToString("o", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly time => time.ToString("O", CultureInfo.InvariantCulture),
        TimeSpan span => span.ToString("c", CultureInfo.InvariantCulture),
        Guid guid => guid.ToString("D"),
        Uri uri => uri.OriginalString,
        _ => null
    };

    /// <summary>The public instance properties a binding could read, the most derived of each name, in name order.</summary>
    private static IEnumerable<PropertyInfo> Properties(Type type) => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(property => property.GetIndexParameters().Length == 0 && property.GetMethod is { IsPublic: true })
        .GroupBy(property => property.Name, StringComparer.Ordinal)
        .Select(group => group.OrderBy(property => Depth(property.DeclaringType)).Last())
        .OrderBy(property => property.Name, StringComparer.Ordinal);

    private static int Depth(Type? type)
    {
        int depth = 0;
        for (; type is not null; type = type.BaseType) depth++;
        return depth;
    }

    /// <summary>
    /// Whether text read back through the declared type would not be the value: a property declared as <c>object</c>,
    /// <c>ValueType</c>, <c>Enum</c> or an interface takes text as a string or not at all. A nullable, or a base class
    /// whose converter makes the value's own type (a Brush from a colour), reads it back.
    /// </summary>
    private static bool LosesType(Type declared, object? value) =>
        value is not null && (Nullable.GetUnderlyingType(declared) ?? declared) != value.GetType()
        && (declared == typeof(object) || declared == typeof(ValueType) || declared == typeof(Enum) || declared.IsInterface);

    /// <summary>Why a property of this declared type is not read at all, before its getter would run.</summary>
    private string? DeclaredSkipReason(Type type)
    {
        if (type.IsByRefLike || type.IsPointer || type == typeof(IntPtr) || type == typeof(UIntPtr)) return "Not read: a pointer or stack-only value.";
        return SkipReason(type);
    }

    private string? SkipReason(Type type)
    {
        if (typeof(ICommand).IsAssignableFrom(type)) return "Not read: commands are never captured or run.";
        if (typeof(Delegate).IsAssignableFrom(type)) return "Not read: delegates and events are never captured.";
        if (typeof(MemberInfo).IsAssignableFrom(type) || typeof(Assembly).IsAssignableFrom(type)) return "Not read: types and reflection objects are not data.";
        if (typeof(System.IO.Stream).IsAssignableFrom(type) || typeof(System.IO.TextReader).IsAssignableFrom(type) || typeof(System.IO.TextWriter).IsAssignableFrom(type)) return "Not read: streams are not captured.";
        if (typeof(Task).IsAssignableFrom(type) || typeof(IAsyncResult).IsAssignableFrom(type) || type == typeof(ValueTask)
            || type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ValueTask<>)) return "Not read: tasks are not captured.";
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Lazy<>)) return "Not read: reading a lazy value would create it.";
        if (typeof(Exception).IsAssignableFrom(type)) return "Not read: exceptions are not captured.";
        if (type == typeof(CancellationToken) || typeof(WaitHandle).IsAssignableFrom(type) || type == typeof(Thread) || typeof(SynchronizationContext).IsAssignableFrom(type))
            return "Not read: threading objects are not data.";
        if (typeof(IEnumerator).IsAssignableFrom(type) && !typeof(IEnumerable).IsAssignableFrom(type)) return "Not read: an enumerator would be advanced by reading it.";
        return options.SkipType?.Invoke(type);
    }

    private static bool IsDictionary(Type type) => typeof(IDictionary).IsAssignableFrom(type) || type.GetInterfaces().Append(type).Any(candidate =>
        candidate.IsGenericType && candidate.GetGenericTypeDefinition() is var definition && (definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>)));

    /// <summary>The runtime and its libraries: their objects hold no application data worth keeping as preview data.</summary>
    internal static bool IsFramework(Assembly assembly)
    {
        string name = assembly.GetName().Name ?? "";
        return name is "mscorlib" or "netstandard" or "System" or "WindowsBase" or "PresentationCore" or "PresentationFramework"
            || name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("Microsoft.", StringComparison.Ordinal)
            || name.StartsWith("PresentationFramework.", StringComparison.Ordinal) || name.StartsWith("Windows.", StringComparison.Ordinal);
    }

    /// <summary>A type's name as C# writes it, with its namespace: <c>System.Collections.Generic.List&lt;Shop.Order&gt;</c>.</summary>
    internal static string Name(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } inner) return Name(inner) + "?";
        if (type.IsArray) return Name(type.GetElementType()!) + "[]";
        if (!type.IsGenericType) return type.FullName ?? type.Name;
        string definition = type.GetGenericTypeDefinition().FullName ?? type.Name;
        int tick = definition.IndexOf('`', StringComparison.Ordinal);
        return (tick < 0 ? definition : definition[..tick]) + "<" + string.Join(", ", type.GetGenericArguments().Select(Name)) + ">";
    }
}
