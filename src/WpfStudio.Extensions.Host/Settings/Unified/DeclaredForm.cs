using System.Globalization;
using System.Text.Json;
using WpfStudio.Extensibility.Contributions.Settings;
using WpfStudio.Extensions.Settings;

namespace WpfStudio.Extensions.Host.Settings.Unified;

/// <summary>
/// The page for settings that a file describes, with what the user has changed on it so far.
/// </summary>
/// <param name="category">The settings.</param>
/// <param name="store">Their values.</param>
internal sealed class DeclaredForm(DeclaredCategory category, IUnifiedStore store)
{
    private readonly Dictionary<string, string> _changes = [];

    /// <summary>
    /// What the user has changed: the values as JSON by the names of their settings.
    /// </summary>
    public IReadOnlyDictionary<string, string> Changes => _changes;

    /// <summary>
    /// Makes what is shown.
    /// </summary>
    public SettingsForm Make() => new([new SettingsGroup(category.Title, [.. category.Settings.Where(setting => setting.Kind != SettingKind.Other).Select(Show)])]);

    private Setting Show(DeclaredSetting setting)
    {
        var value = new DraftValue(setting, this);

        return setting switch
        {
            { Kind: SettingKind.Switch } => new SwitchSetting(value),
            { Choices.Count: > 0 }       => new ChoiceSetting(value, [.. setting.Choices.Select(choice => choice.Title)]),
            _                            => new TextSetting(value)
        };
    }

    private string ValueOf(DeclaredSetting setting) => _changes.GetValueOrDefault(setting.Id) ?? store.Find(setting.Id) ?? setting.Default;

    private sealed class DraftValue(DeclaredSetting setting, DeclaredForm form) : ISettingValue
    {
        public string Name => setting.Title;

        public string Detail => setting.Detail;

        public bool CanChange => true;

        public string Text
        {
            get
            {
                var json = form.ValueOf(setting);

                return setting.Choices.FirstOrDefault(choice => choice.Value == json)?.Title ?? Plain(json);
            }
        }

        public string TrySet(string text)
        {
            var json = setting.Choices.FirstOrDefault(choice => choice.Title == text)?.Value ?? JsonOf(text);
            var problem = SettingValues.ProblemOf(setting, json);
            if (problem.Length == 0)
            {
                form._changes[setting.Id] = json;
            }

            return problem;
        }

        private static string Plain(string json)
        {
            using var value = JsonDocument.Parse(json);

            return value.RootElement.ToString();
        }

        private string JsonOf(string text) => setting.Kind switch
        {
            SettingKind.Switch                      => bool.TryParse(text, out var isOn) && isOn ? "true" : "false",
            SettingKind.Whole or SettingKind.Number => double.TryParse(text, CultureInfo.CurrentCulture, out var number) ? SettingValues.Write(number) : SettingValues.Write(text),
            _                                       => SettingValues.Write(text)
        };
    }
}
