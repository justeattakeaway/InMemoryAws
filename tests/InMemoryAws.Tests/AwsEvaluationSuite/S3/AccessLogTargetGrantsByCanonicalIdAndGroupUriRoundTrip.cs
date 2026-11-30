// Translated from behavioral/s3/check_access_log_target_grants_by_canonical_id_and_group_uri_round_trip.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.access-log-target-grants-by-canonical-id-and-group-uri-round-trip</summary>
[Category("AwsEvaluationSuite")]
public sealed class AccessLogTargetGrantsByCanonicalIdAndGroupUriRoundTrip
{
    private const string Check = "access-log-target-grants-by-canonical-id-and-group-uri-round-trip";
    private const string Prefix = "grants/";
    private const string LogGroup = "http://acs.amazonaws.com/groups/s3/LogDelivery";

    /// <summary>
    /// Log target grants name a grantee by canonical user ID or by group URI, and both read back.
    ///
    /// A later PutBucketLogging with only the group grant replaces the list rather than merging into it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_TargetGrant.html
    /// </summary>
    [Test]
    [DisplayName("s3.access-log-target-grants-by-canonical-id-and-group-uri-round-trip")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = await AclBucket(ctx, "sim2real-grsrc-", Check);
        var dest = await AclBucket(ctx, "sim2real-grdst-", Check, ObjectOwnership.BucketOwnerPreferred);
        // Registered last so it runs first: logging stops before either bucket is deleted.
        ctx.OnCleanup(() => PutLogging(s3, source, null));
        await AllowLogDelivery(ctx, dest, source, Prefix + "*", "AllowServerAccessLogs");
        var owner = (await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = source })).Owner.Id;

        var byId = Dict(("Grantee", Dict(("Type", "CanonicalUser"), ("ID", owner))), ("Permission", "FULL_CONTROL"));
        var byUri = Dict(("Grantee", Dict(("Type", "Group"), ("URI", LogGroup))), ("Permission", "READ"));
        await PutLogging(s3, source, Dict(("TargetBucket", dest), ("TargetPrefix", Prefix), ("TargetGrants", new List<object?> { byId, byUri })));

        var stored = await LoggingEnabled(ctx, source) ?? new Dictionary<string, object?>();
        Ensure(
            (stored.GetValueOrDefault("TargetBucket") as string, stored.GetValueOrDefault("TargetPrefix") as string) == (dest, Prefix),
            $"the destination and prefix must read back; got {Py.Repr(stored.GetValueOrDefault("TargetBucket"))}, {Py.Repr(stored.GetValueOrDefault("TargetPrefix"))}");
        var pairs = Grants(stored).Select(g => Describe(g, owner)).Order().ToList();
        var want = new[] { ("CanonicalUser", "owner-id", "FULL_CONTROL"), ("Group", LogGroup, "READ") }
            .Select(t => ((string?)t.Item1, (string?)t.Item2, (string?)t.Item3)).Order().ToList();
        Ensure(pairs.SequenceEqual(want), $"both grantee forms must read back as written {Show(want)}; got {Show(pairs)}");

        await PutLogging(s3, source, Dict(("TargetBucket", dest), ("TargetPrefix", Prefix), ("TargetGrants", new List<object?> { byUri })));
        var replaced = await LoggingEnabled(ctx, source) ?? new Dictionary<string, object?>();
        pairs = [.. Grants(replaced).Select(g => Describe(g, owner))];
        Ensure(
            pairs.SequenceEqual([("Group", LogGroup, "READ")]),
            $"a PUT with only the group grant must replace the grant list; got {Show(pairs)}");
    }

    private static IEnumerable<Dictionary<string, object?>> Grants(Dictionary<string, object?> enabled) =>
        (enabled.GetValueOrDefault("TargetGrants") as List<object?> ?? []).Cast<Dictionary<string, object?>>();

    /// <summary><c>_describe</c>: (type, identity, permission) for a stored grant, naming the owner's ID only by its role.</summary>
    private static (string? Type, string? Who, string? Permission) Describe(Dictionary<string, object?> grant, string owner)
    {
        var grantee = grant.GetValueOrDefault("Grantee") as Dictionary<string, object?> ?? new Dictionary<string, object?>();
        var kind = grantee.GetValueOrDefault("Type") as string;
        string? who;
        if (kind == "CanonicalUser")
        {
            var id = grantee.GetValueOrDefault("ID") as string;
            who = id == owner ? "owner-id" : $"another id of {(id ?? string.Empty).Length} chars";
        }
        else
        {
            who = grantee.GetValueOrDefault("URI") as string;
        }

        return (kind, who, grant.GetValueOrDefault("Permission") as string);
    }

    private static string Show(IEnumerable<(string? Type, string? Who, string? Permission)> triples) =>
        "[" + string.Join(", ", triples.Select(t => $"({Py.Repr(t.Type)}, {Py.Repr(t.Who)}, {Py.Repr(t.Permission)})")) + "]";
}
