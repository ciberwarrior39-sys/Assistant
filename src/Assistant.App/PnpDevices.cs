using System.Runtime.InteropServices;
using Assistant.Core.Trouble;

namespace Assistant.App;

/// <summary>The hardware of one class (or all of it) that's connected now, with Windows' problem code (cfgmgr32, no administrator rights).</summary>
static class PnpDevices
{
    public const string Camera = "{ca3e7ab9-b4c3-4ae6-8251-579ef933890f}";
    public const string Image = "{6bdd1fc6-810f-11d0-bec7-08002be2092f}"; // older webcams, but scanners too
    public const string Display = "{4d36e968-e325-11ce-bfc1-08002be10318}";
    public const string Media = "{4d36e96c-e325-11ce-bfc1-08002be10318}";

    const uint FilterClass = 0x200, FilterPresent = 0x100;
    const int Success = 0, BufferSmall = 0x1A;
    const uint HasProblem = 0x400;
    const uint DeviceDescription = 1, Service = 5, FriendlyName = 0x0D; // CM_DRP_*

    /// <summary>Null when Windows wouldn't say. With <paramref name="service"/>, only devices run by that driver.</summary>
    public static List<PnpDevice>? OfClass(string? classGuid, string? service = null)
    {
        uint filter = classGuid is null ? FilterPresent : FilterClass | FilterPresent; // null: every class
        char[] ids;
        int result;
        do
        {
            if (CM_Get_Device_ID_List_Size(out uint length, classGuid, filter) != Success) return null;
            ids = new char[Math.Max(1, length)];
            result = CM_Get_Device_ID_List(classGuid, ids, (uint)ids.Length, filter);
        }
        while (result == BufferSmall); // a device arrived between the two calls
        if (result != Success) return null;

        var devices = new List<PnpDevice>();
        foreach (string id in new string(ids).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (CM_Locate_DevNode(out uint node, id, 0) != Success) continue; // gone meanwhile
            if (service is not null && !string.Equals(Property(node, Service), service, StringComparison.OrdinalIgnoreCase)) continue;
            if (CM_Get_DevNode_Status(out uint status, out uint problem, node, 0) != Success) continue;
            string name = Property(node, FriendlyName) ?? Property(node, DeviceDescription) ?? "?";
            devices.Add(new PnpDevice(name, (status & HasProblem) != 0 ? (int)problem : 0));
        }
        return devices;
    }

    static string? Property(uint node, uint property)
    {
        var buffer = new byte[1024]; // device names and service names are far shorter
        uint length = (uint)buffer.Length;
        if (CM_Get_DevNode_Registry_Property(node, property, IntPtr.Zero, buffer, ref length, 0) != Success) return null;
        string value = System.Text.Encoding.Unicode.GetString(buffer, 0, (int)length).TrimEnd('\0');
        return value.Length == 0 ? null : value;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_List_SizeW")]
    static extern int CM_Get_Device_ID_List_Size(out uint length, string? filter, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_ListW")]
    static extern int CM_Get_Device_ID_List(string? filter, [Out] char[] buffer, uint length, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW")]
    static extern int CM_Locate_DevNode(out uint node, string id, uint flags);

    [DllImport("cfgmgr32.dll")]
    static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_DevNode_Registry_PropertyW")]
    static extern int CM_Get_DevNode_Registry_Property(uint node, uint property, IntPtr type, [Out] byte[] buffer, ref uint length, uint flags);
}
