using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Quasar.Simulation;

namespace Quasar.Server.Persistence;

public sealed record LoadedSeededCheckpoint(CheckpointInfo Info, SeededCampaignCheckpoint Checkpoint, SeededCampaign Campaign);

public sealed record SeededCheckpointRecovery(LoadedSeededCheckpoint? Checkpoint, int RejectedCount);

public sealed partial class SqliteCampaignStore
{
    public bool IsSeededCampaign(Guid campaignId)
    {
        var discovery = DiscoverCheckpoints(campaignId, rejectMalformed: false);
        return discovery.Checkpoints.Count > 0
            && SeededCampaignCheckpoint.IsSeededStorageFormatVersion(discovery.Checkpoints[0].StateFormatVersion);
    }

    public CampaignInfo CreateSeededCampaign(string displayName, string gameBuild, SeededCampaign seededCampaign,
        string? initialCheckpointLabel = null)
    {
        ArgumentNullException.ThrowIfNull(seededCampaign);
        RequireInputText(displayName, MaxLabelLength, nameof(displayName));
        RequireInputText(gameBuild, MaxBuildLength, nameof(gameBuild));
        if (initialCheckpointLabel is not null)
            RequireInputText(initialCheckpointLabel, MaxLabelLength, nameof(initialCheckpointLabel));

        var (checkpoint, payload) = EncodeSeededCheckpoint(seededCampaign);
        var now = DateTimeOffset.UtcNow;
        var campaign = new CampaignInfo(Guid.NewGuid(), displayName, now, now, 0);
        PublishDatabase(CampaignPath(campaign.Id), path =>
        {
            using var connection = Open(path, SqliteOpenMode.ReadWrite);
            using var transaction = connection.BeginTransaction();
            InitializeSchema(connection, transaction);
            using var insert = Command(connection, transaction, """
                INSERT INTO campaign(singleton, campaign_id, display_name, created_utc, updated_utc, head_sequence)
                VALUES (1, $id, $name, $now, $now, 0);
                """, ("$id", IdText(campaign.Id)), ("$name", displayName), ("$now", UtcText(now)));
            insert.ExecuteNonQuery();
            var initialKind = initialCheckpointLabel is not null ? CheckpointKind.Named : CheckpointKind.Recovery;
            var saved = InsertSeededCheckpoint(connection, transaction, campaign, initialKind, initialCheckpointLabel,
                gameBuild, checkpoint, payload);
            campaign = campaign with { HeadSequence = saved.Sequence, UpdatedUtc = saved.CreatedUtc };
            transaction.Commit();
        });
        return campaign;
    }

    public CheckpointInfo SaveSeededNamed(Guid campaignId, long expectedHead, string label, string gameBuild,
        SeededCampaign seededCampaign)
    {
        RequireInputText(label, MaxLabelLength, nameof(label));
        return SaveSeeded(campaignId, expectedHead, CheckpointKind.Named, label, gameBuild, seededCampaign);
    }

    public CheckpointInfo SaveSeededRecovery(Guid campaignId, long expectedHead, string gameBuild,
        SeededCampaign seededCampaign) =>
        SaveSeeded(campaignId, expectedHead, CheckpointKind.Recovery, null, gameBuild, seededCampaign);

    private CheckpointInfo SaveSeeded(Guid campaignId, long expectedHead, CheckpointKind kind, string? label,
        string gameBuild, SeededCampaign seededCampaign)
    {
        ArgumentNullException.ThrowIfNull(seededCampaign);
        ArgumentOutOfRangeException.ThrowIfNegative(expectedHead);
        RequireInputText(gameBuild, MaxBuildLength, nameof(gameBuild));
        var path = CampaignPath(campaignId);
        RequireHead(GetCampaign(campaignId), expectedHead);
        var (checkpoint, payload) = EncodeSeededCheckpoint(seededCampaign);

        using var connection = Open(path, SqliteOpenMode.ReadWrite);
        using (var wal = Command(connection, null, "PRAGMA journal_mode = WAL;"))
        {
            if (wal.ExecuteScalar() is not "wal")
                throw new IOException("Could not enable WAL for the campaign.");
        }

        using var transaction = connection.BeginTransaction();
        var campaign = ReadCampaign(connection, transaction, campaignId);
        RequireHead(campaign, expectedHead);
        RequireCompatibleCampaignKind(connection, transaction, expectSeeded: true);
        ApplyMigrations(connection, transaction, ReadSchemaVersion(connection, transaction));

        var info = InsertSeededCheckpoint(connection, transaction, campaign, kind, label, gameBuild, checkpoint, payload);

        if (kind == CheckpointKind.Recovery)
        {
            using var rotate = Command(connection, transaction, """
                DELETE FROM checkpoints WHERE kind = 2 AND sequence IN (
                    SELECT sequence FROM checkpoints WHERE kind = 2 ORDER BY sequence DESC LIMIT -1 OFFSET $retain
                );
                """, ("$retain", recoveryRetention));
            rotate.ExecuteNonQuery();
        }

        transaction.Commit();
        return info;
    }

    public LoadedSeededCheckpoint LoadSeededCheckpoint(Guid campaignId, Guid checkpointId,
        UniverseGeneratorPins? supportedPins = null)
    {
        using var connection = Open(CampaignPath(campaignId), SqliteOpenMode.ReadOnly);
        using var transaction = connection.BeginTransaction(deferred: true);
        var campaign = ReadCampaign(connection, transaction, campaignId);
        using var command = ReadPayloads(connection, transaction, "WHERE save_id = $id", ("$id", IdText(checkpointId)));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadSeededCheckpoint(reader, campaign, supportedPins)
            : throw new KeyNotFoundException("Checkpoint was not found in the campaign.");
    }

    public SeededCheckpointRecovery LoadLatestValidSeededCheckpoint(Guid campaignId,
        UniverseGeneratorPins? supportedPins = null)
    {
        using var connection = Open(CampaignPath(campaignId), SqliteOpenMode.ReadOnly);
        using var transaction = connection.BeginTransaction(deferred: true);
        var campaign = ReadCampaign(connection, transaction, campaignId);
        using var command = ReadPayloads(connection, transaction, "ORDER BY sequence DESC");
        using var reader = command.ExecuteReader();
        var rejected = 0;
        while (reader.Read())
        {
            try
            {
                return new(ReadSeededCheckpoint(reader, campaign, supportedPins), rejected);
            }
            catch (InvalidDataException)
            {
                rejected++;
            }
        }
        return new(null, rejected);
    }

    private static (SeededCampaignCheckpoint Checkpoint, byte[] Payload) EncodeSeededCheckpoint(SeededCampaign seededCampaign)
    {
        var checkpoint = seededCampaign.ExportCheckpoint();
        var payload = seededCampaign.Save();
        if (payload.Length > MaxPayloadBytes)
            throw new InvalidDataException("Seeded checkpoint payload exceeds the storage limit.");
        // Detached round-trip validation before writing to SQLite.
        SeededCampaign.Restore(payload);
        return (checkpoint, payload);
    }

    private static CheckpointInfo InsertSeededCheckpoint(SqliteConnection connection, SqliteTransaction transaction,
        CampaignInfo campaign, CheckpointKind kind, string? label, string gameBuild,
        SeededCampaignCheckpoint checkpoint, byte[] payload)
    {
        var now = DateTimeOffset.UtcNow;
        if (now < campaign.UpdatedUtc)
            now = campaign.UpdatedUtc;
        var sequence = checked(campaign.HeadSequence + 1);
        var id = Guid.NewGuid();
        var digest = SHA256.HashData(payload);
        var storageFormat = SeededCampaignCheckpoint.StorageFormatVersionBase + checkpoint.FormatVersion;
        var info = new CheckpointInfo(id, sequence, kind, label, now, gameBuild,
            checkpoint.AtTicks, storageFormat, Convert.ToHexString(digest));

        using (var insert = Command(connection, transaction, """
            INSERT INTO checkpoints(save_id, sequence, kind, label, created_utc, game_build,
                simulation_ticks, state_format, sha256, payload)
            VALUES ($id, $sequence, $kind, $label, $now, $build, $ticks, $version, $digest, $payload);
            """, ("$id", IdText(id)), ("$sequence", sequence), ("$kind", (int)kind), ("$label", label),
            ("$now", UtcText(now)), ("$build", gameBuild), ("$ticks", info.SimulationTicks),
            ("$version", info.StateFormatVersion), ("$digest", digest), ("$payload", payload)))
            insert.ExecuteNonQuery();

        using (var update = Command(connection, transaction, """
            UPDATE campaign SET updated_utc = $now, head_sequence = $sequence WHERE singleton = 1;
            """, ("$now", UtcText(now)), ("$sequence", sequence)))
            update.ExecuteNonQuery();

        return info;
    }

    private static LoadedSeededCheckpoint ReadSeededCheckpoint(SqliteDataReader reader, CampaignInfo campaign,
        UniverseGeneratorPins? supportedPins = null)
    {
        var info = ReadCheckpointInfo(reader, campaign);
        if (!SeededCampaignCheckpoint.IsSeededStorageFormatVersion(info.StateFormatVersion))
            throw new InvalidDataException("Unsupported seeded checkpoint state format.");
        if (reader.GetValue(9) is not byte[] payload
            || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(payload), Convert.FromHexString(info.Sha256)))
            throw new InvalidDataException("Invalid checkpoint payload size, type, or SHA-256.");

        var parsedCheckpoint = SeededCampaign.ParseCheckpoint(payload);
        var expectedStorageFormat = SeededCampaignCheckpoint.StorageFormatVersionBase + parsedCheckpoint.FormatVersion;
        if (expectedStorageFormat != info.StateFormatVersion || parsedCheckpoint.AtTicks != info.SimulationTicks)
            throw new InvalidDataException("Seeded checkpoint metadata disagrees with the payload.");

        var restored = SeededCampaign.RestoreCheckpoint(parsedCheckpoint, supportedPins);
        var checkpoint = restored.ExportCheckpoint();
        return new(info, checkpoint, restored);
    }

    private static void RequireCompatibleCampaignKind(SqliteConnection connection, SqliteTransaction transaction, bool expectSeeded)
    {
        using var check = Command(connection, transaction,
            "SELECT state_format FROM checkpoints ORDER BY sequence DESC LIMIT 1;");
        if (check.ExecuteScalar() is long existingFormat)
        {
            var isExistingSeeded = SeededCampaignCheckpoint.IsSeededStorageFormatVersion((int)existingFormat);
            if (isExistingSeeded != expectSeeded)
            {
                throw new InvalidDataException(expectSeeded
                    ? "Cannot save a seeded multi-system checkpoint into a legacy single-system campaign without explicit migration."
                    : "Cannot save a legacy single-system checkpoint into a seeded multi-system campaign.");
            }
        }
    }

    private static void VerifyStoredCheckpoint(SqliteDataReader reader, CampaignInfo campaign)
    {
        var format = ReadInteger(reader, 7);
        if (SeededCampaignCheckpoint.IsSeededStorageFormatVersion((int)format))
            ReadSeededCheckpoint(reader, campaign);
        else
            ReadCheckpoint(reader, campaign);
    }
}
