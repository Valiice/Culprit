using System.Runtime.InteropServices;

namespace Culprit;

internal static partial class ThreadNames
{
    private const uint QueryLimitedInformation = 0x0800;

    public static long CurrentId => GetCurrentThreadId();

    // .NET passes Thread.Name to Windows as the thread description, so this reads managed names too.
    public static string? Describe(long threadId)
    {
        var handle = OpenThread(QueryLimitedInformation, false, (uint)threadId);
        if (handle == 0)
        {
            return null;
        }

        try
        {
            if (GetThreadDescription(handle, out var text) < 0 || text == 0)
            {
                return null;
            }

            var description = Marshal.PtrToStringUni(text);
            LocalFree(text);
            return description;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("kernel32.dll")]
    private static partial nint OpenThread(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint threadId);

    [LibraryImport("kernel32.dll")]
    private static partial int GetThreadDescription(nint thread, out nint description);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
