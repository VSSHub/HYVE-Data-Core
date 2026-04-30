using Hyve.DataCore;
using System.Text.Json;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
    Console.Error.WriteLine("Cancellation requested...");
};

var exitCode = Run(args, cancellation.Token);
Environment.Exit(exitCode);

static int Run(string[] args, CancellationToken cancellationToken)
{
    if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
    {
        PrintHelp();
        return 0;
    }

    var command = args[0].ToLowerInvariant();
    var options = ParseOptions(args.Skip(1).ToArray());
    var engine = new HyveDataCoreEngine();
    var progress = ResolveProgress(options);

    try
    {
        switch (command)
        {
            case "create":
            {
                var name = Require(options, "name");
                var output = Require(options, "out");
                var password = ResolvePassword(options);
                var recovery = RecoveryPolicy.FromName(options.TryGetValue("recovery", out var recoveryName) ? recoveryName : null);
                engine.Create(name, output, password, new CoreCreationOptions
                {
                    RecoveryPolicy = recovery,
                    KeyDerivation = ResolveKeyDerivation(options),
                    KeyFilePath = ResolveKeyFilePath(options),
                    Pbkdf2Iterations = ResolveInt(options, "pbkdf2-iterations", 100_000),
                    Argon2MemoryKb = ResolveInt(options, "argon2-memory-kb", 64 * 1024),
                    Argon2Iterations = ResolveInt(options, "argon2-iterations", 3),
                    Argon2Parallelism = ResolveInt(options, "argon2-parallelism", 2)
                }, progress, cancellationToken);
                Console.WriteLine($"Created HYVE Data Core at {output}");
                Console.WriteLine($"Recovery policy: {recovery.Name} ({recovery.DataShards} data + {recovery.ParityShards} parity)");
                return 0;
            }
            case "add":
            {
                var core = Require(options, "core");
                var path = Require(options, "path");
                var password = ResolvePassword(options);
                var files = engine.Add(core, path, password, ResolveAccess(options), progress, cancellationToken);
                Console.WriteLine($"Added {files.Count} file(s) to {core}");
                return 0;
            }
            case "verify":
            {
                var core = Require(options, "core");
                var password = ResolvePassword(options);
                var report = engine.Verify(core, password, ResolveAccess(options), progress, cancellationToken);
                Console.WriteLine(report.Status);
                if (report.MissingChunks.Count > 0)
                {
                    Console.WriteLine($"Missing chunks: {string.Join(", ", report.MissingChunks)}");
                }

                if (report.CorruptedChunks.Count > 0)
                {
                    Console.WriteLine($"Corrupted chunks: {string.Join(", ", report.CorruptedChunks)}");
                }

                if (report.PsoIssues.Count > 0)
                {
                    Console.WriteLine($"Integrity issues: {string.Join("; ", report.PsoIssues)}");
                }

                return report.Status == IntegrityStatus.Healthy ? 0 : 2;
            }
            case "restore":
            {
                var core = Require(options, "core");
                var output = Require(options, "out");
                var password = ResolvePassword(options);
                var restored = engine.Restore(core, output, password, ResolveAccess(options), progress, cancellationToken);
                Console.WriteLine($"Restored {restored.Count} file(s) to {output}");
                return 0;
            }
            case "repair":
            {
                var core = Require(options, "core");
                var password = ResolvePassword(options);
                var report = engine.Repair(core, password, ResolveAccess(options), progress, cancellationToken);
                Console.WriteLine($"Before: {report.BeforeStatus}");
                Console.WriteLine($"After: {report.AfterStatus}");
                if (report.RepairedChunks.Count > 0)
                {
                    Console.WriteLine($"Repaired chunks: {string.Join(", ", report.RepairedChunks)}");
                }

                if (report.UnrepairedChunks.Count > 0)
                {
                    Console.WriteLine($"Unrepaired chunks: {string.Join("; ", report.UnrepairedChunks)}");
                }

                if (report.RemainingIssues.Count > 0)
                {
                    Console.WriteLine($"Remaining issues: {string.Join("; ", report.RemainingIssues)}");
                }

                return report.AfterStatus == IntegrityStatus.Healthy ? 0 : 2;
            }
            case "inspect":
            {
                var core = Require(options, "core");
                var password = ResolvePassword(options);
                var report = engine.Inspect(core, password, ResolveAccess(options), progress, cancellationToken);
                if (options.ContainsKey("json"))
                {
                    Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                }
                else
                {
                    PrintInspection(report);
                }

                return report.Status == IntegrityStatus.Healthy ? 0 : 2;
            }
            case "info":
            {
                var core = Require(options, "core");
                var password = ResolvePassword(options);
                PrintInfo(engine.Inspect(core, password, ResolveAccess(options), progress, cancellationToken));
                return 0;
            }
            case "list":
            {
                var core = Require(options, "core");
                var password = ResolvePassword(options);
                foreach (var file in engine.ListFiles(core, password, ResolveAccess(options)))
                {
                    Console.WriteLine($"{file.Id}  {FormatBytes(file.Size),8}  {file.Sha256[..12]}  {file.Path}");
                }

                return 0;
            }
            case "export-report":
            {
                var core = Require(options, "core");
                var output = Require(options, "out");
                var password = ResolvePassword(options);
                var report = engine.Inspect(core, password, ResolveAccess(options), progress, cancellationToken);
                File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine($"Report exported to {output}");
                return report.Status == IntegrityStatus.Healthy ? 0 : 2;
            }
            case "doctor":
            {
                var core = Require(options, "core");
                var password = ResolvePassword(options);
                var before = engine.Inspect(core, password, ResolveAccess(options), progress, cancellationToken);
                Console.WriteLine($"Before: {before.Status}");
                if (before.Status != IntegrityStatus.Healthy)
                {
                    var repair = engine.Repair(core, password, ResolveAccess(options), progress, cancellationToken);
                    Console.WriteLine($"Repair: {repair.AfterStatus}");
                    if (repair.RepairedChunks.Count > 0)
                    {
                        Console.WriteLine($"Repaired chunks: {string.Join(", ", repair.RepairedChunks)}");
                    }

                    if (repair.UnrepairedChunks.Count > 0)
                    {
                        Console.WriteLine($"Unrepaired chunks: {string.Join("; ", repair.UnrepairedChunks)}");
                    }
                }

                var after = engine.Inspect(core, password, ResolveAccess(options), progress, cancellationToken);
                Console.WriteLine($"After: {after.Status}");
                return after.Status == IntegrityStatus.Healthy ? 0 : 2;
            }
            default:
                Console.Error.WriteLine($"Unknown command: {command}");
                PrintHelp();
                return 1;
        }
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
}

static Dictionary<string, string> ParseOptions(string[] args)
{
    var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < args.Length; i++)
    {
        if (!args[i].StartsWith("--", StringComparison.Ordinal))
        {
            continue;
        }

        var key = args[i][2..];
        if ((string.Equals(key, "json", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(key, "progress", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(key, "password-stdin", StringComparison.OrdinalIgnoreCase)) &&
            (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal)))
        {
            options[key] = "true";
            continue;
        }

        if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Missing value for --{key}");
        }

        options[key] = args[++i];
    }

    return options;
}

static string Require(IReadOnlyDictionary<string, string> options, string key)
{
    return options.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
        ? value
        : throw new ArgumentException($"Missing required option --{key}");
}

static string ResolvePassword(IReadOnlyDictionary<string, string> options)
{
    if (options.ContainsKey("password-stdin"))
    {
        var password = Console.In.ReadToEnd().TrimEnd('\r', '\n');
        if (string.IsNullOrEmpty(password))
        {
            throw new ArgumentException("--password-stdin was set but no password was received on stdin");
        }

        return password;
    }

    if (options.TryGetValue("password-env", out var envName))
    {
        var password = Environment.GetEnvironmentVariable(envName);
        if (string.IsNullOrEmpty(password))
        {
            throw new ArgumentException($"Environment variable '{envName}' is empty or missing");
        }

        return password;
    }

    return Require(options, "password");
}

static CoreAccessOptions ResolveAccess(IReadOnlyDictionary<string, string> options)
{
    return new CoreAccessOptions { KeyFilePath = ResolveKeyFilePath(options) };
}

static string? ResolveKeyFilePath(IReadOnlyDictionary<string, string> options)
{
    return options.TryGetValue("keyfile", out var keyFilePath) && !string.IsNullOrWhiteSpace(keyFilePath)
        ? keyFilePath
        : null;
}

static KeyDerivationMode ResolveKeyDerivation(IReadOnlyDictionary<string, string> options)
{
    if (!options.TryGetValue("kdf", out var value))
    {
        return KeyDerivationMode.Pbkdf2;
    }

    return KeyDerivationModeExtensions.FromConfigName(value);
}

static int ResolveInt(IReadOnlyDictionary<string, string> options, string key, int fallback)
{
    if (!options.TryGetValue(key, out var value))
    {
        return fallback;
    }

    return int.TryParse(value, out var parsed) && parsed > 0
        ? parsed
        : throw new ArgumentException($"--{key} must be a positive integer");
}

static IProgress<HyveOperationProgress>? ResolveProgress(IReadOnlyDictionary<string, string> options)
{
    return options.ContainsKey("progress")
        ? new Progress<HyveOperationProgress>(progress =>
        {
            var count = progress.Completed.HasValue && progress.Total.HasValue
                ? $" {progress.Completed}/{progress.Total}"
                : string.Empty;
            var item = string.IsNullOrWhiteSpace(progress.Item) ? string.Empty : $" {progress.Item}";
            Console.Error.WriteLine($"[{progress.Operation}] {progress.Phase}{count}{item}");
        })
        : null;
}

static void PrintInfo(CoreInspectionReport report)
{
    Console.WriteLine($"{report.Manifest.Name} ({report.Manifest.Version})");
    Console.WriteLine($"Status: {report.Status}");
    Console.WriteLine($"Files: {report.FileCount}, Chunks: {report.ChunkCount}");
    Console.WriteLine($"Recovery: {report.RecoveryDataShards} data + {report.RecoveryParityShards} parity");
    Console.WriteLine($"Storage: {FormatBytes(report.OriginalBytes)} original, {FormatBytes(report.EncryptedChunkBytes)} encrypted, {FormatBytes(report.RecoveryBytes)} recovery");
}

static void PrintInspection(CoreInspectionReport report)
{
    Console.WriteLine("HYVE Data Core Inspection");
    Console.WriteLine($"Name: {report.Manifest.Name}");
    Console.WriteLine($"Version: {report.Manifest.Version}");
    Console.WriteLine($"Status: {report.Status}");
    Console.WriteLine($"Files: {report.FileCount}");
    Console.WriteLine($"Chunks: {report.ChunkCount}");
    Console.WriteLine($"Original data: {FormatBytes(report.OriginalBytes)}");
    Console.WriteLine($"Encrypted chunks: {FormatBytes(report.EncryptedChunkBytes)}");
    Console.WriteLine($"Recovery shards: {FormatBytes(report.RecoveryBytes)}");
    Console.WriteLine($"RS layout: {report.RecoveryDataShards} data + {report.RecoveryParityShards} parity");
    Console.WriteLine($"RS shard health: {report.ValidRecoveryShards} valid, {report.MissingRecoveryShards} missing, {report.CorruptedRecoveryShards} corrupted");
    Console.WriteLine($"PSO entropy: avg {report.AverageEntropy:0.000000}, min {report.MinEntropy:0.000000}, max {report.MaxEntropy:0.000000}");

    if (report.PsoSummaries.Count > 0)
    {
        Console.WriteLine("PSO chunks:");
        foreach (var pso in report.PsoSummaries.Take(20))
        {
            Console.WriteLine($"  {pso.ChunkId} {EntropyBar(pso.EntropyScore)} {pso.EntropyScore:0.000000} {FormatBytes(pso.PayloadSize)}");
        }

        if (report.PsoSummaries.Count > 20)
        {
            Console.WriteLine($"  ... {report.PsoSummaries.Count - 20} more chunk(s)");
        }
    }

    if (report.Issues.Count > 0)
    {
        Console.WriteLine("Issues:");
        foreach (var issue in report.Issues)
        {
            Console.WriteLine($"  {issue}");
        }
    }
}

static string EntropyBar(double entropyScore)
{
    var filled = Math.Clamp((int)Math.Round(entropyScore * 20), 0, 20);
    return $"[{new string('#', filled)}{new string('.', 20 - filled)}]";
}

static string FormatBytes(long bytes)
{
    string[] units = ["B", "KB", "MB", "GB", "TB"];
    var size = (double)bytes;
    var unit = 0;
    while (size >= 1024 && unit < units.Length - 1)
    {
        size /= 1024;
        unit++;
    }

    return unit == 0 ? $"{bytes} {units[unit]}" : $"{size:0.##} {units[unit]}";
}

static void PrintHelp()
{
    Console.WriteLine("""
        hyvedatacore create --name "My Data Core" --out "./mydata.hyvedata" --password "test-password" --recovery standard
        hyvedatacore create --name "Secure Core" --out "./secure.hyvedata" --password "test-password" --kdf argon2id --keyfile "./hyve.key" --recovery strong --progress
        hyvedatacore add --core "./mydata.hyvedata" --path "./files" --password "test-password"
        hyvedatacore add --core "./secure.hyvedata" --path "./files" --password "test-password" --keyfile "./hyve.key" --progress
        hyvedatacore verify --core "./mydata.hyvedata" --password "test-password"
        hyvedatacore list --core "./mydata.hyvedata" --password "test-password"
        hyvedatacore info --core "./mydata.hyvedata" --password "test-password"
        hyvedatacore inspect --core "./mydata.hyvedata" --password "test-password"
        hyvedatacore inspect --core "./mydata.hyvedata" --password "test-password" --json
        hyvedatacore export-report --core "./mydata.hyvedata" --out "./report.json" --password "test-password"
        hyvedatacore doctor --core "./mydata.hyvedata" --password "test-password"
        hyvedatacore repair --core "./mydata.hyvedata" --password "test-password"
        hyvedatacore restore --core "./mydata.hyvedata" --out "./restore" --password "test-password"
        echo test-password | hyvedatacore verify --core "./mydata.hyvedata" --password-stdin
        """);
}
