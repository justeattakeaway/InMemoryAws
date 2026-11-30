// Translated from behavioral/s3/check_access_log_target_grant_unknown_group_uri_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.access-log-target-grant-unknown-group-uri-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AccessLogTargetGrantUnknownGroupUriRejected
{
    private const string Check = "access-log-target-grant-unknown-group-uri-rejected";
    private const string Prefix = "groups/";
    private const string Known = "http://acs.amazonaws.com/groups/s3/LogDelivery";
    private const string Unknown = "http://acs.amazonaws.com/groups/s3/ArchiveReaders";
    private static readonly (string?, string?) Refused = ("InvalidArgument", "Invalid group uri");

    /// <summary>
    /// A log target grant whose Group grantee names a URI that is not an S3 group is refused.
    ///
    /// The known log-delivery group URI in the same position is accepted and stays stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/acl-overview.html
    /// </summary>
    [Test]
    [DisplayName("s3.access-log-target-grant-unknown-group-uri-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = await AclBucket(ctx, "sim2real-gusrc-", Check);
        var dest = await AclBucket(ctx, "sim2real-gudst-", Check, ObjectOwnership.BucketOwnerPreferred);
        // Registered last so it runs first: logging stops before either bucket is deleted.
        ctx.OnCleanup(() => PutLogging(s3, source, null));
        await AllowLogDelivery(ctx, dest, source, Prefix + "*", "AllowServerAccessLogs");

        Dictionary<string, object?> LoggingWith(string uri) => Dict(
            ("TargetBucket", dest),
            ("TargetPrefix", Prefix),
            ("TargetGrants", new List<object?> { Dict(("Grantee", Dict(("Type", "Group"), ("URI", uri))), ("Permission", "READ")) }));

        await PutLogging(s3, source, LoggingWith(Known));
        var uris = await StoredUris(ctx, source);
        Ensure(uris.SequenceEqual([Known]), $"the log-delivery group grant must be stored; got {Py.Repr(uris)}");

        var refused = await ErrorPair(
            () => PutLogging(s3, source, LoggingWith(Unknown)),
            "the request was expected to be refused but succeeded: {}");
        Ensure(refused == Refused, $"an unknown group URI must be refused {Repr(Refused)}; got {Repr(refused)}");
        uris = await StoredUris(ctx, source);
        Ensure(uris.SequenceEqual([Known]), $"the refused PUT must leave the earlier grant in place; got {Py.Repr(uris)}");
    }

    /// <summary><c>_stored_uris</c>: the group URIs of the grants GetBucketLogging reports.</summary>
    private static async Task<List<string?>> StoredUris(FidelityContext ctx, string source)
    {
        var enabled = await LoggingEnabled(ctx, source) ?? new Dictionary<string, object?>();
        return [.. (enabled.GetValueOrDefault("TargetGrants") as List<object?> ?? [])
            .Select(g => ((g as Dictionary<string, object?>)?.GetValueOrDefault("Grantee") as Dictionary<string, object?>)?.GetValueOrDefault("URI") as string)];
    }
}
