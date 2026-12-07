using System.Diagnostics;
using System.Text.Json.Nodes;
using Norland.ModLoader.Applying;
using Norland.ModLoader.Building;
using Norland.ModLoader.Diagnostics;
using Norland.ModLoader.Loading;
using Norland.ModLoader.Model;
using Norland.ModLoader.Native;
using Norland.ModLoader.Ordering;
using Norland.ModLoader.Patching;
using Norland.ModLoader.Validation;

namespace Norland.ModLoader.Cli;

internal static class SelfTest
{
    public static int Run()
    {
        var tests = new (string Name, Action Body)[]
        {
            ("json with trailing commas", JsonWithTrailingCommas),
            ("json patch operations", JsonPatchOperations),
            ("load order follows loadAfter", LoadOrderFollowsConstraints),
            ("missing dependency is reported", MissingDependencyIsReported),
            ("build produces patched files", BuildProducesPatchedFiles),
            ("apply and restore roundtrip", ApplyAndRestoreRoundtrip),
            ("hook counts calls and captures arguments", HookCountsCallsAndArguments),
        };

        int failed = 0;

        foreach (var test in tests)
        {
            try
            {
                test.Body();
                Console.WriteLine($"pass  {test.Name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"FAIL  {test.Name}: {ex.Message}");
                Console.WriteLine(ex.StackTrace);
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{tests.Length - failed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void JsonWithTrailingCommas()
    {
        JsonNode node = JsonFiles.ParseNode("{\n  \"a\": 1,\n  \"b\": [1, 2,],\n}");
        Check(node["a"]?.GetValue<int>() == 1, "value a");
        Check(node["b"] is JsonArray array && array.Count == 2, "array b");
    }

    private static void JsonPatchOperations()
    {
        JsonNode root = JsonFiles.ParseNode(
            "{\"cost\":{\"ale\":2,\"beer\":1},\"actor\":{\"panic_run\":1.4}}");

        var document = new PatchDocument
        {
            File = "test.json",
            Ops =
            {
                new PatchOperation { Op = "replace", Path = "/cost/ale", Value = 5 },
                new PatchOperation { Op = "add", Path = "/cost/cider", Value = 2.5 },
                new PatchOperation { Op = "test", Path = "/actor/panic_run", Value = 1.4 },
                new PatchOperation
                {
                    Op = "merge",
                    Path = "/actor",
                    Value = JsonFiles.ParseNode("{\"panic_run\":2.0,\"bravery\":10}"),
                },
            },
        };

        var diagnostics = new DiagnosticBag();
        bool ok = PatchApplier.Apply(root, document, "selftest", diagnostics);

        Check(ok, "patch applied");
        Check(root["cost"]!["ale"]!.GetValue<int>() == 5, "ale replaced");
        Check(root["cost"]!["cider"]!.GetValue<double>() == 2.5, "cider added");
        Check(root["actor"]!["panic_run"]!.GetValue<double>() == 2.0, "merged value");
        Check(root["actor"]!["bravery"]!.GetValue<int>() == 10, "merged key");
    }

    private static void LoadOrderFollowsConstraints()
    {
        string root = FixtureRoot();
        var diagnostics = new DiagnosticBag();
        var mods = ModDiscovery.Discover(Path.Combine(root, "mods"), diagnostics);
        var byId = mods.ToDictionary(m => m.Id, m => m, StringComparer.OrdinalIgnoreCase);

        var order = LoadOrder.Resolve(new[] { "beta", "alpha" }, byId, diagnostics);

        Check(order.Count == 2, "two mods");
        Check(order[0].Id == "alpha", "alpha first");
        Check(order[1].Id == "beta", "beta second");
    }

    private static void MissingDependencyIsReported()
    {
        string root = FixtureRoot();
        var diagnostics = new DiagnosticBag();
        var mods = ModDiscovery.Discover(Path.Combine(root, "mods"), diagnostics);
        var byId = mods.ToDictionary(m => m.Id, m => m, StringComparer.OrdinalIgnoreCase);

        var order = LoadOrder.Resolve(new[] { "broken" }, byId, diagnostics);
        ModValidator.Validate(order, mods, "0.0.0", strictGameVersion: false, diagnostics);

        Check(diagnostics.Items.Any(d => d.Code == "DEP_MISSING"), "dependency error");
    }

    private static void BuildProducesPatchedFiles()
    {
        string root = FixtureRoot();
        string output = Path.Combine(Path.GetTempPath(), "norland_modloader_test_" + Guid.NewGuid().ToString("N"));

        try
        {
            var diagnostics = new DiagnosticBag();
            var builder = new ContentBuilder(
                new BuildOptions
                {
                    GameDirectory = Path.Combine(root, "game"),
                    ModsDirectory = Path.Combine(root, "mods"),
                    OutputDirectory = output,
                    ConfigPath = Path.Combine(root, "mods_config.json"),
                    GameVersion = "0.6157.10308.0",
                },
                diagnostics);

            BuildResult? result = builder.Build();
            Check(result is not null, "build succeeded");

            string file = Path.Combine(output, "gameplay_variables.json");
            Check(File.Exists(file), "output file exists");

            JsonNode node = JsonFiles.ParseNode(File.ReadAllText(file));
            Check(node["production_cost"]!["ale"]!.GetValue<int>() == 5, "patched value");
            Check(node["production_cost"]!["cider"]!.GetValue<double>() == 2.5, "added value");
            Check(node["actor"]!["panic_run"]!.GetValue<double>() == 1.4, "untouched value");

            Check(File.Exists(Path.Combine(output, "manifest.json")), "manifest exists");
        }
        finally
        {
            if (Directory.Exists(output))
            {
                Directory.Delete(output, recursive: true);
            }
        }
    }

    private static void ApplyAndRestoreRoundtrip()
    {
        string root = FixtureRoot();
        string work = Path.Combine(Path.GetTempPath(), "norland_apply_" + Guid.NewGuid().ToString("N"));
        string game = Path.Combine(work, "game");
        string output = Path.Combine(work, "build");

        try
        {
            CopyDirectory(Path.Combine(root, "game"), game);
            string target = Path.Combine(game, "gameplay_variables.json");
            byte[] original = File.ReadAllBytes(target);

            var buildDiagnostics = new DiagnosticBag();
            var builder = new ContentBuilder(
                new BuildOptions
                {
                    GameDirectory = game,
                    ModsDirectory = Path.Combine(root, "mods"),
                    OutputDirectory = output,
                    ConfigPath = Path.Combine(root, "mods_config.json"),
                    GameVersion = "0.6157.10308.0",
                },
                buildDiagnostics);

            Check(builder.Build() is not null, "build succeeded");

            var applyDiagnostics = new DiagnosticBag();
            var service = new ApplyService(game, applyDiagnostics);
            Check(service.Apply(output) is not null, "apply succeeded");

            JsonNode patched = JsonFiles.ParseNode(File.ReadAllText(target));
            Check(patched["production_cost"]!["ale"]!.GetValue<int>() == 5, "value applied");

            Check(service.Apply(output) is null, "second apply refused");
            Check(
                applyDiagnostics.Items.Any(d => d.Code == "RESTORE_REQUIRED"),
                "restore required error");

            var restoreDiagnostics = new DiagnosticBag();
            var restorer = new ApplyService(game, restoreDiagnostics);
            Check(restorer.Restore() is not null, "restore succeeded");
            Check(original.SequenceEqual(File.ReadAllBytes(target)), "original bytes restored");
            Check(!Directory.Exists(Path.Combine(game, "_mod_backup")), "backup removed");
        }
        finally
        {
            if (Directory.Exists(work))
            {
                Directory.Delete(work, recursive: true);
            }
        }
    }

    private static void HookCountsCallsAndArguments()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new InvalidOperationException("the native hook test needs Windows");
        }

        using Probe probe = Probe.Start();

        using (RemoteProcess process = RemoteProcess.Open(probe.Pid))
        {
            CheckHook(process, probe, entry: false);
            CheckHook(process, probe, entry: true);
            Check(!process.HasExited, "probe is still running after both hooks");
        }
    }

    private static void CheckHook(RemoteProcess process, Probe probe, bool entry)
    {
        string mode = entry ? "entry detour" : "direct call";
        using HookSession session = entry
            ? HookSession.InstallEntryAt(process, probe.Target)
            : HookSession.InstallAt(process, probe.Site, probe.Target);

        Thread.Sleep(200);

        Check(session.Count > 0, $"{mode}: calls counted");

        long[] args = session.Arguments();
        Check(
            args.SequenceEqual(new long[] { 7, 9, 11, 13 }),
            $"{mode}: captured arguments, got {string.Join(", ", args)}");
    }

    private sealed class Probe : IDisposable
    {
        private Process? _process;

        public int Pid { get; private init; }

        public IntPtr Target { get; private init; }

        public IntPtr Site { get; private init; }

        public static Probe Start()
        {
            ProcessStartInfo info = CreateStartInfo();

            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;

            Process process = Process.Start(info)
                              ?? throw new InvalidOperationException("cannot start the hook probe");

            try
            {
                var probe = new Probe
                {
                    _process = process,
                    Pid = int.Parse(ReadValue(process, "pid=")),
                    Target = ParsePointer(ReadValue(process, "target=")),
                    Site = ParsePointer(ReadValue(process, "site=")),
                };

                return probe;
            }
            catch
            {
                Stop(process);
                throw;
            }
        }

        public void Dispose()
        {
            if (_process is not null)
            {
                Stop(_process);
                _process = null;
            }
        }

        private static ProcessStartInfo CreateStartInfo()
        {
            string? host = Environment.ProcessPath;
            string? entry = Environment.GetCommandLineArgs().FirstOrDefault();
            var info = new ProcessStartInfo();

            if (host is not null &&
                string.Equals(Path.GetFileNameWithoutExtension(host), "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(entry))
                {
                    throw new InvalidOperationException("cannot locate the CLI assembly");
                }

                info.FileName = host;
                info.ArgumentList.Add(entry);
            }
            else if (host is not null)
            {
                info.FileName = host;
            }
            else
            {
                throw new InvalidOperationException("cannot locate the current executable");
            }

            info.ArgumentList.Add("hookprobe");
            return info;
        }

        private static string ReadValue(Process process, string prefix)
        {
            Task<string?> task = process.StandardOutput.ReadLineAsync();

            if (!task.Wait(TimeSpan.FromSeconds(15)))
            {
                throw new TimeoutException($"the hook probe did not print {prefix}");
            }

            string? line = task.Result;

            if (line is null || !line.StartsWith(prefix, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"the hook probe printed '{line}' instead of {prefix}");
            }

            return line[prefix.Length..];
        }

        private static IntPtr ParsePointer(string value)
        {
            string text = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? value[2..]
                : value;

            return (IntPtr)long.Parse(text, System.Globalization.NumberStyles.HexNumber);
        }

        private static void Stop(Process process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(5000);
                }
            }
            catch (InvalidOperationException)
            {
            }

            process.Dispose();
        }
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);

        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file);
            string destination = Path.Combine(target, relative);

            string? directory = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.Copy(file, destination, overwrite: true);
        }
    }

    private static string FixtureRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            string candidate = Path.Combine(directory.FullName, "tests", "fixtures");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("tests/fixtures not found.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
