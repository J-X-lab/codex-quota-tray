using System.Runtime.InteropServices;
using System.Text;

namespace CodexQuota.Codex;

// Discover only the registered package of the current user. No filesystem scans or shell commands.
internal static class DesktopRuntime
{
    private const string Family = "OpenAI.Codex_2p2nqsd0c76g0";
    private const int InsufficientBuffer = 122;

    internal static string? TryFind()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10)) return null;
        uint count = 0, size = 0;
        if (GetPackagesByPackageFamily(Family, ref count, null, ref size, IntPtr.Zero) != InsufficientBuffer
            || count is 0 or > 64 || size is 0 or > 32768) return null;
        var names = new IntPtr[count];
        var buffer = Marshal.AllocHGlobal((int)size * sizeof(char));
        try
        {
            if (GetPackagesByPackageFamily(Family, ref count, names, ref size, buffer) != 0)
                return null;
            var packages = names.Select(p => Marshal.PtrToStringUni(p))
                .Where(n => n != null && n.StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(n => Version.TryParse(n!.Split('_')[1], out var v) ? v : null);
            foreach (var name in packages)
            {
                var path = new StringBuilder(32768);
                var length = (uint)path.Capacity;
                if (GetPackagePathByFullName(name!, ref length, path) != 0) continue;
                var candidate = Path.Combine(path.ToString(), "app", "resources", "codex.exe");
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetPackagesByPackageFamily(string family, ref uint count,
        [Out] IntPtr[]? names, ref uint length, IntPtr buffer);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetPackagePathByFullName(string name, ref uint length, StringBuilder path);
}
