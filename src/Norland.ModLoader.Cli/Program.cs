using Norland.ModLoader.Applying;
using Norland.ModLoader.Building;
using Norland.ModLoader.Diagnostics;
using Norland.ModLoader.Game;
using Norland.ModLoader.Loading;
using Norland.ModLoader.Model;
using Norland.ModLoader.Native;
using Norland.ModLoader.Ordering;
using Norland.ModLoader.Validation;

namespace Norland.ModLoader.Cli;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        string command = args[0];
        Options options = ParseOptions(args.Skip(1).ToArray());

        try
        {
            return command switch
            {
                "validate" => Validate(options),
                "build" => Build(options),
                "apply" => Apply(options),
                "restore" => Restore(options),
                "status" => Status(options),
                "symbols" => Symbols(options),
                "hook" => Hook(options),
                "hookprobe" => HookProbe.Run(),
                "selftest" => SelfTest.Run(),
                _ => Unknown(command),
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("error: " + ex.Message);
            return 2;
        }
    }

    private static int Validate(Options options)
    {
        var diagnostics = new DiagnosticBag();

        string? game = options.Get("--game");
        string? mods = options.Get("--mods");

        if (game is null && mods is null)
        {
            Console.Error.WriteLine("error: pass --game or --mods.");
            return 2;
        }

        string modsDirectory = mods ?? Path.Combine(game!, "mods");

        IReadOnlyList<ModInfo> installed = ModDiscovery.Discover(modsDirectory, diagnostics);

        var byId = new Dictionary<string, ModInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (ModInfo mod in installed)
        {
            byId.TryAdd(mod.Id, mod);
        }

        string configPath = options.Get("--config") ?? Path.Combine(modsDirectory, "mods_config.json");
        ModConfig? config = ModConfigReader.Read(configPath, diagnostics);

        List<ModInfo> order = config is null
            ? new List<ModInfo>()
            : LoadOrder.Resolve(config.ActiveMods, byId, diagnostics);

        string? version = options.Get("--game-version")
                          ?? (game is not null ? GameInfo.ReadVersion(Path.GetFullPath(game)) : null);

        bool strict = options.Get("--strict") is not null;
        ModValidator.Validate(order, installed, version, strict, diagnostics);

        Console.WriteLine($"Mods:   {Path.GetFullPath(modsDirectory)}");
        Console.WriteLine($"Game:   {version ?? "unknown version"}");
        Console.WriteLine($"Order:  {order.Count} active");
        Console.WriteLine();

        for (int i = 0; i < order.Count; i++)
        {
            ModInfo mod = order[i];
            Console.WriteLine($"  {i + 1,2}. {mod.DisplayName} [{mod.Id}] {mod.Version}");
        }

        Console.WriteLine();
        PrintDiagnostics(diagnostics);

        return diagnostics.HasErrors ? 1 : 0;
    }

    private static int Build(Options options)
    {
        string? game = options.Get("--game");
        string? mods = options.Get("--mods");
        string? output = options.Get("--out");

        if (game is null || output is null)
        {
            Console.Error.WriteLine("error: --game and --out are required.");
            return 2;
        }

        var diagnostics = new DiagnosticBag();
        var builder = new ContentBuilder(
            new BuildOptions
            {
                GameDirectory = game,
                ModsDirectory = mods ?? Path.Combine(game, "mods"),
                OutputDirectory = output,
                ConfigPath = options.Get("--config"),
                GameVersion = options.Get("--game-version"),
                StrictGameVersion = options.Get("--strict") is not null,
            },
            diagnostics);

        BuildResult? result = builder.Build();

        if (result is null)
        {
            PrintDiagnostics(diagnostics);
            return 1;
        }

        Console.WriteLine($"Output: {Path.GetFullPath(output)}");
        Console.WriteLine($"Game:   {result.GameVersion ?? "unknown version"}");
        Console.WriteLine();

        for (int i = 0; i < result.LoadOrder.Count; i++)
        {
            ModInfo mod = result.LoadOrder[i];
            Console.WriteLine($"  {i + 1,2}. {mod.DisplayName} [{mod.Id}] {mod.Version}");
        }

        Console.WriteLine();
        Console.WriteLine($"Changed files: {result.ChangedFiles.Count}");

        foreach (ChangedFile file in result.ChangedFiles)
        {
            string modsList = string.Join(", ", file.Mods);
            string patches = file.PatchCount > 0 ? $", {file.PatchCount} patch(es)" : "";
            Console.WriteLine($"  {file.Path}  <- {modsList}{patches}");
        }

        Console.WriteLine();
        PrintDiagnostics(diagnostics);

        return 0;
    }

    private static int Apply(Options options)
    {
        string? game = options.Get("--game");
        string? build = options.Get("--build");

        if (game is null || build is null)
        {
            Console.Error.WriteLine("error: --game and --build are required.");
            return 2;
        }

        var diagnostics = new DiagnosticBag();
        var service = new ApplyService(game, diagnostics);
        ApplyResult? result = service.Apply(build);

        if (result is null)
        {
            PrintDiagnostics(diagnostics);
            return 1;
        }

        Console.WriteLine($"Backup: {result.BackupDirectory}");
        Console.WriteLine($"Applied files: {result.Files.Count}");

        foreach (string file in result.Files)
        {
            Console.WriteLine($"  {file}");
        }

        Console.WriteLine();
        PrintDiagnostics(diagnostics);
        return 0;
    }

    private static int Restore(Options options)
    {
        string? game = options.Get("--game");

        if (game is null)
        {
            Console.Error.WriteLine("error: --game is required.");
            return 2;
        }

        var diagnostics = new DiagnosticBag();
        var service = new ApplyService(game, diagnostics);
        IReadOnlyList<string>? restored = service.Restore();

        if (restored is null)
        {
            PrintDiagnostics(diagnostics);
            return 1;
        }

        Console.WriteLine($"Restored files: {restored.Count}");

        foreach (string file in restored)
        {
            Console.WriteLine($"  {file}");
        }

        Console.WriteLine();
        PrintDiagnostics(diagnostics);
        return 0;
    }

    private static int Status(Options options)
    {
        string? game = options.Get("--game");

        if (game is null)
        {
            Console.Error.WriteLine("error: --game is required.");
            return 2;
        }

        var diagnostics = new DiagnosticBag();
        var service = new ApplyService(game, diagnostics);
        ApplyState? state = service.ReadState();

        if (state is null)
        {
            Console.WriteLine("No active apply.");
            return 0;
        }

        Console.WriteLine($"Applied at:  {state.CreatedAt:u}");
        Console.WriteLine($"Build:       {state.BuildDirectory}");
        Console.WriteLine($"Game:        {state.GameVersion ?? "unknown"}");
        Console.WriteLine($"Files:       {state.Files.Count}");

        foreach (BackupEntry entry in state.Files)
        {
            string origin = entry.Existed ? "restore" : "delete";
            Console.WriteLine($"  {entry.Path} ({origin} on rollback)");
        }

        return 0;
    }

    private static int Symbols(Options options)
    {
        string? exe = options.Get("--exe");
        string? game = options.Get("--game");

        if (exe is null && game is not null)
        {
            exe = Path.Combine(game, "Norland.exe");
        }

        if (exe is null)
        {
            Console.Error.WriteLine("error: pass --game or --exe.");
            return 2;
        }

        if (!File.Exists(exe))
        {
            Console.Error.WriteLine($"error: file not found: {exe}");
            return 2;
        }

        string output = Path.GetFullPath(options.Get("--out") ?? "symbols.json");
        string? filter = options.Get("--name");

        YycSymbolDocument document = YycSymbols.Read(Path.GetFullPath(exe));

        File.WriteAllText(output, YycSymbols.Serialize(document));

        Console.WriteLine($"Executable: {document.Executable}");
        Console.WriteLine($"Version:    {document.FileVersion ?? "unknown"}");
        Console.WriteLine($"Functions:  {document.Count}");
        Console.WriteLine($"Extents:    {document.WithExtent} matched against .pdata");
        Console.WriteLine($"Output:     {output}");

        if (filter is not null)
        {
            Console.WriteLine();

            int shown = 0;

            foreach (YycSymbolEntry entry in document.Functions)
            {
                if (!entry.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string end = entry.EndRva is uint value ? $"-0x{value:X}" : "";
                Console.WriteLine($"  0x{entry.Rva:X8}{end}  {entry.Name}");

                if (++shown >= 200)
                {
                    Console.WriteLine("  ...");
                    break;
                }
            }

            if (shown == 0)
            {
                Console.WriteLine("  no matches");
            }
        }

        return 0;
    }

    private static int Hook(Options options)
    {
        string? exe = options.Get("--exe");
        string? game = options.Get("--game");
        string? name = options.Get("--name");
        string? caller = options.Get("--caller");
        bool entry = options.Get("--entry") is not null;
        bool log = options.Get("--log") is not null;

        if (exe is null && game is not null)
        {
            exe = Path.Combine(game, "Norland.exe");
        }

        if (exe is null || name is null)
        {
            Console.Error.WriteLine("error: pass --game and --name.");
            return 2;
        }

        string exePath = Path.GetFullPath(exe);

        if (!File.Exists(exePath))
        {
            Console.Error.WriteLine($"error: file not found: {exePath}");
            return 2;
        }

        PeImage image = PeImage.Load(exePath);
        YycSymbolDocument symbols = YycSymbols.Read(image, exePath);

        YycSymbolEntry? function = null;

        foreach (YycSymbolEntry item in symbols.Functions)
        {
            if (string.Equals(item.Name, name, StringComparison.Ordinal))
            {
                function = item;
                break;
            }
        }

        if (function is null)
        {
            Console.Error.WriteLine($"error: function '{name}' not found.");
            Console.Error.WriteLine($"Try: norland-mods symbols --game \"{game}\" --name {name}");
            return 1;
        }

        HookPlan? plan = null;

        Console.WriteLine($"Function:   {function.Name} (rva 0x{function.Rva:X})");

        if (entry)
        {
            Console.WriteLine("Mode:       entry detour");

            if (caller is not null)
            {
                Console.WriteLine("Note:       --caller is ignored with --entry");
            }
        }
        else
        {
            plan = HookPlanner.Resolve(image, symbols.Functions, name, caller);

            if (plan is null || plan.Candidates.Count == 0)
            {
                Console.Error.WriteLine($"error: no direct call to '{name}' was found. Try --entry.");
                return 1;
            }

            Console.WriteLine($"Call sites: {plan.Candidates.Count}");

            foreach (HookCandidate candidate in plan.Candidates)
            {
                string mark = ReferenceEquals(candidate, plan.Selected) ? "*" : " ";
                Console.WriteLine($"  {mark} rva 0x{candidate.CallSiteRva:X}  in {candidate.CallerName}");
            }

            if (plan.Selected is null)
            {
                Console.Error.WriteLine($"error: no call site inside '{caller}'.");
                return 1;
            }
        }

        if (options.Get("--list") is not null)
        {
            return 0;
        }

        int seconds = 15;
        string? raw = options.Get("--seconds");

        if (raw is not null && (!int.TryParse(raw, out seconds) || seconds <= 0))
        {
            Console.Error.WriteLine("error: --seconds must be a positive number.");
            return 2;
        }

        RemoteProcess? process = RemoteProcess.Find("Norland");

        if (process is null)
        {
            Console.Error.WriteLine("error: Norland is not running. Start the game and stay on the main menu.");
            return 1;
        }

        using (RemoteProcess running = process)
        {
            HookSession session = entry
                ? HookSession.InstallEntry(running, function.Rva)
                : HookSession.Install(running, plan!.Selected!);

            try
            {
                string location = entry ? "" : $" in {plan!.Selected!.CallerName}";
                RunHook(running, session, location, entry, seconds, log);
            }
            finally
            {
                session.Dispose();
                Console.WriteLine("Hook removed.");
            }
        }

        return 0;
    }

    private static void RunHook(
        RemoteProcess process,
        HookSession session,
        string location,
        bool entry,
        int seconds,
        bool log)
    {
        Console.WriteLine();
        Console.WriteLine($"Process:    {process.Name} (pid {process.Id})");
        Console.WriteLine($"Module:     0x{process.ModuleBase.ToInt64():X}");
        Console.WriteLine($"Cave:       0x{session.Cave.ToInt64():X}");
        Console.WriteLine($"{(entry ? "Entry" : "Call site")}:   0x{session.Site.ToInt64():X}{location}");
        Console.WriteLine();
        Console.WriteLine($"Watching for {seconds} s.");
        Console.WriteLine();

        long last = session.Count;
        DateTime start = DateTime.UtcNow;

        while ((DateTime.UtcNow - start).TotalSeconds < seconds)
        {
            Thread.Sleep(500);

            long current = session.Count;

            if (current != last)
            {
                string line = $"  +{current - last,6}  total {current}";

                if (log)
                {
                    long[] args = session.Arguments();
                    line += $"  rcx=0x{args[0]:X} rdx=0x{args[1]:X} r8=0x{args[2]:X} r9=0x{args[3]:X}";
                }

                Console.WriteLine(line);
                last = current;
            }
        }

        Console.WriteLine();

        if (last == 0)
        {
            Console.WriteLine("No calls seen. Try another function or open the screen that uses it.");
        }
        else
        {
            Console.WriteLine($"Hook works: {last} calls counted.");
        }
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"error: unknown command '{command}'.");
        PrintUsage();
        return 2;
    }
    private static void PrintDiagnostics(DiagnosticBag diagnostics)
    {
        foreach (Diagnostic diagnostic in diagnostics.Items)
        {
            string prefix = diagnostic.Level switch
            {
                DiagnosticLevel.Error => "error",
                DiagnosticLevel.Warning => "warning",
                _ => "info",
            };

            Console.WriteLine($"{prefix}: [{diagnostic.Code}] {diagnostic.Message}");
        }

        if (diagnostics.Items.Count > 0)
        {
            Console.WriteLine();
        }

        Console.WriteLine($"Errors: {diagnostics.ErrorCount}, warnings: {diagnostics.WarningCount}");
    }

    private static void PrintUsage()
    {
        Console.WriteLine("norland-mods - mod loader for Norland");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  norland-mods validate --game <dir> [--mods <dir>] [--config <file>]");
        Console.WriteLine("  norland-mods build    --game <dir> --out <dir> [--mods <dir>] [--config <file>]");
        Console.WriteLine("  norland-mods apply    --game <dir> --build <dir>");
        Console.WriteLine("  norland-mods restore  --game <dir>");
        Console.WriteLine("  norland-mods status   --game <dir>");
        Console.WriteLine("  norland-mods symbols  --game <dir> [--out <file>] [--name <text>]");
        Console.WriteLine("  norland-mods hook     --game <dir> --name <function> [--caller <function>] [--entry] [--seconds <n>] [--log] [--list]");
        Console.WriteLine("  norland-mods selftest");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --mods <dir>        Mods directory, default <game>/mods");
        Console.WriteLine("  --config <file>     Active mod list, default <mods>/mods_config.json");
        Console.WriteLine("  --game-version <v>  Override the version read from Norland.exe");
        Console.WriteLine("  --strict            Treat game version mismatch as an error");
        Console.WriteLine("  --exe <file>        Executable for symbols, default <game>/Norland.exe");
        Console.WriteLine("  --name <text>       Function name for symbols and hook");
        Console.WriteLine("  --caller <function> Only hook a call inside this function");
        Console.WriteLine("  --entry             Hook the function entry, including indirect engine calls");
        Console.WriteLine("  --seconds <n>       How long to watch the hook counter, default 15");
        Console.WriteLine("  --log               Also show the latest rcx, rdx, r8 and r9 values");
        Console.WriteLine("  --list              Print call sites and exit");
    }

    private static Options ParseOptions(string[] args)
    {
        var options = new Options();

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];

            if (!arg.StartsWith("--"))
            {
                continue;
            }

            int equals = arg.IndexOf('=');

            if (equals > 0)
            {
                options.Set(arg[..equals], arg[(equals + 1)..]);
                continue;
            }

            if (i + 1 < args.Length && !args[i + 1].StartsWith("--"))
            {
                options.Set(arg, args[++i]);
            }
            else
            {
                options.Set(arg, "true");
            }
        }

        return options;
    }

    private sealed class Options
    {
        private readonly Dictionary<string, string> _values =
            new(StringComparer.OrdinalIgnoreCase);

        public string? Get(string name)
        {
            return _values.TryGetValue(name, out string? value) ? value : null;
        }

        public void Set(string name, string value)
        {
            _values[name] = value;
        }
    }
}
