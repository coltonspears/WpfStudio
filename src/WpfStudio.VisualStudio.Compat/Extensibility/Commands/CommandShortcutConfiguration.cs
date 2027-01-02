namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// A shortcut of a command.
/// </summary>
public sealed record CommandShortcutConfiguration
{
    public CommandShortcutConfiguration(ModifierKey mod1, Key key1)
    {
        Mod1 = mod1;
        Key1 = key1;
    }

    public CommandShortcutConfiguration(ModifierKey mod1, Key key1, Guid activationConstraint)
        : this(mod1, key1)
    {
        ActivationConstraint = activationConstraint;
    }

    public CommandShortcutConfiguration(ModifierKey mod1, Key key1, ModifierKey mod2, Key key2)
        : this(mod1, key1)
    {
        Mod2 = mod2;
        Key2 = key2;
    }

    public CommandShortcutConfiguration(ModifierKey mod1, Key key1, ModifierKey mod2, Key key2, Guid activationConstraint)
        : this(mod1, key1, mod2, key2)
    {
        ActivationConstraint = activationConstraint;
    }

    public ModifierKey Mod1 { get; }

    public Key Key1 { get; }

    public ModifierKey? Mod2 { get; }

    public Key? Key2 { get; }

    public Guid? ActivationConstraint { get; }
}
