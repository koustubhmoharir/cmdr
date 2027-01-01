using Dbx.Core.TransactionLogs;

namespace Dbx.Core.Tests.TransactionLogs;

/// <summary>The mapping of a database to its transaction log entry, and each reason it cannot be truncated, without a server.</summary>
public sealed class TransactionLogMappingTests
{
    private static readonly LogFilesRow Owner = new(true, 16_384, 8_192);

    private static readonly DatabaseRow Good = new(
        Name: "shop",
        RecoveryModel: 1,
        State: "ONLINE",
        ReuseWait: "NOTHING",
        IsSnapshot: false,
        InAvailabilityGroup: false,
        IsMirrored: false,
        IsStandby: false,
        IsReadOnly: false,
        IsAccessible: true,
        HasRecoveryStatus: true,
        HasLogBackupLsn: false);

    [Fact]
    public void A_database_that_can_be_truncated_has_its_sizes_and_no_reason_or_wait()
    {
        Assert.Equal(
            new TransactionLogInfo("shop", RecoveryModel.Full, 16_384, 8_192, LogBackupChain.None, null, null),
            TransactionLogMapping.Map(Good, Owner));
    }

    [Theory]
    [InlineData(1, RecoveryModel.Full)]
    [InlineData(2, RecoveryModel.BulkLogged)]
    [InlineData(3, RecoveryModel.Simple)]
    public void The_recovery_model_number_is_mapped(int number, RecoveryModel expected) =>
        Assert.Equal(expected, TransactionLogMapping.Map(Good with { RecoveryModel = number }, Owner).RecoveryModel);

    [Fact]
    public void The_chain_of_a_database_without_access_is_unknown() =>
        Assert.Equal(LogBackupChain.Unknown, TransactionLogMapping.Map(Good with { IsAccessible = false }, null).Chain);

    [Theory]
    [InlineData(1, true, false, LogBackupChain.None)]
    [InlineData(1, true, true, LogBackupChain.InUse)]
    [InlineData(2, true, true, LogBackupChain.InUse)]
    [InlineData(2, true, false, LogBackupChain.None)]
    [InlineData(1, false, false, LogBackupChain.Unknown)]
    [InlineData(2, false, false, LogBackupChain.Unknown)]
    [InlineData(3, false, false, LogBackupChain.None)]
    [InlineData(3, true, true, LogBackupChain.None)]
    public void The_chain_follows_the_model_and_the_last_log_backup(int model, bool hasStatus, bool hasLsn, LogBackupChain expected)
    {
        DatabaseRow row = Good with { RecoveryModel = model, HasRecoveryStatus = hasStatus, HasLogBackupLsn = hasLsn };

        Assert.Equal(expected, TransactionLogMapping.Map(row, Owner).Chain);
    }

    [Fact]
    public void A_reuse_wait_other_than_nothing_is_kept() =>
        Assert.Equal("LOG_BACKUP", TransactionLogMapping.Map(Good with { ReuseWait = "LOG_BACKUP" }, Owner).ReuseWait);

    public static TheoryData<string, string> Reasons => new()
    {
        { "state", "the database is OFFLINE" },
        { "snapshot", "database snapshot" },
        { "group", "in an availability group" },
        { "mirrored", "mirrored" },
        { "standby", "in standby" },
        { "readonly", "read-only" },
        { "access", "not accessible to this login" },
        { "error", "could not be read: boom" },
        { "owner", "needs db_owner" },
    };

    // Each case has its own condition and every later one, so it also shows that the first match wins.
    [Theory]
    [MemberData(nameof(Reasons))]
    public void The_first_reason_that_applies_is_given(string from, string expected)
    {
        string[] order = ["state", "snapshot", "group", "mirrored", "standby", "readonly", "access", "error", "owner"];
        int first = Array.IndexOf(order, from);
        bool Has(string condition) => Array.IndexOf(order, condition) >= first;
        DatabaseRow row = Good with
        {
            State = Has("state") ? "OFFLINE" : "ONLINE",
            IsSnapshot = Has("snapshot"),
            InAvailabilityGroup = Has("group"),
            IsMirrored = Has("mirrored"),
            IsStandby = Has("standby"),
            IsReadOnly = Has("readonly"),
            IsAccessible = !Has("access"),
        };
        var files = new LogFilesRow(!Has("owner"), 16_384, 8_192);

        Assert.Equal(expected, TransactionLogMapping.Map(row, files, Has("error") ? "boom" : null).Reason);
    }

    [Fact]
    public void Log_files_that_gave_no_size_are_a_reason()
    {
        TransactionLogInfo info = TransactionLogMapping.Map(Good, new LogFilesRow(true, null, null));

        Assert.Null(info.TotalBytes);
        Assert.Equal("the log files could not be read", info.Reason);
    }

    [Theory]
    [InlineData("ONLINE", true, true)]
    [InlineData("ONLINE", false, false)]
    [InlineData("RESTORING", true, false)]
    public void Only_an_online_accessible_database_is_read(string state, bool accessible, bool expected) =>
        Assert.Equal(expected, TransactionLogMapping.CanBeRead(Good with { State = state, IsAccessible = accessible }));
}
