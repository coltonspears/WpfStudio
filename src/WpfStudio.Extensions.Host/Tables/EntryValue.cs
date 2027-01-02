namespace WpfStudio.Extensions.Host.Tables;

/// <summary>
/// Reads a value of an entry.
/// </summary>
/// <param name="key">The value's name.</param>
/// <param name="value">The value.</param>
/// <returns>Whether the entry has it.</returns>
internal delegate bool EntryValue(string key, out object? value);
