using Microsoft.CodeAnalysis.Diagnostics;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// What a consumer named for the act rules: the members that write, where a transaction starts,
/// and the types that are observability or tolerance.
/// </summary>
/// <remarks>
/// <c>TwoPackages.ConfigurationViaMsBuildProperties</c>. Read once per compilation. Which members
/// of which library write to a store is a fact about the consumer's stack that no rule can know,
/// so it is named, and a call into another assembly that is not named stays unknown
/// (<c>Acts.WritesAreClassifiedOnce</c>).
/// </remarks>
internal sealed class ActSettings
{
    /// <summary>
    /// Where a transaction starts when the consumer named nothing
    /// (<c>Acts.TransactionReachesOneStore</c>).
    /// </summary>
    private static readonly string[] DefaultTransactionStarts =
    {
        "Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade.BeginTransaction",
        "Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade.BeginTransactionAsync",
        "System.Data.Common.DbConnection.BeginTransaction",
        "System.Data.Common.DbConnection.BeginTransactionAsync",
        "System.Data.IDbConnection.BeginTransaction",
        "System.Transactions.TransactionScope.new",
    };

    /// <summary>
    /// The types whose use is observability when the consumer named nothing
    /// (<c>Acts.ConcernsStayOutOfDomainActs</c>).
    /// </summary>
    private static readonly string[] DefaultObservabilityTypes =
    {
        "Microsoft.Extensions.Logging.ILogger",
        "System.Diagnostics.Activity",
        "System.Diagnostics.ActivitySource",
        "System.Diagnostics.Metrics.Meter",
        "System.Diagnostics.Metrics.Instrument",
    };

    private ActSettings(NamedMembers writing, NamedMembers transactionStarts, NamedMembers observability, NamedMembers tolerance)
    {
        Writing = writing;
        TransactionStarts = transactionStarts;
        Observability = observability;
        Tolerance = tolerance;
    }

    /// <summary><c>ArchWritingMembers</c>: the members that write to a store or an integration.</summary>
    internal NamedMembers Writing { get; }

    /// <summary><c>ArchTransactionStarts</c>, added to the defaults.</summary>
    internal NamedMembers TransactionStarts { get; }

    /// <summary><c>ArchObservabilityTypes</c>, added to the defaults.</summary>
    internal NamedMembers Observability { get; }

    /// <summary><c>ArchToleranceTypes</c>: the types that retry, time out, break a circuit or fall back.</summary>
    internal NamedMembers Tolerance { get; }

    internal static ActSettings Read(AnalyzerConfigOptions options) =>
        new ActSettings(
            NamedMembers.Read(options, "ArchWritingMembers"),
            NamedMembers.Read(options, "ArchTransactionStarts", DefaultTransactionStarts),
            NamedMembers.Read(options, "ArchObservabilityTypes", DefaultObservabilityTypes),
            NamedMembers.Read(options, "ArchToleranceTypes"));
}
