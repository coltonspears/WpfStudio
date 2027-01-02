namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Describes an extension in the About window.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class InstalledProductRegistrationAttribute : RegistrationAttribute
{
    public InstalledProductRegistrationAttribute(string productName, string productDetails, string productId)
    {
        ProductName = productName;
        ProductDetails = productDetails;
        ProductId = productId;
    }

    public InstalledProductRegistrationAttribute(string productName, string productDetails, string productId, int iconResourceID)
    {
        ProductName = productName;
        ProductDetails = productDetails;
        ProductId = productId;
        IconResourceID = iconResourceID;
    }

    public string ProductName { get; }

    public string ProductDetails { get; }

    public string ProductId { get; }

    public int IconResourceID { get; set; }

    public string LanguageIndependentName { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}
