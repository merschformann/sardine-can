using System;
using System.IO;

namespace SC.Core.Toolbox
{
    /// <summary>
    /// Locates the bundled qhull executables (qhalf, qconvex).
    /// </summary>
    public static class QHull
    {
        /// <summary>
        /// Returns the path of the given qhull executable next to the application. On Linux / macOS, the file is made executable if necessary
        /// (the permission gets lost e.g. when the files are distributed via NuGet).
        /// </summary>
        /// <param name="name">The name of the executable without extension (e.g. "qhalf").</param>
        /// <param name="isLinux">Whether to use the Linux binary (otherwise the Windows one).</param>
        public static string GetExecutable(string name, bool isLinux)
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, isLinux ? name : name + ".exe");
            if (isLinux && !OperatingSystem.IsWindows() && File.Exists(path))
            {
                try
                {
                    UnixFileMode mode = File.GetUnixFileMode(path);
                    if (!mode.HasFlag(UnixFileMode.UserExecute))
                        File.SetUnixFileMode(path, mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
                }
                catch (Exception)
                {
                    // Not allowed to change the permissions - starting the process reports the problem
                }
            }
            return path;
        }
    }
}
