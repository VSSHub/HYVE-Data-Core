using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Konscious.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace Hyve.DataCore;

public sealed class HyveDataCoreEngine
{
    public const int DefaultChunkSize = 1024 * 1024;
    private const int KeySize = 32;
    private const int SaltSize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int Pbkdf2Iterations = 100_000;
    private const int Argon2MemoryKb = 64 * 1024;
    private const int Argon2Iterations = 3;
    private const int Argon2Parallelism = 2;
    private const int MaxChunkWorkers = 4;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly ICompressionProvider _compression;

    public HyveDataCoreEngine(ICompressionProvider? compression = null)
    {
        _compression = compression ?? new BrotliCompressionProvider();
    }

    public void Create(string name, string corePath, string password)
    {
        Create(name, corePath, password, RecoveryPolicy.Standard);
    }

    public void Create(string name, string corePath, string password, RecoveryPolicy recoveryPolicy)
    {
        Create(
            name,
            corePath,
            password,
            new CoreCreationOptions { RecoveryPolicy = recoveryPolicy },
            progress: null,
            cancellationToken: default);
    }

    public void Create(
        string name,
        string corePath,
        string password,
        CoreCreationOptions? options,
        IProgress<HyveOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Core name is required.", nameof(name));
        }

        if (Directory.Exists(corePath) && Directory.EnumerateFileSystemEntries(corePath).Any())
        {
            throw new InvalidOperationException($"Core already exists and is not empty: {corePath}");
        }

        cancellationToken.ThrowIfCancellationRequested();
        options ??= new CoreCreationOptions();
        Report(progress, "create", "initializing", 0, 3, corePath);
        Directory.CreateDirectory(corePath);
        Directory.CreateDirectory(Path.Combine(corePath, "files"));
        Directory.CreateDirectory(Path.Combine(corePath, "chunks"));
        Directory.CreateDirectory(Path.Combine(corePath, "pso"));
        Directory.CreateDirectory(Path.Combine(corePath, "integrity"));
        Directory.CreateDirectory(Path.Combine(corePath, "recovery"));
        Directory.CreateDirectory(Path.Combine(corePath, "staging"));

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var keyFileBytes = options.KeyFilePath is null ? null : File.ReadAllBytes(options.KeyFilePath);
        var keyFileHash = keyFileBytes is null ? null : Sha256Hex(keyFileBytes);
        var secret = BuildSecretMaterial(password, keyFileBytes);
        var key = DeriveKey(secret, salt, options);
        Report(progress, "create", $"derived key using {options.KeyDerivation}", 1, 3, corePath);
        var checkNonce = RandomNumberGenerator.GetBytes(NonceSize);
        var checkPlaintext = Encoding.UTF8.GetBytes("HYVE-DATA-CORE!");
        var checkCipher = new byte[checkPlaintext.Length];
        var checkTag = new byte[TagSize];
        using (var aes = new AesGcm(key, TagSize))
        {
            aes.Encrypt(checkNonce, checkPlaintext, checkCipher, checkTag);
        }

        var encryption = new EncryptionConfig(
            "AES-256-GCM",
            Convert.ToBase64String(salt),
            options.KeyDerivation == KeyDerivationMode.Argon2id ? options.Argon2Iterations : options.Pbkdf2Iterations,
            options.KeyDerivation.ToConfigName(),
            Convert.ToBase64String(checkNonce),
            Convert.ToBase64String(checkCipher),
            Convert.ToBase64String(checkTag),
            options.Argon2MemoryKb,
            options.Argon2Iterations,
            options.Argon2Parallelism,
            keyFileBytes is not null,
            keyFileHash);

        WriteJson(Path.Combine(corePath, "encryption.json"), encryption);
        WriteJson(Path.Combine(corePath, "core_manifest.json"), new CoreManifest(
            name,
            "HYVE Data Core",
            "1.0",
            ".hyvedata",
            DefaultChunkSize,
            DateTimeOffset.UtcNow));
        WriteJson(Path.Combine(corePath, "recovery_policy.json"), options.RecoveryPolicy);

        using var index = ArchiveIndex.Open(corePath);
        index.Initialize();
        WriteIntegrityState(corePath, key);
        Report(progress, "create", "ready", 3, 3, corePath);
    }

    public IReadOnlyList<FileRecord> Add(string corePath, string inputPath, string password)
    {
        return Add(corePath, inputPath, password, accessOptions: null, progress: null, cancellationToken: default);
    }

    public IReadOnlyList<FileRecord> Add(
        string corePath,
        string inputPath,
        string password,
        CoreAccessOptions? accessOptions = null,
        IProgress<HyveOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var key = Authenticate(corePath, password, accessOptions);
        RecoverIncompleteTransactions(corePath, key);
        var recoveryPolicy = ReadRecoveryPolicy(corePath);
        var files = ResolveInputFiles(inputPath).ToArray();
        if (files.Length == 0)
        {
            throw new FileNotFoundException($"No files found at {inputPath}");
        }

        Report(progress, "add", "starting", 0, files.Length, inputPath);
        using var index = ArchiveIndex.Open(corePath);
        index.Initialize();
        var existingCount = index.CountFiles();
        var startingChunkCount = index.CountChunks();
        var nextChunkNumber = startingChunkCount;
        var transaction = new AddTransaction(
            $"ADD-{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}",
            DateTimeOffset.UtcNow,
            existingCount,
            startingChunkCount);
        WriteAddTransaction(corePath, transaction);
        var added = new List<FileRecord>();
        var baseDirectory = Directory.Exists(inputPath)
            ? Path.GetFullPath(inputPath)
            : Path.GetDirectoryName(Path.GetFullPath(inputPath)) ?? Directory.GetCurrentDirectory();
        using var chunkThrottle = new SemaphoreSlim(GetChunkWorkerCount());
        var activeChunkTasks = new List<Task<PreparedChunk>>();

        try
        {
            for (var fileOffset = 0; fileOffset < files.Length; fileOffset++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sourcePath = files[fileOffset];
                var fileNumber = existingCount + fileOffset + 1;
                var fileId = $"FILE-{fileNumber:0000}";
                var originalPath = GetPortableRelativePath(baseDirectory, sourcePath);
                var sourceInfo = new FileInfo(sourcePath);
                Report(progress, "add", "hashing", fileOffset, files.Length, originalPath);
                var originalHash = Sha256FileHex(sourcePath, cancellationToken);
                var fileRecord = new FileRecord(fileId, originalPath, sourceInfo.Length, originalHash);
                index.InsertFile(fileRecord);
                WriteJson(Path.Combine(corePath, "files", $"file_{fileNumber:0000}.meta.json"), new FileMetadata(
                    fileId,
                    originalPath,
                    sourceInfo.Length,
                    originalHash,
                    File.GetCreationTimeUtc(sourcePath),
                    File.GetLastWriteTimeUtc(sourcePath)));

                var sequence = 0;
                var chunkTasks = new List<Task<PreparedChunk>>();
                activeChunkTasks = chunkTasks;
                using (var chunkWriter = new ChunkWriterStream(DefaultChunkSize, compressedChunk =>
                       {
                           cancellationToken.ThrowIfCancellationRequested();
                           sequence++;
                           var chunkNumber = Interlocked.Increment(ref nextChunkNumber);
                           var chunkId = $"CHUNK-{chunkNumber:000000}";
                           var chunkSequence = sequence;
                           var chunkPayload = compressedChunk.ToArray();
                           Report(progress, "add", "queued chunk", chunkSequence, null, chunkId);
                           chunkTasks.Add(Task.Run(() =>
                           {
                               chunkThrottle.Wait(cancellationToken);
                               try
                               {
                                   return PrepareEncryptedChunk(corePath, key, recoveryPolicy, fileId, chunkId, chunkSequence, chunkPayload, progress, cancellationToken);
                               }
                               finally
                               {
                                   chunkThrottle.Release();
                               }
                           }, cancellationToken));
                       }))
                using (var compressionStream = _compression.CreateCompressionStream(chunkWriter))
                using (var sourceStream = File.OpenRead(sourcePath))
                {
                    CopyStream(sourceStream, compressionStream, cancellationToken);
                }

                foreach (var prepared in WaitForPreparedChunks(chunkTasks).OrderBy(chunk => chunk.Record.Sequence))
                {
                    index.InsertChunk(prepared.Record);
                    index.InsertPso(prepared.Pso);
                }
                activeChunkTasks = [];

                added.Add(fileRecord);
                Report(progress, "add", "file stored", fileOffset + 1, files.Length, originalPath);
            }

            WriteIntegrityState(corePath, key);
            DeleteAddTransaction(corePath, transaction);
            Report(progress, "add", "verifying", files.Length, files.Length, corePath);
            var report = Verify(corePath, password, accessOptions, progress, cancellationToken);
            if (report.Status != IntegrityStatus.Healthy)
            {
                throw new InvalidOperationException($"Post-add verification failed: {report.Status}");
            }

            Report(progress, "add", "complete", files.Length, files.Length, corePath);
            return added;
        }
        catch
        {
            WaitForPreparedChunks(activeChunkTasks, ignoreFailures: true);
            RollbackAddTransaction(corePath, index, transaction);
            WriteIntegrityState(corePath, key);
            throw;
        }
    }

    public IntegrityReport Verify(string corePath, string password)
    {
        return Verify(corePath, password, accessOptions: null, progress: null, cancellationToken: default);
    }

    public IntegrityReport Verify(
        string corePath,
        string password,
        CoreAccessOptions? accessOptions = null,
        IProgress<HyveOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var key = Authenticate(corePath, password, accessOptions);
        RecoverIncompleteTransactions(corePath, key);
        using var index = ArchiveIndex.Open(corePath);
        index.Initialize();

        var missing = new List<string>();
        var corrupted = new List<string>();
        var psoIssues = new List<string>();
        psoIssues.AddRange(ValidateManifestSignature(corePath, key));

        var indexDigestPath = Path.Combine(corePath, "integrity", "index_digest.sig");
        if (!File.Exists(indexDigestPath))
        {
            psoIssues.Add("index digest missing");
        }
        else
        {
            var expectedIndexDigest = File.ReadAllText(indexDigestPath).Trim();
            var actualIndexDigest = ComputeIndexDigest(corePath);
            if (!string.Equals(expectedIndexDigest, actualIndexDigest, StringComparison.OrdinalIgnoreCase))
            {
                psoIssues.Add("index digest mismatch");
            }
        }

        var chunks = index.GetChunks();
        var verifiedChunks = 0;
        foreach (var chunk in chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Report(progress, "verify", "checking chunk", verifiedChunks, chunks.Count, chunk.Id);
            var chunkPath = ChunkPath(corePath, chunk.Id);
            if (!File.Exists(chunkPath))
            {
                missing.Add(chunk.Id);
                verifiedChunks++;
                continue;
            }

            var payload = File.ReadAllBytes(chunkPath);
            var actualHash = Sha256Hex(payload);
            if (!CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(actualHash),
                    Convert.FromHexString(chunk.Hash)))
            {
                corrupted.Add(chunk.Id);
                verifiedChunks++;
                continue;
            }

            var psoPath = PsoPath(corePath, chunk.Id);
            if (!File.Exists(psoPath))
            {
                psoIssues.Add($"{chunk.Id}: missing PSO");
                continue;
            }

            var pso = ReadJson<PatternSignatureObject>(psoPath);
            if (!string.Equals(pso.ChunkHash, chunk.Hash, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(pso.ChunkId, chunk.Id, StringComparison.Ordinal))
            {
                psoIssues.Add($"{chunk.Id}: PSO mismatch");
            }

            psoIssues.AddRange(ValidateRecoveryShards(corePath, chunk.Id));
            verifiedChunks++;
        }

        var storedRootPath = Path.Combine(corePath, "integrity", "root_hash.sig");
        if (!File.Exists(storedRootPath))
        {
            psoIssues.Add("root hash missing");
        }
        else
        {
            var expectedRoot = File.ReadAllText(storedRootPath).Trim();
            var actualRoot = ComputeRootHash(corePath);
            if (!string.Equals(expectedRoot, actualRoot, StringComparison.OrdinalIgnoreCase))
            {
                psoIssues.Add("root hash mismatch");
            }
        }

        var status = missing.Count > 0 ? IntegrityStatus.MissingChunks
            : corrupted.Count > 0 ? IntegrityStatus.CorruptedChunks
            : psoIssues.Count > 0 ? IntegrityStatus.Unrecoverable
            : IntegrityStatus.Healthy;

        Report(progress, "verify", status.ToString(), chunks.Count, chunks.Count, corePath);
        return new IntegrityReport(status, missing, corrupted, psoIssues);
    }

    public RepairReport Repair(string corePath, string password)
    {
        return Repair(corePath, password, accessOptions: null, progress: null, cancellationToken: default);
    }

    public RepairReport Repair(
        string corePath,
        string password,
        CoreAccessOptions? accessOptions = null,
        IProgress<HyveOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        _ = Authenticate(corePath, password, accessOptions);
        var before = Verify(corePath, password, accessOptions, progress, cancellationToken);
        if (before.Status == IntegrityStatus.Healthy)
        {
            return new RepairReport(before.Status, IntegrityStatus.Healthy, [], [], []);
        }

        using var index = ArchiveIndex.Open(corePath);
        var chunkLookup = index.GetChunks().ToDictionary(chunk => chunk.Id, StringComparer.Ordinal);
        var repaired = new List<string>();
        var unrepaired = new List<string>();
        var repairTargets = before.MissingChunks.Concat(before.CorruptedChunks).Distinct().ToArray();

        for (var i = 0; i < repairTargets.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunkId = repairTargets[i];
            Report(progress, "repair", "repairing chunk", i, repairTargets.Length, chunkId);
            if (!chunkLookup.TryGetValue(chunkId, out var chunk))
            {
                unrepaired.Add($"{chunkId}: chunk not found in index");
                continue;
            }

            if (!TryRecoverChunkFromShards(corePath, chunk, out var recoveryPayload, out var recoveryIssue))
            {
                unrepaired.Add($"{chunkId}: {recoveryIssue}");
                continue;
            }

            File.WriteAllBytes(ChunkPath(corePath, chunkId), recoveryPayload);
            RestoreRecoveryShards(corePath, chunkId, recoveryPayload);
            repaired.Add(chunkId);
        }

        if (repaired.Count == 0 && unrepaired.Count == 0)
        {
            foreach (var chunk in chunkLookup.Values)
            {
                var chunkPath = ChunkPath(corePath, chunk.Id);
                if (!File.Exists(chunkPath))
                {
                    continue;
                }

                cancellationToken.ThrowIfCancellationRequested();
                var payload = File.ReadAllBytes(chunkPath);
                if (!string.Equals(Sha256Hex(payload), chunk.Hash, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (RestoreRecoveryShards(corePath, chunk.Id, payload))
                {
                    repaired.Add($"{chunk.Id}: recovery shards");
                }
            }
        }

        var after = Verify(corePath, password, accessOptions, progress, cancellationToken);
        Report(progress, "repair", after.Status.ToString(), repairTargets.Length, repairTargets.Length, corePath);
        return new RepairReport(before.Status, after.Status, repaired, unrepaired, after.PsoIssues);
    }

    public IReadOnlyList<RestoredFile> Restore(string corePath, string outputPath, string password)
    {
        return Restore(corePath, outputPath, password, accessOptions: null, progress: null, cancellationToken: default);
    }

    public IReadOnlyList<RestoredFile> Restore(
        string corePath,
        string outputPath,
        string password,
        CoreAccessOptions? accessOptions = null,
        IProgress<HyveOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var key = Authenticate(corePath, password, accessOptions);
        var report = Verify(corePath, password, accessOptions, progress, cancellationToken);
        if (report.Status != IntegrityStatus.Healthy)
        {
            throw new InvalidOperationException($"Cannot restore unhealthy core: {report.Status}");
        }

        Directory.CreateDirectory(outputPath);
        using var index = ArchiveIndex.Open(corePath);
        var restored = new List<RestoredFile>();
        var files = index.GetFiles();

        for (var i = 0; i < files.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = files[i];
            Report(progress, "restore", "restoring file", i, files.Count, file.Path);
            var destination = Path.Combine(outputPath, file.Path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? outputPath);
            var tempDestination = $"{destination}.hyverestore.tmp";
            if (File.Exists(tempDestination))
            {
                File.Delete(tempDestination);
            }

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var destinationStream = new HashingWriteStream(File.Create(tempDestination), hash))
            using (var compressedSource = new DecryptedChunkReadStream(corePath, file.Id, key, index.GetChunksForFile(file.Id)))
            using (var decompressionStream = _compression.CreateDecompressionStream(compressedSource))
            {
                CopyStream(decompressionStream, destinationStream, cancellationToken);
                destinationStream.Flush();
            }

            var restoredHash = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            if (!string.Equals(restoredHash, file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(tempDestination);
                throw new InvalidOperationException($"Restored hash mismatch for {file.Path}");
            }

            File.Move(tempDestination, destination, overwrite: true);
            restored.Add(new RestoredFile(file.Id, destination, restoredHash));
            Report(progress, "restore", "file restored", i + 1, files.Count, file.Path);
        }

        Report(progress, "restore", "complete", files.Count, files.Count, outputPath);
        return restored;
    }

    public IReadOnlyList<FileRecord> ListFiles(string corePath, string password)
    {
        return ListFiles(corePath, password, accessOptions: null);
    }

    public IReadOnlyList<FileRecord> ListFiles(string corePath, string password, CoreAccessOptions? accessOptions)
    {
        _ = Authenticate(corePath, password, accessOptions);
        using var index = ArchiveIndex.Open(corePath);
        index.Initialize();
        return index.GetFiles();
    }

    public CoreInspectionReport Inspect(string corePath, string password)
    {
        return Inspect(corePath, password, accessOptions: null, progress: null, cancellationToken: default);
    }

    public CoreInspectionReport Inspect(
        string corePath,
        string password,
        CoreAccessOptions? accessOptions = null,
        IProgress<HyveOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        _ = Authenticate(corePath, password, accessOptions);
        var manifest = ReadJson<CoreManifest>(Path.Combine(corePath, "core_manifest.json"));
        var recoveryPolicy = ReadRecoveryPolicy(corePath);
        var integrity = Verify(corePath, password, accessOptions, progress, cancellationToken);
        using var index = ArchiveIndex.Open(corePath);
        index.Initialize();

        var files = index.GetFiles();
        var chunks = index.GetChunks();
        var psoSummaries = new List<PsoInspection>();
        var encryptedBytes = 0L;
        var recoveryBytes = 0L;
        var validRecoveryShards = 0;
        var missingRecoveryShards = 0;
        var corruptedRecoveryShards = 0;

        foreach (var chunk in chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunkPath = ChunkPath(corePath, chunk.Id);
            if (File.Exists(chunkPath))
            {
                encryptedBytes += new FileInfo(chunkPath).Length;
            }

            var psoPath = PsoPath(corePath, chunk.Id);
            if (File.Exists(psoPath))
            {
                var pso = ReadJson<PatternSignatureObject>(psoPath);
                var payloadSize = File.Exists(chunkPath) ? new FileInfo(chunkPath).Length : 0;
                psoSummaries.Add(new PsoInspection(
                    pso.PsoId,
                    pso.ChunkId,
                    pso.EntropyScore,
                    payloadSize,
                    pso.ChunkHash));
            }

            var shardStats = InspectRecoveryShards(corePath, chunk.Id, recoveryPolicy);
            recoveryBytes += shardStats.StoredBytes;
            validRecoveryShards += shardStats.ValidShards;
            missingRecoveryShards += shardStats.MissingShards;
            corruptedRecoveryShards += shardStats.CorruptedShards;
        }

        var entropyScores = psoSummaries.Select(pso => pso.EntropyScore).ToArray();
        var averageEntropy = entropyScores.Length == 0 ? 0 : Math.Round(entropyScores.Average(), 6);
        var minEntropy = entropyScores.Length == 0 ? 0 : entropyScores.Min();
        var maxEntropy = entropyScores.Length == 0 ? 0 : entropyScores.Max();

        return new CoreInspectionReport(
            manifest,
            integrity.Status,
            files.Count,
            chunks.Count,
            files.Sum(file => file.Size),
            encryptedBytes,
            recoveryBytes,
            recoveryPolicy.DataShards,
            recoveryPolicy.ParityShards,
            validRecoveryShards,
            missingRecoveryShards,
            corruptedRecoveryShards,
            averageEntropy,
            minEntropy,
            maxEntropy,
            psoSummaries,
            integrity.MissingChunks.Concat(integrity.CorruptedChunks).Concat(integrity.PsoIssues).ToArray());
    }

    private static byte[] DeriveKey(byte[] secret, byte[] salt, CoreCreationOptions options)
    {
        return DeriveKey(
            secret,
            salt,
            options.KeyDerivation,
            options.Pbkdf2Iterations,
            options.Argon2MemoryKb,
            options.Argon2Iterations,
            options.Argon2Parallelism);
    }

    private static byte[] DeriveKey(byte[] secret, byte[] salt, EncryptionConfig config)
    {
        var mode = KeyDerivationModeExtensions.FromConfigName(config.KeyDerivation);
        return DeriveKey(
            secret,
            salt,
            mode,
            mode == KeyDerivationMode.Argon2id ? Pbkdf2Iterations : config.Iterations,
            config.Argon2MemoryKb ?? Argon2MemoryKb,
            mode == KeyDerivationMode.Argon2id ? config.Iterations : config.Argon2Iterations ?? Argon2Iterations,
            config.Argon2Parallelism ?? Argon2Parallelism);
    }

    private static byte[] DeriveKey(
        byte[] secret,
        byte[] salt,
        KeyDerivationMode mode,
        int pbkdf2Iterations,
        int argon2MemoryKb,
        int argon2Iterations,
        int argon2Parallelism)
    {
        return mode switch
        {
            KeyDerivationMode.Argon2id => DeriveArgon2id(secret, salt, argon2MemoryKb, argon2Iterations, argon2Parallelism),
            _ => Rfc2898DeriveBytes.Pbkdf2(secret, salt, pbkdf2Iterations, HashAlgorithmName.SHA256, KeySize)
        };
    }

    private static byte[] DeriveArgon2id(byte[] secret, byte[] salt, int memoryKb, int iterations, int parallelism)
    {
        var argon2 = new Argon2id(secret)
        {
            Salt = salt,
            MemorySize = Math.Max(8192, memoryKb),
            Iterations = Math.Max(1, iterations),
            DegreeOfParallelism = Math.Max(1, parallelism)
        };
        return argon2.GetBytes(KeySize);
    }

    private static PreparedChunk PrepareEncryptedChunk(
        string corePath,
        byte[] key,
        RecoveryPolicy recoveryPolicy,
        string fileId,
        string chunkId,
        int sequence,
        byte[] compressedChunk,
        IProgress<HyveOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var ciphertext = new byte[compressedChunk.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(key, TagSize))
        {
            aes.Encrypt(nonce, compressedChunk, ciphertext, tag, Encoding.UTF8.GetBytes(fileId));
        }

        var chunkPayload = PackEncryptedChunk(nonce, tag, ciphertext);
        var chunkHash = Sha256Hex(chunkPayload);
        File.WriteAllBytes(ChunkPath(corePath, chunkId), chunkPayload);
        cancellationToken.ThrowIfCancellationRequested();
        WriteRecoveryShards(corePath, chunkId, chunkPayload, recoveryPolicy);

        var number = chunkId.Split('-').Last();
        var psoId = $"PSO-{number}";
        var pso = PatternSignatureObject.FromChunk(psoId, chunkId, chunkPayload, chunkHash);
        WriteJson(Path.Combine(corePath, "pso", $"{psoId.ToLowerInvariant().Replace("-", "_")}.json"), pso);
        Report(progress, "add", "wrote chunk", sequence, null, chunkId);
        return new PreparedChunk(new ChunkRecord(chunkId, fileId, sequence, chunkHash), pso);
    }

    private static void WriteAddTransaction(string corePath, AddTransaction transaction)
    {
        Directory.CreateDirectory(Path.Combine(corePath, "staging"));
        WriteJson(AddTransactionPath(corePath, transaction.Id), transaction);
    }

    private static void DeleteAddTransaction(string corePath, AddTransaction transaction)
    {
        var path = AddTransactionPath(corePath, transaction.Id);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static string AddTransactionPath(string corePath, string transactionId)
    {
        return Path.Combine(corePath, "staging", $"{transactionId}.add.json");
    }

    private static void RecoverIncompleteTransactions(string corePath, byte[]? key)
    {
        var stagingDirectory = Path.Combine(corePath, "staging");
        if (!Directory.Exists(stagingDirectory))
        {
            return;
        }

        var transactionPaths = Directory.EnumerateFiles(stagingDirectory, "*.add.json").Order().ToArray();
        if (transactionPaths.Length == 0)
        {
            return;
        }

        using var index = ArchiveIndex.Open(corePath);
        index.Initialize();
        foreach (var path in transactionPaths)
        {
            var transaction = ReadJson<AddTransaction>(path);
            RollbackAddTransaction(corePath, index, transaction);
            File.Delete(path);
        }

        WriteIntegrityState(corePath, key);
    }

    private static void RollbackAddTransaction(string corePath, ArchiveIndex index, AddTransaction transaction)
    {
        index.DeleteAddedAfter(transaction.StartFileCount, transaction.StartChunkCount);

        DeleteNumberedFiles(Path.Combine(corePath, "files"), "file_", ".meta.json", transaction.StartFileCount);
        DeleteNumberedFiles(Path.Combine(corePath, "chunks"), "chunk_", ".bin", transaction.StartChunkCount);
        DeleteNumberedFiles(Path.Combine(corePath, "pso"), "pso_", ".json", transaction.StartChunkCount);

        var recoveryDirectory = Path.Combine(corePath, "recovery");
        if (Directory.Exists(recoveryDirectory))
        {
            foreach (var directory in Directory.EnumerateDirectories(recoveryDirectory, "chunk_*"))
            {
                if (TryReadNumber(Path.GetFileName(directory), "chunk_", out var number) &&
                    number > transaction.StartChunkCount)
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }
    }

    private static void DeleteNumberedFiles(string directory, string prefix, string suffix, int keepThroughNumber)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(directory, $"{prefix}*{suffix}"))
        {
            var name = Path.GetFileName(file);
            if (TryReadNumber(name[..^suffix.Length], prefix, out var number) && number > keepThroughNumber)
            {
                File.Delete(file);
            }
        }
    }

    private static bool TryReadNumber(string value, string prefix, out int number)
    {
        number = 0;
        return value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
               int.TryParse(value[prefix.Length..], out number);
    }

    private static byte[] Authenticate(string corePath, string password, CoreAccessOptions? accessOptions)
    {
        var config = ReadJson<EncryptionConfig>(Path.Combine(corePath, "encryption.json"));
        var keyFileBytes = ReadAuthenticationKeyFile(config, accessOptions);
        var secret = BuildSecretMaterial(password, keyFileBytes);
        var key = DeriveKey(secret, Convert.FromBase64String(config.Salt), config);
        var checkCiphertext = Convert.FromBase64String(config.CheckCiphertext);
        var plaintext = new byte[checkCiphertext.Length];
        using var aes = new AesGcm(key, TagSize);
        try
        {
            aes.Decrypt(
                Convert.FromBase64String(config.CheckNonce),
                checkCiphertext,
                Convert.FromBase64String(config.CheckTag),
                plaintext);
        }
        catch (CryptographicException ex)
        {
            throw new UnauthorizedAccessException("Password authentication failed.", ex);
        }

        if (Encoding.UTF8.GetString(plaintext) != "HYVE-DATA-CORE!")
        {
            throw new UnauthorizedAccessException("Password authentication failed.");
        }

        return key;
    }

    private static byte[]? ReadAuthenticationKeyFile(EncryptionConfig config, CoreAccessOptions? accessOptions)
    {
        if (!config.RequiresKeyFile)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(accessOptions?.KeyFilePath))
        {
            throw new UnauthorizedAccessException("This core requires a keyfile.");
        }

        var bytes = File.ReadAllBytes(accessOptions.KeyFilePath);
        var hash = Sha256Hex(bytes);
        if (!string.IsNullOrWhiteSpace(config.KeyFileSha256) &&
            !CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(hash),
                Convert.FromHexString(config.KeyFileSha256)))
        {
            throw new UnauthorizedAccessException("Keyfile authentication failed.");
        }

        return bytes;
    }

    private static byte[] BuildSecretMaterial(string password, byte[]? keyFileBytes)
    {
        var passwordBytes = Encoding.UTF8.GetBytes(password);
        var keyFileHash = keyFileBytes is null ? [] : SHA256.HashData(keyFileBytes);
        using var sha = SHA512.Create();
        HashBytes(sha, Encoding.UTF8.GetBytes("HYVE-DATA-CORE-KDF-v1"));
        HashBytes(sha, passwordBytes);
        HashBytes(sha, keyFileHash);
        sha.TransformFinalBlock([], 0, 0);
        return sha.Hash ?? throw new CryptographicException("Could not build key material.");
    }

    private static void HashBytes(HashAlgorithm hash, byte[] bytes)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length);
        var lengthBytes = length.ToArray();
        hash.TransformBlock(lengthBytes, 0, lengthBytes.Length, null, 0);
        if (bytes.Length > 0)
        {
            hash.TransformBlock(bytes, 0, bytes.Length, null, 0);
        }
    }

    private static IEnumerable<string> ResolveInputFiles(string inputPath)
    {
        if (File.Exists(inputPath))
        {
            yield return Path.GetFullPath(inputPath);
            yield break;
        }

        if (Directory.Exists(inputPath))
        {
            foreach (var file in Directory.EnumerateFiles(inputPath, "*", SearchOption.AllDirectories).Order())
            {
                yield return Path.GetFullPath(file);
            }
        }
    }

    private static IEnumerable<byte[]> Chunk(byte[] data, int chunkSize)
    {
        if (data.Length == 0)
        {
            yield return [];
            yield break;
        }

        for (var offset = 0; offset < data.Length; offset += chunkSize)
        {
            var length = Math.Min(chunkSize, data.Length - offset);
            var chunk = new byte[length];
            Buffer.BlockCopy(data, offset, chunk, 0, length);
            yield return chunk;
        }
    }

    private static byte[] PackEncryptedChunk(byte[] nonce, byte[] tag, byte[] ciphertext)
    {
        var payload = new byte[4 + nonce.Length + tag.Length + ciphertext.Length];
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0, 4), ciphertext.Length);
        Buffer.BlockCopy(nonce, 0, payload, 4, nonce.Length);
        Buffer.BlockCopy(tag, 0, payload, 4 + nonce.Length, tag.Length);
        Buffer.BlockCopy(ciphertext, 0, payload, 4 + nonce.Length + tag.Length, ciphertext.Length);
        return payload;
    }

    private static (byte[] Nonce, byte[] Tag, byte[] Ciphertext) UnpackEncryptedChunk(byte[] payload)
    {
        if (payload.Length < 4 + NonceSize + TagSize)
        {
            throw new InvalidDataException("Encrypted chunk is too small.");
        }

        var ciphertextLength = BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(0, 4));
        if (ciphertextLength != payload.Length - 4 - NonceSize - TagSize)
        {
            throw new InvalidDataException("Encrypted chunk length header is invalid.");
        }

        var nonce = payload.AsSpan(4, NonceSize).ToArray();
        var tag = payload.AsSpan(4 + NonceSize, TagSize).ToArray();
        var ciphertext = payload.AsSpan(4 + NonceSize + TagSize).ToArray();
        return (nonce, tag, ciphertext);
    }

    private static string ChunkPath(string corePath, string chunkId)
    {
        return Path.Combine(corePath, "chunks", $"{chunkId.ToLowerInvariant().Replace("-", "_")}.bin");
    }

    private static string PsoPath(string corePath, string chunkId)
    {
        var number = chunkId.Split('-').Last();
        return Path.Combine(corePath, "pso", $"pso_{number}.json");
    }

    private static string RecoveryDirectoryPath(string corePath, string chunkId)
    {
        return Path.Combine(corePath, "recovery", chunkId.ToLowerInvariant().Replace("-", "_"));
    }

    private static string RecoveryManifestPath(string corePath, string chunkId)
    {
        return Path.Combine(RecoveryDirectoryPath(corePath, chunkId), "recovery_manifest.json");
    }

    private static void WriteRecoveryShards(string corePath, string chunkId, byte[] chunkPayload, RecoveryPolicy recoveryPolicy)
    {
        var shardSet = new ReedSolomonCodec(recoveryPolicy.DataShards, recoveryPolicy.ParityShards).Encode(chunkPayload);
        var recoveryDirectory = RecoveryDirectoryPath(corePath, chunkId);
        Directory.CreateDirectory(recoveryDirectory);
        foreach (var file in Directory.EnumerateFiles(recoveryDirectory))
        {
            File.Delete(file);
        }

        var shardInfos = new List<RecoveryShardInfo>();
        for (var i = 0; i < shardSet.Shards.Count; i++)
        {
            var role = i < shardSet.DataShardCount ? "data" : "parity";
            var roleIndex = i < shardSet.DataShardCount ? i : i - shardSet.DataShardCount;
            var fileName = $"{role}_{roleIndex:00}.shard";
            var path = Path.Combine(recoveryDirectory, fileName);
            File.WriteAllBytes(path, shardSet.Shards[i]);
            shardInfos.Add(new RecoveryShardInfo(i, role, fileName, Sha256Hex(shardSet.Shards[i])));
        }

        WriteJson(RecoveryManifestPath(corePath, chunkId), new RecoveryManifest(
            "Reed-Solomon GF(256)",
            chunkId,
            chunkPayload.Length,
            shardSet.DataShardCount,
            shardSet.ParityShardCount,
            shardSet.ShardSize,
            shardInfos));
    }

    private static IReadOnlyList<string> ValidateRecoveryShards(string corePath, string chunkId)
    {
        var issues = new List<string>();
        var manifestPath = RecoveryManifestPath(corePath, chunkId);
        if (!File.Exists(manifestPath))
        {
            issues.Add($"{chunkId}: missing Reed-Solomon recovery manifest");
            return issues;
        }

        var manifest = ReadJson<RecoveryManifest>(manifestPath);
        foreach (var shard in manifest.Shards)
        {
            var shardPath = Path.Combine(RecoveryDirectoryPath(corePath, chunkId), shard.FileName);
            if (!File.Exists(shardPath))
            {
                issues.Add($"{chunkId}: missing recovery shard {shard.FileName}");
                continue;
            }

            var hash = Sha256Hex(File.ReadAllBytes(shardPath));
            if (!string.Equals(hash, shard.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                issues.Add($"{chunkId}: recovery shard hash mismatch {shard.FileName}");
            }
        }

        return issues;
    }

    private static bool TryRecoverChunkFromShards(
        string corePath,
        ChunkRecord chunk,
        out byte[] recoveredPayload,
        out string issue)
    {
        recoveredPayload = [];
        issue = string.Empty;
        var manifestPath = RecoveryManifestPath(corePath, chunk.Id);
        if (!File.Exists(manifestPath))
        {
            issue = "Reed-Solomon recovery manifest missing";
            return false;
        }

        var manifest = ReadJson<RecoveryManifest>(manifestPath);
        var totalShards = manifest.DataShards + manifest.ParityShards;
        var shards = new byte[totalShards][];
        foreach (var shardInfo in manifest.Shards)
        {
            var shardPath = Path.Combine(RecoveryDirectoryPath(corePath, chunk.Id), shardInfo.FileName);
            if (!File.Exists(shardPath))
            {
                continue;
            }

            var shard = File.ReadAllBytes(shardPath);
            var hash = Sha256Hex(shard);
            if (!string.Equals(hash, shardInfo.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            shards[shardInfo.Index] = shard;
        }

        if (shards.Count(shard => shard is not null) < manifest.DataShards)
        {
            issue = $"not enough valid Reed-Solomon shards; need {manifest.DataShards}";
            return false;
        }

        var codec = new ReedSolomonCodec(manifest.DataShards, manifest.ParityShards);
        recoveredPayload = codec.Decode(shards, manifest.OriginalLength, manifest.ShardSize);
        var recoveredHash = Sha256Hex(recoveredPayload);
        if (!CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(recoveredHash),
                Convert.FromHexString(chunk.Hash)))
        {
            recoveredPayload = [];
            issue = "recovered payload hash mismatch";
            return false;
        }

        return true;
    }

    private static bool RestoreRecoveryShards(string corePath, string chunkId, byte[] chunkPayload)
    {
        var manifestPath = RecoveryManifestPath(corePath, chunkId);
        if (!File.Exists(manifestPath))
        {
            WriteRecoveryShards(corePath, chunkId, chunkPayload, ReadRecoveryPolicy(corePath));
            return true;
        }

        var manifest = ReadJson<RecoveryManifest>(manifestPath);
        var codec = new ReedSolomonCodec(manifest.DataShards, manifest.ParityShards);
        var shardSet = codec.Encode(chunkPayload);
        var changed = false;

        foreach (var shardInfo in manifest.Shards)
        {
            var shardPath = Path.Combine(RecoveryDirectoryPath(corePath, chunkId), shardInfo.FileName);
            var expectedShard = shardSet.Shards[shardInfo.Index];
            var shouldWrite = !File.Exists(shardPath) ||
                              !string.Equals(Sha256Hex(File.ReadAllBytes(shardPath)), shardInfo.Sha256, StringComparison.OrdinalIgnoreCase);
            if (!shouldWrite)
            {
                continue;
            }

            File.WriteAllBytes(shardPath, expectedShard);
            changed = true;
        }

        return changed;
    }

    private static RecoveryShardStats InspectRecoveryShards(string corePath, string chunkId, RecoveryPolicy recoveryPolicy)
    {
        var manifestPath = RecoveryManifestPath(corePath, chunkId);
        if (!File.Exists(manifestPath))
        {
            return new RecoveryShardStats(0, recoveryPolicy.DataShards + recoveryPolicy.ParityShards, 0, 0);
        }

        var manifest = ReadJson<RecoveryManifest>(manifestPath);
        var valid = 0;
        var missing = 0;
        var corrupted = 0;
        var storedBytes = 0L;

        foreach (var shardInfo in manifest.Shards)
        {
            var shardPath = Path.Combine(RecoveryDirectoryPath(corePath, chunkId), shardInfo.FileName);
            if (!File.Exists(shardPath))
            {
                missing++;
                continue;
            }

            var shardBytes = File.ReadAllBytes(shardPath);
            storedBytes += shardBytes.LongLength;
            var hash = Sha256Hex(shardBytes);
            if (string.Equals(hash, shardInfo.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                valid++;
            }
            else
            {
                corrupted++;
            }
        }

        return new RecoveryShardStats(valid, missing, corrupted, storedBytes);
    }

    private static string GetPortableRelativePath(string baseDirectory, string path)
    {
        var relative = Path.GetRelativePath(baseDirectory, path);
        return relative.Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');
    }

    private static string Sha256Hex(byte[] bytes)
    {
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    private static string Sha256FileHex(string path, CancellationToken cancellationToken = default)
    {
        using var sha = SHA256.Create();
        using var file = File.OpenRead(path);
        var buffer = new byte[128 * 1024];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = file.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                break;
            }

            sha.TransformBlock(buffer, 0, read, null, 0);
        }

        sha.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(sha.Hash ?? []).ToLowerInvariant();
    }

    private static void CopyStream(Stream input, Stream output, CancellationToken cancellationToken)
    {
        var buffer = new byte[128 * 1024];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = input.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                break;
            }

            output.Write(buffer, 0, read);
        }
    }

    private static IReadOnlyList<PreparedChunk> WaitForPreparedChunks(
        IReadOnlyList<Task<PreparedChunk>> tasks,
        bool ignoreFailures = false)
    {
        if (tasks.Count == 0)
        {
            return [];
        }

        try
        {
            Task.WaitAll([.. tasks]);
        }
        catch when (ignoreFailures)
        {
            return [];
        }

        return tasks.Select(task => task.GetAwaiter().GetResult()).ToArray();
    }

    private static int GetChunkWorkerCount()
    {
        return Math.Clamp(Environment.ProcessorCount, 1, MaxChunkWorkers);
    }

    private static void Report(
        IProgress<HyveOperationProgress>? progress,
        string operation,
        string phase,
        int? completed = null,
        int? total = null,
        string? item = null)
    {
        progress?.Report(new HyveOperationProgress(operation, phase, completed, total, item, DateTimeOffset.UtcNow));
    }

    private static void WriteJson<T>(string path, T value)
    {
        File.WriteAllText(path, JsonSerializer.Serialize(value, JsonOptions));
    }

    private static T ReadJson<T>(string path)
    {
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ??
               throw new InvalidDataException($"Could not parse {path}");
    }

    private static RecoveryPolicy ReadRecoveryPolicy(string corePath)
    {
        var path = Path.Combine(corePath, "recovery_policy.json");
        return File.Exists(path) ? ReadJson<RecoveryPolicy>(path) : RecoveryPolicy.Standard;
    }

    private static void WriteIntegrityState(string corePath, byte[]? key)
    {
        Directory.CreateDirectory(Path.Combine(corePath, "integrity"));
        File.WriteAllText(Path.Combine(corePath, "integrity", "index_digest.sig"), ComputeIndexDigest(corePath));
        File.WriteAllText(Path.Combine(corePath, "integrity", "root_hash.sig"), ComputeRootHash(corePath));
        if (key is not null)
        {
            WriteManifestSignature(corePath, key);
        }
    }

    private static string ComputeIndexDigest(string corePath)
    {
        using var sha = SHA256.Create();
        using var index = ArchiveIndex.Open(corePath);
        index.Initialize();

        foreach (var file in index.GetFiles())
        {
            HashLine(sha, $"file|{file.Id}|{file.Path}|{file.Size}|{file.Sha256}");
        }

        foreach (var chunk in index.GetChunks())
        {
            HashLine(sha, $"chunk|{chunk.Id}|{chunk.FileId}|{chunk.Sequence}|{chunk.Hash}");
        }

        foreach (var pso in index.GetPsoRecords())
        {
            HashLine(sha, $"pso|{pso.Id}|{pso.ChunkId}|{pso.Entropy:0.000000}|{pso.FrequencyMap}");
        }

        sha.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(sha.Hash ?? []).ToLowerInvariant();
    }

    private static void HashLine(HashAlgorithm hash, string line)
    {
        var bytes = Encoding.UTF8.GetBytes($"{line}\n");
        hash.TransformBlock(bytes, 0, bytes.Length, null, 0);
    }

    private static string ComputeRootHash(string corePath)
    {
        using var sha = SHA256.Create();
        foreach (var path in Directory.EnumerateFiles(corePath, "*", SearchOption.AllDirectories)
                     .Where(path => !path.EndsWith(Path.Combine("integrity", "root_hash.sig"), StringComparison.OrdinalIgnoreCase))
                     .Where(path => !path.EndsWith(Path.Combine("integrity", "manifest_signature.json"), StringComparison.OrdinalIgnoreCase))
                     .Where(path => !string.Equals(Path.GetFileName(path), "file_index.db", StringComparison.OrdinalIgnoreCase))
                     .Where(path => !Path.GetRelativePath(corePath, path).StartsWith("staging", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(path => Path.GetRelativePath(corePath, path), StringComparer.Ordinal))
        {
            var relative = Encoding.UTF8.GetBytes(Path.GetRelativePath(corePath, path).Replace('\\', '/'));
            sha.TransformBlock(relative, 0, relative.Length, null, 0);
            var bytes = File.ReadAllBytes(path);
            sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
        }

        sha.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(sha.Hash ?? []).ToLowerInvariant();
    }

    private static void WriteManifestSignature(string corePath, byte[] key)
    {
        var signature = ComputeManifestSignature(corePath, key);
        WriteJson(Path.Combine(corePath, "integrity", "manifest_signature.json"), new ManifestSignature(
            "HMAC-SHA256",
            "core-manifest+encryption+recovery-policy+integrity",
            signature,
            DateTimeOffset.UtcNow));
    }

    private static IReadOnlyList<string> ValidateManifestSignature(string corePath, byte[] key)
    {
        var signaturePath = Path.Combine(corePath, "integrity", "manifest_signature.json");
        if (!File.Exists(signaturePath))
        {
            return ["manifest signature missing"];
        }

        var stored = ReadJson<ManifestSignature>(signaturePath);
        if (!string.Equals(stored.Algorithm, "HMAC-SHA256", StringComparison.OrdinalIgnoreCase))
        {
            return [$"unsupported manifest signature algorithm {stored.Algorithm}"];
        }

        var actual = ComputeManifestSignature(corePath, key);
        return CryptographicOperations.FixedTimeEquals(
            Convert.FromHexString(actual),
            Convert.FromHexString(stored.Signature))
            ? []
            : ["manifest signature mismatch"];
    }

    private static string ComputeManifestSignature(string corePath, byte[] key)
    {
        using var hmac = new HMACSHA256(key);
        foreach (var relativePath in ManifestSignatureFiles())
        {
            var fullPath = Path.Combine(corePath, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
            {
                continue;
            }

            var relativeBytes = Encoding.UTF8.GetBytes(relativePath);
            hmac.TransformBlock(relativeBytes, 0, relativeBytes.Length, null, 0);
            hmac.TransformBlock([0], 0, 1, null, 0);
            var bytes = File.ReadAllBytes(fullPath);
            hmac.TransformBlock(bytes, 0, bytes.Length, null, 0);
            hmac.TransformBlock([0], 0, 1, null, 0);
        }

        hmac.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(hmac.Hash ?? []).ToLowerInvariant();
    }

    private static IReadOnlyList<string> ManifestSignatureFiles()
    {
        return
        [
            "core_manifest.json",
            "encryption.json",
            "recovery_policy.json",
            "integrity/index_digest.sig",
            "integrity/root_hash.sig"
        ];
    }

    private sealed class ChunkWriterStream : Stream
    {
        private readonly byte[] _buffer;
        private readonly Action<byte[]> _writeChunk;
        private int _position;
        private bool _disposed;

        public ChunkWriterStream(int chunkSize, Action<byte[]> writeChunk)
        {
            _buffer = new byte[chunkSize];
            _writeChunk = writeChunk;
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Write(buffer.AsSpan(offset, count));
        }

        public override void Write(ReadOnlySpan<byte> source)
        {
            while (!source.IsEmpty)
            {
                var available = _buffer.Length - _position;
                var toCopy = Math.Min(available, source.Length);
                source[..toCopy].CopyTo(_buffer.AsSpan(_position));
                _position += toCopy;
                source = source[toCopy..];

                if (_position == _buffer.Length)
                {
                    FlushChunk(_buffer);
                    _position = 0;
                }
            }
        }

        public override void Flush()
        {
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed && disposing && _position > 0)
            {
                var finalChunk = new byte[_position];
                Buffer.BlockCopy(_buffer, 0, finalChunk, 0, _position);
                FlushChunk(finalChunk);
                _position = 0;
            }

            _disposed = true;
            base.Dispose(disposing);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        private void FlushChunk(byte[] chunk)
        {
            var payload = chunk.Length == _buffer.Length ? chunk.ToArray() : chunk;
            _writeChunk(payload);
        }
    }

    private sealed class DecryptedChunkReadStream : Stream
    {
        private readonly string _corePath;
        private readonly string _fileId;
        private readonly byte[] _key;
        private readonly IEnumerator<ChunkRecord> _chunks;
        private byte[] _current = [];
        private int _position;
        private bool _disposed;

        public DecryptedChunkReadStream(string corePath, string fileId, byte[] key, IEnumerable<ChunkRecord> chunks)
        {
            _corePath = corePath;
            _fileId = fileId;
            _key = key;
            _chunks = chunks.GetEnumerator();
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return Read(buffer.AsSpan(offset, count));
        }

        public override int Read(Span<byte> destination)
        {
            if (destination.IsEmpty)
            {
                return 0;
            }

            var totalRead = 0;
            while (!destination.IsEmpty)
            {
                if (_position >= _current.Length && !LoadNextChunk())
                {
                    break;
                }

                var available = _current.Length - _position;
                var toCopy = Math.Min(available, destination.Length);
                _current.AsSpan(_position, toCopy).CopyTo(destination);
                _position += toCopy;
                destination = destination[toCopy..];
                totalRead += toCopy;
            }

            return totalRead;
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                _chunks.Dispose();
            }

            _disposed = true;
            base.Dispose(disposing);
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        private bool LoadNextChunk()
        {
            if (!_chunks.MoveNext())
            {
                _current = [];
                _position = 0;
                return false;
            }

            var payload = File.ReadAllBytes(ChunkPath(_corePath, _chunks.Current.Id));
            var (nonce, tag, ciphertext) = UnpackEncryptedChunk(payload);
            var plainChunk = new byte[ciphertext.Length];
            using (var aes = new AesGcm(_key, TagSize))
            {
                aes.Decrypt(nonce, ciphertext, tag, plainChunk, Encoding.UTF8.GetBytes(_fileId));
            }

            _current = plainChunk;
            _position = 0;
            return true;
        }
    }

    private sealed class HashingWriteStream : Stream
    {
        private readonly Stream _inner;
        private readonly IncrementalHash _hash;

        public HashingWriteStream(Stream inner, IncrementalHash hash)
        {
            _inner = inner;
            _hash = hash;
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Write(buffer.AsSpan(offset, count));
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            _hash.AppendData(buffer);
            _inner.Write(buffer);
        }

        public override void Flush()
        {
            _inner.Flush();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }
    }
}

public interface ICompressionProvider
{
    byte[] Compress(byte[] data);
    byte[] Decompress(byte[] data);
    Stream CreateCompressionStream(Stream output);
    Stream CreateDecompressionStream(Stream input);
}

public sealed class BrotliCompressionProvider : ICompressionProvider
{
    public byte[] Compress(byte[] data)
    {
        using var output = new MemoryStream();
        using (var brotli = CreateCompressionStream(output))
        {
            brotli.Write(data);
        }

        return output.ToArray();
    }

    public byte[] Decompress(byte[] data)
    {
        using var input = new MemoryStream(data);
        using var brotli = CreateDecompressionStream(input);
        using var output = new MemoryStream();
        brotli.CopyTo(output);
        return output.ToArray();
    }

    public Stream CreateCompressionStream(Stream output)
    {
        return new BrotliStream(output, CompressionLevel.SmallestSize, leaveOpen: true);
    }

    public Stream CreateDecompressionStream(Stream input)
    {
        return new BrotliStream(input, CompressionMode.Decompress, leaveOpen: true);
    }
}

public interface IResonanceDevice { }
public interface IFieldSensor { }
public interface IHardwareEncoder { }
public interface IHardwareReader { }

public sealed class CoreCreationOptions
{
    public RecoveryPolicy RecoveryPolicy { get; init; } = RecoveryPolicy.Standard;
    public KeyDerivationMode KeyDerivation { get; init; } = KeyDerivationMode.Pbkdf2;
    public string? KeyFilePath { get; init; }
    public int Pbkdf2Iterations { get; init; } = 100_000;
    public int Argon2MemoryKb { get; init; } = 64 * 1024;
    public int Argon2Iterations { get; init; } = 3;
    public int Argon2Parallelism { get; init; } = 2;
}

public sealed class CoreAccessOptions
{
    public string? KeyFilePath { get; init; }
}

public enum KeyDerivationMode
{
    Pbkdf2,
    Argon2id
}

public static class KeyDerivationModeExtensions
{
    public static string ToConfigName(this KeyDerivationMode mode)
    {
        return mode == KeyDerivationMode.Argon2id ? "Argon2id" : "PBKDF2";
    }

    public static KeyDerivationMode FromConfigName(string? value)
    {
        return (value ?? "PBKDF2").Trim().ToLowerInvariant() switch
        {
            "argon2id" => KeyDerivationMode.Argon2id,
            "pbkdf2" => KeyDerivationMode.Pbkdf2,
            _ => throw new InvalidDataException($"Unsupported key derivation algorithm '{value}'.")
        };
    }
}

public sealed record HyveOperationProgress(
    string Operation,
    string Phase,
    int? Completed,
    int? Total,
    string? Item,
    DateTimeOffset Timestamp);

public sealed record CoreManifest(
    string Name,
    string Product,
    string Version,
    string FileFormat,
    int ChunkSize,
    DateTimeOffset CreatedAt);

public sealed record EncryptionConfig(
    string Algorithm,
    string Salt,
    int Iterations,
    string KeyDerivation,
    string CheckNonce,
    string CheckCiphertext,
    string CheckTag,
    int? Argon2MemoryKb = null,
    int? Argon2Iterations = null,
    int? Argon2Parallelism = null,
    bool RequiresKeyFile = false,
    string? KeyFileSha256 = null);

public sealed record ManifestSignature(
    string Algorithm,
    string Scope,
    string Signature,
    DateTimeOffset CreatedAt);

public sealed record FileMetadata(
    string FileId,
    string OriginalPath,
    long Size,
    string Sha256,
    DateTime CreatedAt,
    DateTime ModifiedAt);

public sealed record FileRecord(string Id, string Path, long Size, string Sha256);
public sealed record ChunkRecord(string Id, string FileId, int Sequence, string Hash);
public sealed record PsoRecord(string Id, string ChunkId, double Entropy, string FrequencyMap);
public sealed record RestoredFile(string FileId, string Path, string Sha256);
public sealed record AddTransaction(string Id, DateTimeOffset StartedAt, int StartFileCount, int StartChunkCount);
public sealed record RepairReport(
    IntegrityStatus BeforeStatus,
    IntegrityStatus AfterStatus,
    IReadOnlyList<string> RepairedChunks,
    IReadOnlyList<string> UnrepairedChunks,
    IReadOnlyList<string> RemainingIssues);
public sealed record RecoveryPolicy(string Name, int DataShards, int ParityShards)
{
    public static RecoveryPolicy Standard { get; } = new("standard", 4, 2);
    public static RecoveryPolicy Strong { get; } = new("strong", 6, 3);
    public static RecoveryPolicy Max { get; } = new("max", 8, 4);

    public static RecoveryPolicy FromName(string? name)
    {
        return (name ?? Standard.Name).Trim().ToLowerInvariant() switch
        {
            "standard" => Standard,
            "strong" => Strong,
            "max" => Max,
            _ => throw new ArgumentException($"Unknown recovery policy '{name}'. Use standard, strong, or max.")
        };
    }
}
public sealed record RecoveryManifest(
    string Algorithm,
    string ChunkId,
    int OriginalLength,
    int DataShards,
    int ParityShards,
    int ShardSize,
    IReadOnlyList<RecoveryShardInfo> Shards);
public sealed record RecoveryShardInfo(int Index, string Role, string FileName, string Sha256);
internal sealed record PreparedChunk(ChunkRecord Record, PatternSignatureObject Pso);
public sealed record CoreInspectionReport(
    CoreManifest Manifest,
    IntegrityStatus Status,
    int FileCount,
    int ChunkCount,
    long OriginalBytes,
    long EncryptedChunkBytes,
    long RecoveryBytes,
    int RecoveryDataShards,
    int RecoveryParityShards,
    int ValidRecoveryShards,
    int MissingRecoveryShards,
    int CorruptedRecoveryShards,
    double AverageEntropy,
    double MinEntropy,
    double MaxEntropy,
    IReadOnlyList<PsoInspection> PsoSummaries,
    IReadOnlyList<string> Issues);
public sealed record PsoInspection(
    string PsoId,
    string ChunkId,
    double EntropyScore,
    long PayloadSize,
    string ChunkHash);
internal sealed record RecoveryShardStats(int ValidShards, int MissingShards, int CorruptedShards, long StoredBytes);

public enum IntegrityStatus
{
    Healthy,
    MissingChunks,
    CorruptedChunks,
    Unrecoverable
}

public sealed record IntegrityReport(
    IntegrityStatus Status,
    IReadOnlyList<string> MissingChunks,
    IReadOnlyList<string> CorruptedChunks,
    IReadOnlyList<string> PsoIssues);

public sealed record PatternSignatureObject(
    string PsoId,
    string ChunkId,
    double EntropyScore,
    IReadOnlyDictionary<string, int> ByteDistribution,
    IReadOnlyList<int> FrequencyMap,
    string ChunkHash,
    DateTimeOffset CreatedAt)
{
    public static PatternSignatureObject FromChunk(string psoId, string chunkId, byte[] payload, string chunkHash)
    {
        var distribution = new int[256];
        foreach (var value in payload)
        {
            distribution[value]++;
        }

        var buckets = new int[16];
        for (var i = 0; i < distribution.Length; i++)
        {
            buckets[i / 16] += distribution[i];
        }

        var map = Enumerable.Range(0, 256)
            .ToDictionary(i => $"0x{i:X2}", i => distribution[i]);

        return new PatternSignatureObject(
            psoId,
            chunkId,
            CalculateEntropy(distribution, payload.Length),
            map,
            buckets,
            chunkHash,
            DateTimeOffset.UtcNow);
    }

    private static double CalculateEntropy(int[] distribution, int length)
    {
        if (length == 0)
        {
            return 0;
        }

        var entropy = 0d;
        foreach (var count in distribution.Where(count => count > 0))
        {
            var probability = (double)count / length;
            entropy -= probability * Math.Log2(probability);
        }

        return Math.Round(entropy / 8d, 6);
    }
}

internal sealed class ArchiveIndex : IDisposable
{
    private readonly SqliteConnection _connection;

    private ArchiveIndex(string dbPath)
    {
        _connection = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        _connection.Open();
    }

    public static ArchiveIndex Open(string corePath)
    {
        return new ArchiveIndex(Path.Combine(corePath, "file_index.db"));
    }

    public void Initialize()
    {
        Execute("""
            CREATE TABLE IF NOT EXISTS files (
                id TEXT PRIMARY KEY,
                path TEXT,
                size INTEGER,
                sha256 TEXT
            );

            CREATE TABLE IF NOT EXISTS chunks (
                id TEXT PRIMARY KEY,
                file_id TEXT,
                sequence INTEGER,
                hash TEXT
            );

            CREATE TABLE IF NOT EXISTS pso (
                id TEXT PRIMARY KEY,
                chunk_id TEXT,
                entropy REAL,
                frequency_map TEXT
            );
            """);
    }

    public int CountFiles()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM files";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public int NextChunkNumber()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM chunks";
        return Convert.ToInt32(command.ExecuteScalar()) + 1;
    }

    public int CountChunks()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM chunks";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public void InsertFile(FileRecord file)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "INSERT INTO files (id, path, size, sha256) VALUES ($id, $path, $size, $sha256)";
        command.Parameters.AddWithValue("$id", file.Id);
        command.Parameters.AddWithValue("$path", file.Path);
        command.Parameters.AddWithValue("$size", file.Size);
        command.Parameters.AddWithValue("$sha256", file.Sha256);
        command.ExecuteNonQuery();
    }

    public void InsertChunk(ChunkRecord chunk)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "INSERT INTO chunks (id, file_id, sequence, hash) VALUES ($id, $file_id, $sequence, $hash)";
        command.Parameters.AddWithValue("$id", chunk.Id);
        command.Parameters.AddWithValue("$file_id", chunk.FileId);
        command.Parameters.AddWithValue("$sequence", chunk.Sequence);
        command.Parameters.AddWithValue("$hash", chunk.Hash);
        command.ExecuteNonQuery();
    }

    public void InsertPso(PatternSignatureObject pso)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "INSERT INTO pso (id, chunk_id, entropy, frequency_map) VALUES ($id, $chunk_id, $entropy, $frequency_map)";
        command.Parameters.AddWithValue("$id", pso.PsoId);
        command.Parameters.AddWithValue("$chunk_id", pso.ChunkId);
        command.Parameters.AddWithValue("$entropy", pso.EntropyScore);
        command.Parameters.AddWithValue("$frequency_map", JsonSerializer.Serialize(pso.FrequencyMap));
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<FileRecord> GetFiles()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT id, path, size, sha256 FROM files ORDER BY id";
        using var reader = command.ExecuteReader();
        var files = new List<FileRecord>();
        while (reader.Read())
        {
            files.Add(new FileRecord(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.GetString(3)));
        }

        return files;
    }

    public IReadOnlyList<ChunkRecord> GetChunks()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT id, file_id, sequence, hash FROM chunks ORDER BY id";
        return ReadChunks(command);
    }

    public IReadOnlyList<ChunkRecord> GetChunksForFile(string fileId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT id, file_id, sequence, hash FROM chunks WHERE file_id = $file_id ORDER BY sequence";
        command.Parameters.AddWithValue("$file_id", fileId);
        return ReadChunks(command);
    }

    public IReadOnlyList<PsoRecord> GetPsoRecords()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT id, chunk_id, entropy, frequency_map FROM pso ORDER BY id";
        using var reader = command.ExecuteReader();
        var records = new List<PsoRecord>();
        while (reader.Read())
        {
            records.Add(new PsoRecord(reader.GetString(0), reader.GetString(1), reader.GetDouble(2), reader.GetString(3)));
        }

        return records;
    }

    public void DeleteAddedAfter(int fileCount, int chunkCount)
    {
        using var transaction = _connection.BeginTransaction();
        ExecuteInTransaction(transaction, "DELETE FROM pso WHERE CAST(substr(id, 5) AS INTEGER) > $chunk_count", ("$chunk_count", chunkCount));
        ExecuteInTransaction(transaction, "DELETE FROM chunks WHERE CAST(substr(id, 7) AS INTEGER) > $chunk_count", ("$chunk_count", chunkCount));
        ExecuteInTransaction(transaction, "DELETE FROM files WHERE CAST(substr(id, 6) AS INTEGER) > $file_count", ("$file_count", fileCount));
        transaction.Commit();
    }

    public void Dispose()
    {
        _connection.Dispose();
    }

    private static IReadOnlyList<ChunkRecord> ReadChunks(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        var chunks = new List<ChunkRecord>();
        while (reader.Read())
        {
            chunks.Add(new ChunkRecord(reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetString(3)));
        }

        return chunks;
    }

    private void Execute(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private void ExecuteInTransaction(SqliteTransaction transaction, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        }

        command.ExecuteNonQuery();
    }
}
