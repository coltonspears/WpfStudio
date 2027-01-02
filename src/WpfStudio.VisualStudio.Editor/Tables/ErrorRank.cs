namespace Microsoft.VisualStudio.Shell.TableManager
{
    /// <summary>
    /// The step of a compiler that found an error.
    /// </summary>
    public enum ErrorRank
    {
        Lexical = 0,
        Syntactic = 100,
        Declaration = 200,
        Semantic = 300,
        Emit = 400,
        PostBuild = 500,
        Other = int.MaxValue
    }
}
