using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio;

/// <summary>
/// Turns the results of older interfaces into exceptions.
/// </summary>
public static class ErrorHandler
{
    public static bool Succeeded(int hr)
    {
        return hr >= 0;
    }

    public static bool Failed(int hr)
    {
        return hr < 0;
    }

    public static int ThrowOnFailure(int hr)
    {
        return ThrowOnFailure(hr, null);
    }

    public static int ThrowOnFailure(int hr, params int[] expectedHRFailure)
    {
        if (Failed(hr) && (expectedHRFailure is null || Array.IndexOf(expectedHRFailure, hr) < 0))
        {
            Marshal.ThrowExceptionForHR(hr);
        }

        return hr;
    }

    public static bool IsCriticalException(Exception ex)
    {
        return ex is NullReferenceException or StackOverflowException or OutOfMemoryException or AccessViolationException;
    }

    public static bool ContainsCriticalException(AggregateException ex)
    {
        foreach (var inner in ex.InnerExceptions)
        {
            if (IsCriticalException(inner) || (inner is AggregateException nested && ContainsCriticalException(nested)))
            {
                return true;
            }
        }

        return false;
    }

    public static int CallWithCOMConvention(Action method)
    {
        try
        {
            method();
            return VSConstants.S_OK;
        }
        catch (Exception ex) when (!IsCriticalException(ex))
        {
            return Marshal.GetHRForException(ex);
        }
    }
}
