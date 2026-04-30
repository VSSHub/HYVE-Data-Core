using System.Security.Cryptography;
using System.Text.Json;

namespace Hyve.DataCore.Tests;

public sealed class HyveDataCoreEngineTests
{
    [Fact]
    public void ReedSolomonCodecRecoversFromAnyTwoMissingShards()
    {
        var payload = Enumerable.Range(0, 10_000).Select(i => (byte)(i % 251)).ToArray();
        var codec = new ReedSolomonCodec(4, 2);
        var shardSet = codec.Encode(payload);

        for (var firstMissing = 0; firstMissing < shardSet.Shards.Count; firstMissing++)
        {
            for (var secondMissing = firstMissing + 1; secondMissing < shardSet.Shards.Count; secondMissing++)
            {
                var shards = shardSet.Shards.Select(shard => shard.ToArray()).ToArray();
                shards[firstMissing] = null!;
                shards[secondMissing] = null!;

                var recovered = codec.Decode(shards, payload.Length, shardSet.ShardSize);
                Assert.Equal(payload, recovered);
            }
        }
    }

    [Fact]
    public void AddVerifyAndRestoreRoundTripsFile()
    {
        using var temp = new TemporaryWorkspace();
        var sourceDirectory = Path.Combine(temp.Path, "source");
        var corePath = Path.Combine(temp.Path, "mydata.hyvedata");
        var restorePath = Path.Combine(temp.Path, "restore");
        Directory.CreateDirectory(sourceDirectory);
        var sourceFile = Path.Combine(sourceDirectory, "report.txt");
        File.WriteAllText(sourceFile, "HYVE Data Core stores smarter and restores perfectly.");

        var engine = new HyveDataCoreEngine();
        engine.Create("My Data Core", corePath, "test-password");
        engine.Add(corePath, sourceDirectory, "test-password");

        var report = engine.Verify(corePath, "test-password");
        Assert.Equal(IntegrityStatus.Healthy, report.Status);

        var restored = engine.Restore(corePath, restorePath, "test-password");
        Assert.Single(restored);
        var restoredFile = Path.Combine(restorePath, "report.txt");
        Assert.True(File.Exists(restoredFile));
        Assert.Equal(File.ReadAllText(sourceFile), File.ReadAllText(restoredFile));
        Assert.Equal(Sha256(sourceFile), Sha256(restoredFile));
    }

    [Fact]
    public void StreamingPipelineHandlesLargeMultiChunkFile()
    {
        using var temp = new TemporaryWorkspace();
        var sourceFile = Path.Combine(temp.Path, "large.bin");
        var data = new byte[(HyveDataCoreEngine.DefaultChunkSize * 3) + 321];
        RandomNumberGenerator.Fill(data);
        File.WriteAllBytes(sourceFile, data);
        var corePath = Path.Combine(temp.Path, "mydata.hyvedata");
        var restorePath = Path.Combine(temp.Path, "restore");

        var engine = new HyveDataCoreEngine();
        engine.Create("My Data Core", corePath, "test-password");
        engine.Add(corePath, sourceFile, "test-password");

        var inspection = engine.Inspect(corePath, "test-password");
        Assert.Equal(IntegrityStatus.Healthy, inspection.Status);
        Assert.True(inspection.ChunkCount >= 3);

        engine.Restore(corePath, restorePath, "test-password");
        Assert.Equal(Sha256(sourceFile), Sha256(Path.Combine(restorePath, "large.bin")));
    }

    [Fact]
    public void InspectReportsArchiveStatsAndPsoEntropy()
    {
        using var temp = new TemporaryWorkspace();
        var sourceDirectory = Path.Combine(temp.Path, "source");
        var corePath = Path.Combine(temp.Path, "mydata.hyvedata");
        Directory.CreateDirectory(sourceDirectory);
        File.WriteAllText(Path.Combine(sourceDirectory, "alpha.txt"), "HYVE inspection alpha.");
        File.WriteAllBytes(Path.Combine(sourceDirectory, "beta.bin"), Enumerable.Range(0, 8192).Select(i => (byte)(i % 251)).ToArray());

        var engine = new HyveDataCoreEngine();
        engine.Create("My Data Core", corePath, "test-password");
        engine.Add(corePath, sourceDirectory, "test-password");

        var inspection = engine.Inspect(corePath, "test-password");
        Assert.Equal(IntegrityStatus.Healthy, inspection.Status);
        Assert.Equal("My Data Core", inspection.Manifest.Name);
        Assert.Equal("1.0", inspection.Manifest.Version);
        Assert.Equal(2, inspection.FileCount);
        Assert.Equal(2, inspection.ChunkCount);
        Assert.Equal(6 * inspection.ChunkCount, inspection.ValidRecoveryShards);
        Assert.Equal(0, inspection.MissingRecoveryShards);
        Assert.Equal(0, inspection.CorruptedRecoveryShards);
        Assert.Equal(inspection.ChunkCount, inspection.PsoSummaries.Count);
        Assert.True(inspection.AverageEntropy > 0);
        Assert.Empty(inspection.Issues);
    }

    [Fact]
    public void CreateWithStrongRecoveryPolicyUsesNineShardsPerChunk()
    {
        using var temp = new TemporaryWorkspace();
        var sourceFile = Path.Combine(temp.Path, "policy.bin");
        File.WriteAllBytes(sourceFile, Enumerable.Range(0, 16_384).Select(i => (byte)(i % 251)).ToArray());
        var corePath = Path.Combine(temp.Path, "mydata.hyvedata");

        var engine = new HyveDataCoreEngine();
        engine.Create("My Data Core", corePath, "test-password", RecoveryPolicy.Strong);
        engine.Add(corePath, sourceFile, "test-password");

        var inspection = engine.Inspect(corePath, "test-password");
        Assert.Equal(6, inspection.RecoveryDataShards);
        Assert.Equal(3, inspection.RecoveryParityShards);
        Assert.Equal(9 * inspection.ChunkCount, inspection.ValidRecoveryShards);
        Assert.Equal(0, inspection.MissingRecoveryShards);
        Assert.Equal(0, inspection.CorruptedRecoveryShards);
    }

    [Fact]
    public void VerifyDetectsCorruptedChunkAndRestoreFailsCorrectly()
    {
        using var temp = new TemporaryWorkspace();
        var sourceFile = Path.Combine(temp.Path, "sample.bin");
        File.WriteAllBytes(sourceFile, Enumerable.Range(0, 4096).Select(i => (byte)(i % 251)).ToArray());
        var corePath = Path.Combine(temp.Path, "mydata.hyvedata");

        var engine = new HyveDataCoreEngine();
        engine.Create("My Data Core", corePath, "test-password");
        engine.Add(corePath, sourceFile, "test-password");

        var chunk = Directory.EnumerateFiles(Path.Combine(corePath, "chunks"), "*.bin").Single();
        var bytes = File.ReadAllBytes(chunk);
        bytes[^1] ^= 0x7F;
        File.WriteAllBytes(chunk, bytes);

        var report = engine.Verify(corePath, "test-password");
        Assert.Equal(IntegrityStatus.CorruptedChunks, report.Status);
        Assert.NotEmpty(report.CorruptedChunks);
        Assert.Throws<InvalidOperationException>(() => engine.Restore(corePath, Path.Combine(temp.Path, "restore"), "test-password"));
    }

    [Fact]
    public void VerifyDetectsIndexTampering()
    {
        using var temp = new TemporaryWorkspace();
        var sourceFile = Path.Combine(temp.Path, "sample.txt");
        File.WriteAllText(sourceFile, "HYVE should detect if the SQLite index is tampered with.");
        var corePath = Path.Combine(temp.Path, "mydata.hyvedata");

        var engine = new HyveDataCoreEngine();
        engine.Create("My Data Core", corePath, "test-password");
        engine.Add(corePath, sourceFile, "test-password");

        File.Delete(Path.Combine(corePath, "file_index.db"));

        var report = engine.Verify(corePath, "test-password");
        Assert.Equal(IntegrityStatus.Unrecoverable, report.Status);
        Assert.Contains("index digest mismatch", report.PsoIssues);
    }

    [Fact]
    public void IncompleteAddTransactionRollsBackOnNextOperation()
    {
        using var temp = new TemporaryWorkspace();
        var sourceFile = Path.Combine(temp.Path, "sample.txt");
        File.WriteAllText(sourceFile, "A committed file that will be made pending by a synthetic crash marker.");
        var corePath = Path.Combine(temp.Path, "mydata.hyvedata");

        var engine = new HyveDataCoreEngine();
        engine.Create("My Data Core", corePath, "test-password");
        engine.Add(corePath, sourceFile, "test-password");
        Assert.Single(engine.ListFiles(corePath, "test-password"));

        var transaction = new AddTransaction("ADD-test", DateTimeOffset.UtcNow, 0, 0);
        File.WriteAllText(
            Path.Combine(corePath, "staging", $"{transaction.Id}.add.json"),
            JsonSerializer.Serialize(transaction));

        var report = engine.Verify(corePath, "test-password");
        Assert.Equal(IntegrityStatus.Healthy, report.Status);
        Assert.Empty(engine.ListFiles(corePath, "test-password"));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(corePath, "staging"), "*.add.json"));
    }

    [Fact]
    public void RepairRestoresCorruptedChunkAndRestoreSucceeds()
    {
        using var temp = new TemporaryWorkspace();
        var sourceFile = Path.Combine(temp.Path, "sample.bin");
        File.WriteAllBytes(sourceFile, Enumerable.Range(0, 4096).Select(i => (byte)(i % 251)).ToArray());
        var corePath = Path.Combine(temp.Path, "mydata.hyvedata");
        var restorePath = Path.Combine(temp.Path, "restore");

        var engine = new HyveDataCoreEngine();
        engine.Create("My Data Core", corePath, "test-password");
        engine.Add(corePath, sourceFile, "test-password");

        var chunk = Directory.EnumerateFiles(Path.Combine(corePath, "chunks"), "*.bin").Single();
        var bytes = File.ReadAllBytes(chunk);
        bytes[0] ^= 0x7F;
        File.WriteAllBytes(chunk, bytes);

        var repair = engine.Repair(corePath, "test-password");
        Assert.Equal(IntegrityStatus.CorruptedChunks, repair.BeforeStatus);
        Assert.Equal(IntegrityStatus.Healthy, repair.AfterStatus);
        Assert.Single(repair.RepairedChunks);
        Assert.Empty(repair.UnrepairedChunks);

        var restored = engine.Restore(corePath, restorePath, "test-password");
        Assert.Single(restored);
        Assert.Equal(Sha256(sourceFile), Sha256(Path.Combine(restorePath, "sample.bin")));
    }

    [Fact]
    public void Argon2idAndKeyfileRoundTripAndRejectMissingKeyfile()
    {
        using var temp = new TemporaryWorkspace();
        var sourceFile = Path.Combine(temp.Path, "secure.txt");
        var keyFile = Path.Combine(temp.Path, "hyve.key");
        File.WriteAllText(sourceFile, "HYVE supports password plus keyfile protection.");
        File.WriteAllBytes(keyFile, RandomNumberGenerator.GetBytes(64));
        var corePath = Path.Combine(temp.Path, "secure.hyvedata");
        var restorePath = Path.Combine(temp.Path, "restore");

        var engine = new HyveDataCoreEngine();
        engine.Create("Secure Core", corePath, "test-password", new CoreCreationOptions
        {
            RecoveryPolicy = RecoveryPolicy.Strong,
            KeyDerivation = KeyDerivationMode.Argon2id,
            KeyFilePath = keyFile,
            Argon2MemoryKb = 8192,
            Argon2Iterations = 1,
            Argon2Parallelism = 1
        });

        var access = new CoreAccessOptions { KeyFilePath = keyFile };
        engine.Add(corePath, sourceFile, "test-password", access);
        Assert.Equal(IntegrityStatus.Healthy, engine.Verify(corePath, "test-password", access).Status);
        Assert.Throws<UnauthorizedAccessException>(() => engine.Verify(corePath, "test-password"));

        engine.Restore(corePath, restorePath, "test-password", access);
        Assert.Equal(Sha256(sourceFile), Sha256(Path.Combine(restorePath, "secure.txt")));
    }

    [Fact]
    public void VerifyDetectsManifestSignatureTampering()
    {
        using var temp = new TemporaryWorkspace();
        var sourceFile = Path.Combine(temp.Path, "sample.txt");
        File.WriteAllText(sourceFile, "Signed manifests should detect edited configuration files.");
        var corePath = Path.Combine(temp.Path, "mydata.hyvedata");

        var engine = new HyveDataCoreEngine();
        engine.Create("My Data Core", corePath, "test-password");
        engine.Add(corePath, sourceFile, "test-password");

        var manifestPath = Path.Combine(corePath, "core_manifest.json");
        var manifest = File.ReadAllText(manifestPath).Replace("My Data Core", "Altered Core");
        File.WriteAllText(manifestPath, manifest);

        var report = engine.Verify(corePath, "test-password");
        Assert.Equal(IntegrityStatus.Unrecoverable, report.Status);
        Assert.Contains("manifest signature mismatch", report.PsoIssues);
    }

    [Fact]
    public void AddReportsProgress()
    {
        using var temp = new TemporaryWorkspace();
        var sourceFile = Path.Combine(temp.Path, "sample.txt");
        File.WriteAllText(sourceFile, "Progress events make long operations visible.");
        var corePath = Path.Combine(temp.Path, "mydata.hyvedata");
        var progressEvents = new List<HyveOperationProgress>();

        var engine = new HyveDataCoreEngine();
        engine.Create("My Data Core", corePath, "test-password");
        engine.Add(corePath, sourceFile, "test-password", progress: new InlineProgress<HyveOperationProgress>(progressEvents.Add));

        Assert.Contains(progressEvents, progress => progress.Operation == "add" && progress.Phase == "complete");
    }

    [Fact]
    public void RepairRestoresMissingChunkAndRestoreSucceeds()
    {
        using var temp = new TemporaryWorkspace();
        var sourceFile = Path.Combine(temp.Path, "sample.txt");
        File.WriteAllText(sourceFile, "HYVE recovery layer can restore a missing encrypted chunk.");
        var corePath = Path.Combine(temp.Path, "mydata.hyvedata");
        var restorePath = Path.Combine(temp.Path, "restore");

        var engine = new HyveDataCoreEngine();
        engine.Create("My Data Core", corePath, "test-password");
        engine.Add(corePath, sourceFile, "test-password");

        var chunk = Directory.EnumerateFiles(Path.Combine(corePath, "chunks"), "*.bin").Single();
        File.Delete(chunk);

        var repair = engine.Repair(corePath, "test-password");
        Assert.Equal(IntegrityStatus.MissingChunks, repair.BeforeStatus);
        Assert.Equal(IntegrityStatus.Healthy, repair.AfterStatus);
        Assert.Single(repair.RepairedChunks);

        engine.Restore(corePath, restorePath, "test-password");
        Assert.Equal(File.ReadAllText(sourceFile), File.ReadAllText(Path.Combine(restorePath, "sample.txt")));
    }

    [Fact]
    public void RepairUsesReedSolomonParityWhenRecoveryDataShardsAreMissing()
    {
        using var temp = new TemporaryWorkspace();
        var sourceFile = Path.Combine(temp.Path, "sample.bin");
        File.WriteAllBytes(sourceFile, Enumerable.Range(0, 20_000).Select(i => (byte)(i % 251)).ToArray());
        var corePath = Path.Combine(temp.Path, "mydata.hyvedata");
        var restorePath = Path.Combine(temp.Path, "restore");

        var engine = new HyveDataCoreEngine();
        engine.Create("My Data Core", corePath, "test-password");
        engine.Add(corePath, sourceFile, "test-password");

        var chunk = Directory.EnumerateFiles(Path.Combine(corePath, "chunks"), "*.bin").Single();
        var recoveryDirectory = Directory.EnumerateDirectories(Path.Combine(corePath, "recovery")).Single();
        File.Delete(chunk);
        File.Delete(Path.Combine(recoveryDirectory, "data_00.shard"));
        File.Delete(Path.Combine(recoveryDirectory, "data_01.shard"));

        var repair = engine.Repair(corePath, "test-password");
        Assert.Equal(IntegrityStatus.MissingChunks, repair.BeforeStatus);
        Assert.Equal(IntegrityStatus.Healthy, repair.AfterStatus);
        Assert.Single(repair.RepairedChunks);
        Assert.True(File.Exists(chunk));
        Assert.True(File.Exists(Path.Combine(recoveryDirectory, "data_00.shard")));
        Assert.True(File.Exists(Path.Combine(recoveryDirectory, "data_01.shard")));

        engine.Restore(corePath, restorePath, "test-password");
        Assert.Equal(Sha256(sourceFile), Sha256(Path.Combine(restorePath, "sample.bin")));
    }

    private static string Sha256(string path)
    {
        return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
    }

    private sealed class TemporaryWorkspace : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hyve-data-core-{Guid.NewGuid():N}");

        public TemporaryWorkspace()
        {
            Directory.CreateDirectory(Path);
        }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }

    private sealed class InlineProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value)
        {
            onReport(value);
        }
    }
}
