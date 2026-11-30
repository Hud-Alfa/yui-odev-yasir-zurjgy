using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace PaySync.IntegrationTests;

// Runs the built Api as a child process on an OS-assigned port (port 0), so parallel
// runs cannot collide. The real port is read from Kestrel's startup log.
internal sealed class ApiProcess : IDisposable
{
    private readonly Process _process;
    private readonly ConcurrentQueue<string> _output;

    private ApiProcess(Process process, Uri baseAddress, ConcurrentQueue<string> output)
    {
        _process = process;
        _output = output;
        BaseAddress = baseAddress;
    }

    public Uri BaseAddress { get; }

    public int Id => _process.Id;

    /// <summary>Everything the Api has written to stdout and stderr so far.</summary>
    public string Output => string.Join(Environment.NewLine, _output);

    public static async Task<ApiProcess> StartAsync(string? connectionString, CancellationToken ct)
    {
        var dll = ApiDllPath();
        var info = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            // appsettings.json is resolved from the content root, which defaults to the cwd.
            WorkingDirectory = Path.GetDirectoryName(dll)!,
        };
        info.ArgumentList.Add(dll);
        info.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        info.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        // Logs the end of each request, which is how tests know that a request is over.
        info.Environment["Logging__LogLevel__Microsoft.AspNetCore.Hosting.Diagnostics"] = "Information";
        info.Environment.Remove("ConnectionStrings__PaySync");
        if (connectionString is not null)
        {
            info.Environment["ConnectionStrings__PaySync"] = connectionString;
        }

        var output = new ConcurrentQueue<string>();
        var started = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        var contentRoot = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            output.Enqueue(e.Data ?? "");
            var match = e.Data is null ? null : Regex.Match(e.Data, @"Now listening on:\s*(http://\S+)");
            if (match?.Success == true)
            {
                started.TrySetResult(new Uri(match.Groups[1].Value));
            }

            var root = e.Data is null ? null : Regex.Match(e.Data, @"Content root path:\s*(.+)");
            if (root?.Success == true)
            {
                contentRoot.TrySetResult(root.Groups[1].Value.Trim());
            }
        };
        // Keep draining stderr so a full pipe cannot block the child.
        process.ErrorDataReceived += (_, e) => output.Enqueue(e.Data ?? "");
        process.Exited += (_, _) =>
        {
            var error = new InvalidOperationException("Api exited before it started up.");
            started.TrySetException(error);
            contentRoot.TrySetException(error);
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            var address = await started.Task.WaitAsync(ct);

            // Proves appsettings.json sits in the content root the Api actually uses.
            var actualRoot = await contentRoot.Task.WaitAsync(ct);
            var expectedRoot = Path.GetDirectoryName(dll)!;
            if (!Path.TrimEndingDirectorySeparator(actualRoot).Equals(expectedRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Unexpected content root '{actualRoot}', expected '{expectedRoot}'.");
            }

            return new ApiProcess(process, address, output);
        }
        catch
        {
            Kill(process);
            process.Dispose();
            throw;
        }
    }

    // The project reference only orders the build (ReferenceOutputAssembly=false); the Api
    // runs from its own output folder, same configuration and TFM as this test assembly.
    private static string ApiDllPath()
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var framework = output.Name;
        var configuration = output.Parent!.Name;
        var root = output.Parent.Parent!.Parent!.Parent!.Parent!.FullName;
        var path = Path.Combine(root, "src", "PaySync.Api", "bin", configuration, framework, "PaySync.Api.dll");

        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Api build output not found.", path);
        }

        AssertOutputIsFresh(Path.Combine(root, "src"), configuration, framework);
        return path;
    }

    // Guards `dotnet test --no-build`: every src project must have an output dll at least as
    // new as its sources. Checked per project because the Api dll is not rewritten when only
    // a referenced project changes. Edits to Directory.*.props and .editorconfig are not seen.
    private static void AssertOutputIsFresh(string src, string configuration, string framework)
    {
        foreach (var dir in Directory.GetDirectories(src))
        {
            var name = Path.GetFileName(dir);
            var dll = Path.Combine(dir, "bin", configuration, framework, name + ".dll");
            var sources = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                .Where(f => !f.StartsWith(Path.Combine(dir, "bin") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    && !f.StartsWith(Path.Combine(dir, "obj") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            var newest = sources.Select(File.GetLastWriteTimeUtc).DefaultIfEmpty().Max();

            if (!File.Exists(dll) || File.GetLastWriteTimeUtc(dll) < newest)
            {
                throw new InvalidOperationException($"{name} output is older than its sources; rebuild before running with --no-build.");
            }
        }
    }

    public void Dispose()
    {
        try
        {
            Kill(_process);
        }
        finally
        {
            _process.Dispose();
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Already gone.
            return;
        }

        if (!process.WaitForExit(TimeSpan.FromSeconds(10)))
        {
            throw new InvalidOperationException($"Api process {process.Id} did not exit after it was killed.");
        }
    }
}
