namespace Hyve.DataCore;

public sealed class ReedSolomonCodec
{
    public static ReedSolomonCodec Default { get; } = new(4, 2);

    private readonly int _dataShardCount;
    private readonly int _parityShardCount;
    private readonly int _totalShardCount;
    private readonly byte[][] _matrix;

    public ReedSolomonCodec(int dataShardCount, int parityShardCount)
    {
        if (dataShardCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dataShardCount), "At least one data shard is required.");
        }

        if (parityShardCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(parityShardCount), "At least one parity shard is required.");
        }

        if (dataShardCount + parityShardCount > 256)
        {
            throw new ArgumentOutOfRangeException(nameof(dataShardCount), "Reed-Solomon shard count cannot exceed 256.");
        }

        _dataShardCount = dataShardCount;
        _parityShardCount = parityShardCount;
        _totalShardCount = dataShardCount + parityShardCount;
        _matrix = BuildEncodingMatrix(dataShardCount, _totalShardCount);
    }

    public ReedSolomonShardSet Encode(byte[] payload)
    {
        var shardSize = Math.Max(1, (payload.Length + _dataShardCount - 1) / _dataShardCount);
        var shards = Enumerable.Range(0, _totalShardCount)
            .Select(_ => new byte[shardSize])
            .ToArray();

        for (var i = 0; i < payload.Length; i++)
        {
            shards[i / shardSize][i % shardSize] = payload[i];
        }

        for (var parity = 0; parity < _parityShardCount; parity++)
        {
            var output = shards[_dataShardCount + parity];
            var matrixRow = _matrix[_dataShardCount + parity];
            for (var data = 0; data < _dataShardCount; data++)
            {
                Galois.AddScaled(shards[data], output, matrixRow[data]);
            }
        }

        return new ReedSolomonShardSet(_dataShardCount, _parityShardCount, shardSize, shards);
    }

    public byte[] Decode(byte[][] shards, int originalLength, int shardSize)
    {
        if (shards.Length != _totalShardCount)
        {
            throw new ArgumentException($"Expected {_totalShardCount} shards.", nameof(shards));
        }

        if (shards.Count(shard => shard is not null) < _dataShardCount)
        {
            throw new InvalidDataException($"At least {_dataShardCount} valid Reed-Solomon shards are required.");
        }

        var selectedIndices = shards
            .Select((shard, index) => new { shard, index })
            .Where(item => item.shard is not null)
            .Take(_dataShardCount)
            .Select(item => item.index)
            .ToArray();

        var subMatrix = selectedIndices
            .Select(index => _matrix[index].ToArray())
            .ToArray();
        var dataDecodeMatrix = Invert(subMatrix);
        var dataShards = Enumerable.Range(0, _dataShardCount)
            .Select(_ => new byte[shardSize])
            .ToArray();

        for (var data = 0; data < _dataShardCount; data++)
        {
            for (var selected = 0; selected < _dataShardCount; selected++)
            {
                var selectedShard = shards[selectedIndices[selected]] ??
                                    throw new InvalidDataException("Selected shard disappeared during decode.");
                Galois.AddScaled(selectedShard, dataShards[data], dataDecodeMatrix[data][selected]);
            }
        }

        var payload = new byte[originalLength];
        for (var i = 0; i < originalLength; i++)
        {
            payload[i] = dataShards[i / shardSize][i % shardSize];
        }

        return payload;
    }

    private static byte[][] BuildEncodingMatrix(int dataShardCount, int totalShardCount)
    {
        var vandermonde = Enumerable.Range(0, totalShardCount)
            .Select(row =>
                Enumerable.Range(0, dataShardCount)
                    .Select(column => Galois.Power((byte)row, column))
                    .ToArray())
            .ToArray();

        var top = vandermonde.Take(dataShardCount)
            .Select(row => row.ToArray())
            .ToArray();
        var topInverse = Invert(top);
        return Multiply(vandermonde, topInverse);
    }

    private static byte[][] Multiply(byte[][] left, byte[][] right)
    {
        var rows = left.Length;
        var inner = right.Length;
        var columns = right[0].Length;
        var result = Enumerable.Range(0, rows)
            .Select(_ => new byte[columns])
            .ToArray();

        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                byte value = 0;
                for (var i = 0; i < inner; i++)
                {
                    value ^= Galois.Multiply(left[row][i], right[i][column]);
                }

                result[row][column] = value;
            }
        }

        return result;
    }

    private static byte[][] Invert(byte[][] matrix)
    {
        var size = matrix.Length;
        if (matrix.Any(row => row.Length != size))
        {
            throw new ArgumentException("Only square matrices can be inverted.", nameof(matrix));
        }

        var augmented = Enumerable.Range(0, size)
            .Select(row =>
            {
                var values = new byte[size * 2];
                Buffer.BlockCopy(matrix[row], 0, values, 0, size);
                values[size + row] = 1;
                return values;
            })
            .ToArray();

        for (var column = 0; column < size; column++)
        {
            var pivot = column;
            while (pivot < size && augmented[pivot][column] == 0)
            {
                pivot++;
            }

            if (pivot == size)
            {
                throw new InvalidDataException("Reed-Solomon matrix is singular.");
            }

            if (pivot != column)
            {
                (augmented[column], augmented[pivot]) = (augmented[pivot], augmented[column]);
            }

            var pivotValue = augmented[column][column];
            if (pivotValue != 1)
            {
                var scale = Galois.Inverse(pivotValue);
                for (var i = 0; i < size * 2; i++)
                {
                    augmented[column][i] = Galois.Multiply(augmented[column][i], scale);
                }
            }

            for (var row = 0; row < size; row++)
            {
                if (row == column)
                {
                    continue;
                }

                var factor = augmented[row][column];
                if (factor == 0)
                {
                    continue;
                }

                for (var i = 0; i < size * 2; i++)
                {
                    augmented[row][i] ^= Galois.Multiply(factor, augmented[column][i]);
                }
            }
        }

        return augmented
            .Select(row => row.Skip(size).Take(size).ToArray())
            .ToArray();
    }
}

public sealed record ReedSolomonShardSet(
    int DataShardCount,
    int ParityShardCount,
    int ShardSize,
    IReadOnlyList<byte[]> Shards);

internal static class Galois
{
    private const int FieldSize = 256;
    private const int PrimitivePolynomial = 0x11D;
    private static readonly byte[] Exp = BuildExpTable();
    private static readonly byte[] Log = BuildLogTable();

    public static byte Multiply(byte left, byte right)
    {
        if (left == 0 || right == 0)
        {
            return 0;
        }

        return Exp[Log[left] + Log[right]];
    }

    public static byte Inverse(byte value)
    {
        if (value == 0)
        {
            throw new DivideByZeroException("Zero has no inverse in GF(256).");
        }

        return Exp[255 - Log[value]];
    }

    public static byte Power(byte value, int power)
    {
        if (power == 0)
        {
            return 1;
        }

        if (value == 0)
        {
            return 0;
        }

        return Exp[(Log[value] * power) % 255];
    }

    public static void AddScaled(byte[] input, byte[] output, byte coefficient)
    {
        if (coefficient == 0)
        {
            return;
        }

        if (coefficient == 1)
        {
            for (var i = 0; i < input.Length; i++)
            {
                output[i] ^= input[i];
            }

            return;
        }

        for (var i = 0; i < input.Length; i++)
        {
            output[i] ^= Multiply(input[i], coefficient);
        }
    }

    private static byte[] BuildExpTable()
    {
        var exp = new byte[FieldSize * 2];
        var value = 1;
        for (var i = 0; i < FieldSize - 1; i++)
        {
            exp[i] = (byte)value;
            value <<= 1;
            if ((value & FieldSize) != 0)
            {
                value ^= PrimitivePolynomial;
            }
        }

        for (var i = FieldSize - 1; i < exp.Length; i++)
        {
            exp[i] = exp[i - (FieldSize - 1)];
        }

        return exp;
    }

    private static byte[] BuildLogTable()
    {
        var log = new byte[FieldSize];
        for (var i = 0; i < FieldSize - 1; i++)
        {
            log[Exp[i]] = (byte)i;
        }

        return log;
    }
}
