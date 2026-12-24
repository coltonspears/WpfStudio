using System.Diagnostics.CodeAnalysis;
using System.Windows;

namespace WpfStudio.PreviewFixture;

/// <summary>A dictionary class of the project's own, as solutions write to share or switch themes.</summary>
[SuppressMessage("Design", "CA1010", Justification = "A WPF resource dictionary is not a generic collection.")]
public sealed class FixtureDictionary : ResourceDictionary;
