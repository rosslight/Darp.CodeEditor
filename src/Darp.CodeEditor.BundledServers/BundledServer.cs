using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace Darp.CodeEditor.BundledServers;

/// <summary>
/// Starts language servers that are JavaScript bundles, each in a process of the QuickJS host from Darp.QuickJs.Native,
/// so that the app's users need nothing installed. The JSON and YAML servers of Darp.CodeEditor are such bundles, and an
/// app ships its own with a <c>BundledServer</c> item in its project.
/// </summary>
public static partial class BundledServer
{
    private static readonly string s_helpers = Path.Combine(AppContext.BaseDirectory, "helpers");

    /// <summary>
    /// How to start the bundle <c>helpers/&lt;name&gt;/server.js</c> next to the app on the host for this machine in
    /// <c>helpers/quickjs/</c>. Add what the server needs, such as its initialization options:
    /// <c>new LanguageServer(BundledServer.Options("my-server") with { InitializationOptions = … })</c>.
    /// </summary>
    /// <param name="name">
    /// The bundle's folder, which the <c>Name</c> of its <c>BundledServer</c> item names, such as <c>my-server</c>.
    /// When the folder or the host is missing, the server's start fails and names the path.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is no folder name on every system, such as one with a <c>/</c> or a device of Windows, or is
    /// <c>quickjs</c>, the host's folder. The <c>BundledServer</c> item takes the same names.
    /// </exception>
    public static LanguageServerOptions Options(string name)
    {
        if (NoBundleName().IsMatch(name))
            throw new ArgumentException(
                $"A bundle's name is the name of its folder in helpers/, other than quickjs: '{name}'.",
                nameof(name)
            );
        return new LanguageServerOptions
        {
            FileName = HostPath(),
            Arguments = [Path.Combine(s_helpers, name, "server.js")],
        };
    }

    /// <summary>
    /// What a bundle's name can't be: empty, the host's folder, a name with a character that file names can't have on
    /// some system, one that ends in a dot or a space, such as <c>..</c>, or a device of Windows, such as <c>CON</c> or
    /// <c>nul.json</c>. The <c>BundledServer</c> item's targets have the same pattern.
    /// </summary>
    [GeneratedRegex(@"(?i)^(quickjs)?$|[/\\:*?""<>|\p{Cc}]|^(con|prn|aux|nul|com[1-9¹²³]|lpt[1-9¹²³])(\..*)?$|[. ]$")]
    private static partial Regex NoBundleName();

    /// <summary>
    /// The host for this machine in <c>helpers/quickjs/&lt;rid&gt;/</c> next to the app, where the package puts the host of
    /// each runtime, with a runtime identifier or without. Where it is missing, the server's start fails and names the
    /// path.
    /// </summary>
    internal static string HostPath()
    {
        string executable = OperatingSystem.IsWindows() ? "darp-quickjs.exe" : "darp-quickjs";
        string path = Path.Combine(s_helpers, "quickjs", RuntimeIdentifier(), executable);
        if (!OperatingSystem.IsWindows())
            MakeExecutable(path);
        return path;
    }

    /// <summary>The runtime identifier of this machine, as the package names the folders of its hosts.</summary>
    private static string RuntimeIdentifier()
    {
        string platform =
            OperatingSystem.IsWindows() ? "win"
            : OperatingSystem.IsMacOS() ? "osx"
            : "linux";
        return $"{platform}-{RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}";
    }

    /// <summary>
    /// Gives the host its execute bit for those who may read it. Windows has none, so an app published there for Linux
    /// or macOS gets the host without it. Where the app's files can't be changed, the server's start fails and says why.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private static void MakeExecutable(string path)
    {
        try
        {
            UnixFileMode mode = File.GetUnixFileMode(path);
            UnixFileMode execute =
                (mode.HasFlag(UnixFileMode.UserRead) ? UnixFileMode.UserExecute : 0)
                | (mode.HasFlag(UnixFileMode.GroupRead) ? UnixFileMode.GroupExecute : 0)
                | (mode.HasFlag(UnixFileMode.OtherRead) ? UnixFileMode.OtherExecute : 0);
            if ((mode & execute) != execute)
                File.SetUnixFileMode(path, mode | execute);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
