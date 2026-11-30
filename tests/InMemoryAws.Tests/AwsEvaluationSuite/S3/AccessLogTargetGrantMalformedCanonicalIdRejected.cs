// Translated from behavioral/s3/check_access_log_target_grant_malformed_canonical_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.access-log-target-grant-malformed-canonical-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AccessLogTargetGrantMalformedCanonicalIdRejected
{
    private const string Check = "access-log-target-grant-malformed-canonical-id-rejected";
    private const string Prefix = "owner-grants/";
    private const string Malformed = "not-a-canonical-user-id";
    private static readonly (string?, string?) Refused = ("InvalidArgument", "Invalid id");

    /// <summary>
    /// A log target grant whose CanonicalUser grantee carries an ID that is not a canonical ID is refused.
    ///
    /// The bucket owner's own canonical ID in the same position is accepted and stays stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_Grantee.html
    /// </summary>
    [Test]
    [DisplayName("s3.access-log-target-grant-malformed-canonical-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = await AclBucket(ctx, "sim2real-cisrc-", Check);
        var dest = await AclBucket(ctx, "sim2real-cidst-", Check, ObjectOwnership.BucketOwnerPreferred);
        // Registered last so it runs first: logging stops before either bucket is deleted.
        ctx.OnCleanup(() => PutLogging(s3, source, null));
        await AllowLogDelivery(ctx, dest, source, Prefix + "*", "AllowServerAccessLogs");
        var owner = (await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = dest })).Owner.Id;

        Dictionary<string, object?> LoggingFor(string granteeId) => Dict(
            ("TargetBucket", dest),
            ("TargetPrefix", Prefix),
            ("TargetGrants", new List<object?> { Dict(("Grantee", Dict(("Type", "CanonicalUser"), ("ID", granteeId))), ("Permission", "WRITE")) }));

        await PutLogging(s3, source, LoggingFor(owner));
        var held = await StoredIds(ctx, source);
        Ensure(held.SequenceEqual([owner]), $"the owner's canonical ID grant must be stored; got {held.Count} grant(s)");

        var refused = await ErrorPair(
            () => PutLogging(s3, source, LoggingFor(Malformed)),
            "the request was expected to be refused but succeeded: {}");
        Ensure(refused == Refused, $"a malformed canonical ID must be refused {Repr(Refused)}; got {Repr(refused)}");
        held = await StoredIds(ctx, source);
        Ensure(
            held.SequenceEqual([owner]),
            $"the refused PUT must leave only the owner's grant; got {held.Count} grant(s), malformed id present {Py.Repr(held.Contains(Malformed))}");
    }

    /// <summary><c>_stored_ids</c>: the canonical user IDs of the grants GetBucketLogging reports.</summary>
    private static async Task<List<string?>> StoredIds(FidelityContext ctx, string source)
    {
        var enabled = await LoggingEnabled(ctx, source) ?? new Dictionary<string, object?>();
        return [.. (enabled.GetValueOrDefault("TargetGrants") as List<object?> ?? [])
            .Select(g => ((g as Dictionary<string, object?>)?.GetValueOrDefault("Grantee") as Dictionary<string, object?>)?.GetValueOrDefault("ID") as string)];
    }
}
