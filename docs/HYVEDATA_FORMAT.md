# HYVE Data Core `.hyvedata` Format

Archive format version: `1.0`

HYVE Data Core archives are directories with a `.hyvedata` suffix. They store compressed, encrypted, chunked, integrity-checked data with Reed-Solomon recovery shards and PSO metadata.

## Directory Layout

```text
mydata.hyvedata/
  core_manifest.json
  encryption.json
  recovery_policy.json
  file_index.db
  files/
    file_0001.meta.json
  chunks/
    chunk_000001.bin
  pso/
    pso_000001.json
  recovery/
    chunk_000001/
      recovery_manifest.json
      data_00.shard
      data_01.shard
      parity_00.shard
  integrity/
    index_digest.sig
    root_hash.sig
    manifest_signature.json
  staging/
    ADD-*.add.json
```

## Store Flow

```text
file stream
-> SHA-256 original hash
-> Brotli compression stream
-> 1 MB compressed chunks
-> AES-256-GCM per chunk
-> SHA-256 encrypted chunk hash
-> Reed-Solomon recovery shards
-> PSO metadata
-> SQLite index
-> deterministic index digest
-> root hash
-> signed manifest bundle
```

## Restore Flow

```text
verify archive
-> read encrypted chunks in sequence
-> AES-256-GCM decrypt each chunk
-> Brotli decompression stream
-> write restored file
-> SHA-256 restored output
-> compare with original hash
```

## Recovery Policies

`recovery_policy.json` stores the archive's Reed-Solomon layout.

```json
{
  "Name": "standard",
  "DataShards": 4,
  "ParityShards": 2
}
```

Supported profiles:

```text
standard = 4 data + 2 parity
strong   = 6 data + 3 parity
max      = 8 data + 4 parity
```

The recovery layout is per archive. Each chunk's `recovery_manifest.json` records the exact shard count, shard size, original encrypted payload length, and SHA-256 hash for every shard.

## Encryption

`encryption.json` records:

```text
Algorithm: AES-256-GCM
Key derivation: PBKDF2-SHA256 or Argon2id
PBKDF2 iterations: 100000 by default
Argon2id memory: 65536 KB by default
Argon2id iterations: 3 by default
Optional keyfile: SHA-256 keyfile fingerprint only
Salt: unique per archive
Nonce: unique per encrypted chunk
Authentication: AES-GCM tag per chunk
```

The password and optional keyfile are combined into secret key material, then passed through the selected KDF. The password is authenticated with an encrypted check value. File content is encrypted only after compression and before recovery shard generation.

## SQLite Index

`file_index.db` contains:

```sql
files(id, path, size, sha256)
chunks(id, file_id, sequence, hash)
pso(id, chunk_id, entropy, frequency_map)
```

The raw SQLite file is not hashed directly. Instead, HYVE computes a deterministic logical digest over ordered table rows and stores it in `integrity/index_digest.sig`.

## Integrity

HYVE verifies:

```text
password authentication
index digest
chunk existence
chunk hash
PSO existence and chunk match
recovery shard existence and hash
root hash
manifest signature
restored output hash
```

`integrity/root_hash.sig` hashes archive files except:

```text
file_index.db
integrity/root_hash.sig
integrity/manifest_signature.json
staging/*
```

The SQLite contents are covered through `integrity/index_digest.sig`.

`integrity/manifest_signature.json` stores an HMAC-SHA256 signature over:

```text
core_manifest.json
encryption.json
recovery_policy.json
integrity/index_digest.sig
integrity/root_hash.sig
```

## Crash Safety

During `add`, HYVE writes an `ADD-*.add.json` marker in `staging/` before modifying archive contents.

If a process dies mid-add, the next archive operation detects the marker and rolls back:

```text
files with number > start file count
chunks with number > start chunk count
PSO files with number > start chunk count
recovery directories with number > start chunk count
SQLite rows beyond those counts
```

Only after all files, chunks, recovery shards, PSOs, database rows, index digest, and root hash are written does HYVE delete the staging marker.

## PSO Metadata

PSO files describe encrypted chunk structure. In v1.0 they do not replace data; they support verification and future visualization.

Each PSO includes:

```text
pso id
chunk id
entropy score
byte distribution
frequency map
chunk hash
creation time
```

## Compatibility

Archives missing `recovery_policy.json` fall back to `standard` recovery policy. Archives missing `index_digest.sig` or `manifest_signature.json` are considered unhealthy and should be regenerated or repaired by a compatible migration tool.
