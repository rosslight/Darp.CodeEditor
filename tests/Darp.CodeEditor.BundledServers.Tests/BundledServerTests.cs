using System.Runtime.Versioning;
using Darp.CodeEditor.Json;

namespace Darp.CodeEditor.BundledServers.Tests;

/// <summary>The tests that change the host's file, alone: the other tests' servers start it.</summary>
[CollectionDefinition(nameof(HostFileCollection), DisableParallelization = true)]
public sealed class HostFileCollection;

[Collection(nameof(HostFileCollection))]
public sealed class BundledServerTests
{
    private const UnixFileMode Execute =
        UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    /// <summary>As an app that was published on Windows for Linux or macOS: Windows has no execute bit.</summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Starts_a_host_that_lost_its_execute_bit()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no execute bit.");
        string host = BundledServer.HostPath();
        UnixFileMode mode = File.GetUnixFileMode(host);
        try
        {
            File.SetUnixFileMode(host, mode & ~Execute);
            await using LanguageServer server = JsonLanguageServer.Create();

            await server.StartAsync(TestContext.Current.CancellationToken);

            (File.GetUnixFileMode(host) & Execute).ShouldBe(Execute);
        }
        finally
        {
            File.SetUnixFileMode(host, mode);
        }
    }
}
