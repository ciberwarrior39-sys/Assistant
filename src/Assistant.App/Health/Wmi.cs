using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;
using Assistant.Core.Diagnostics;

namespace Assistant.App.Health;

/// <summary>One WMI question through Windows' own scripting objects (COM), so no package is needed.</summary>
static class Wmi
{
    /// <summary>The named properties of each result; null when it couldn't be read. Can block: call it off the UI thread.</summary>
    public static List<Dictionary<string, object?>>? Query(string scope, string wql, params string[] properties)
    {
        try
        {
            if (Type.GetTypeFromProgID("WbemScripting.SWbemLocator") is not { } type) return null;
            dynamic locator = Activator.CreateInstance(type)!;
            dynamic services = locator.ConnectServer(".", scope);
            dynamic results = services.ExecQuery(wql);
            var rows = new List<Dictionary<string, object?>>();
            foreach (dynamic item in results)
            {
                var row = new Dictionary<string, object?>();
                foreach (string property in properties)
                {
                    object? value = item.Properties_.Item(property).Value;
                    row[property] = value is DBNull ? null : value;
                }
                rows.Add(row);
                Marshal.ReleaseComObject(item);
            }
            Marshal.ReleaseComObject(results);
            Marshal.ReleaseComObject(services);
            Marshal.ReleaseComObject(locator);
            return rows;
        }
        // "Access denied" and "no such class" arrive here too, some only while the results are walked.
        catch (Exception ex) when (ex is COMException or InvalidCastException or RuntimeBinderException or UnauthorizedAccessException or InvalidOperationException)
        {
            DiagnosticLog.Info($"WMI query in {scope} failed: {ex.GetType().Name} 0x{ex.HResult:X8}");
            return null;
        }
    }
}
