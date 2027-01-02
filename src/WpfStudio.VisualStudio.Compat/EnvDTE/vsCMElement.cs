namespace EnvDTE;

/// <summary>
/// What kind of class or member it is.
/// </summary>
public enum vsCMElement
{
    vsCMElementOther = 0,
    vsCMElementClass = 1,
    vsCMElementFunction = 2,
    vsCMElementVariable = 3,
    vsCMElementProperty = 4,
    vsCMElementNamespace = 5,
    vsCMElementParameter = 6,
    vsCMElementAttribute = 7,
    vsCMElementInterface = 8,
    vsCMElementDelegate = 9,
    vsCMElementEnum = 10,
    vsCMElementStruct = 11
}
