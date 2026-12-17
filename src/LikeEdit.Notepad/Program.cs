using LikeEdit.Core;
using System.Reflection;

namespace LikeEdit.Notepad;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        try
        {
            var launch = LaunchArguments.Parse(args);
            if (launch.Mode == LaunchMode.Help)
            {
                MessageBox.Show(LaunchArguments.Usage("LikeEdit.Notepad.exe"), "LikeEdit Notepad — command line", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            if (launch.Mode == LaunchMode.Version)
            {
                string version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "unknown";
                MessageBox.Show("LikeEdit Notepad " + version, "LikeEdit Notepad", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            if (launch.Mode == LaunchMode.Compare)
            {
                _ = LaunchArguments.GetComparisonKind(launch.Paths[0], launch.Paths[1]);
                Application.Run(new ComparisonForm(launch.Paths[0], launch.Paths[1]));
            }
            else Application.Run(new NotepadForm(launch.Paths.ToArray()));
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            MessageBox.Show(ex.Message + "\n\n" + LaunchArguments.Usage("LikeEdit.Notepad.exe"), "LikeEdit Notepad — cannot open", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }
    }
}
