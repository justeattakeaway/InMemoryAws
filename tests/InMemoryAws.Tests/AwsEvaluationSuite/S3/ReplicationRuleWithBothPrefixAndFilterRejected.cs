// Translated from behavioral/s3/check_replication_rule_with_both_prefix_and_filter_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-rule-with-both-prefix-and-filter-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationRuleWithBothPrefixAndFilterRejected
{
    private const string Check = "replication-rule-with-both-prefix-and-filter-rejected";

    /// <summary>
    /// A replication rule that mixes the V1 rule-level Prefix with a V2 Filter is refused and stores
    /// nothing, while the same rule in either single form alone is accepted and reads back as sent.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-rule-with-both-prefix-and-filter-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = await VersionedBucket(ctx, "sim2real-mixsrc-");
        var dest = await VersionedBucket(ctx, "sim2real-mixdst-");
        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-mixrep-"));
        var targetArn = $"arn:aws:s3:::{dest}";

        var mixed = new ReplicationRule
        {
            Id = "mixed",
            Prefix = "logs/",
            Filter = new ReplicationRuleFilter { Prefix = "logs/" },
            Priority = 1,
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Status = ReplicationRuleStatus.Enabled,
            Destination = new ReplicationDestination { BucketArn = targetArn },
        };
        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutReplication(s3, source, roleArn, mixed),
            "the call was expected to be refused but returned {}");
        var got = (error.Code, error.Message);
        Ensure(
            got == (
                "MalformedXML",
                "The XML you provided was not well-formed or did not validate against our published schema"),
            $"a rule with both Prefix and Filter was refused with {S3Fidelity.Repr(got)}");
        await NoReplication(ctx, source);

        var v2 = new ReplicationRule
        {
            Id = "mixed",
            Filter = new ReplicationRuleFilter { Prefix = "logs/" },
            Priority = 1,
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Status = ReplicationRuleStatus.Enabled,
            Destination = new ReplicationDestination { BucketArn = targetArn },
        };
        await S3Fidelity.PutReplication(s3, source, roleArn, v2);
        var rule = await FirstRule(s3, source);
        Ensure(
            rule.Filter is { Prefix: "logs/", Tag: null, And: null } && rule.Prefix is null,
            $"the Filter-only form read back as {Describe(rule)}");

        var v1 = new ReplicationRule
        {
            Id = "mixed",
            Prefix = "logs/",
            Status = ReplicationRuleStatus.Enabled,
            Destination = new ReplicationDestination { BucketArn = targetArn },
        };
        await S3Fidelity.PutReplication(s3, source, roleArn, v1);
        rule = await FirstRule(s3, source);
        Ensure(
            rule.Prefix == "logs/" && rule.Filter is null,
            $"the Prefix-only form read back as {Describe(rule)}");
    }

    /// <summary><c>_no_replication(s3, bucket)</c>, read off the wire: the .NET SDK answers GetBucketReplication's 404 as an empty success.</summary>
    private static async Task NoReplication(FidelityContext ctx, string bucket)
    {
        var error = await S3Fidelity.RawError(ctx, "GET", $"{bucket}?replication", "the call was expected to be refused but returned {}");
        var got = (error.Code, error.Message);
        Ensure(
            got == ("ReplicationConfigurationNotFoundError", "The replication configuration was not found"),
            $"a refused put left a replication configuration behind: {S3Fidelity.Repr(got)}");
    }

    private static async Task<ReplicationRule> FirstRule(IAmazonS3 s3, string bucket) =>
        (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket })).Configuration.Rules[0];

    private static string Describe(ReplicationRule rule) =>
        $"{{'ID': {Py.Repr(rule.Id)}, 'Prefix': {Py.Repr(rule.Prefix)}, " +
        $"'Filter': {(rule.Filter is null ? "None" : $"{{'Prefix': {Py.Repr(rule.Filter.Prefix)}}}")}}}";

    /// <summary><c>_versioned_bucket(ctx, s3, prefix)</c>: tagged with the check, versioning enabled.</summary>
    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await ctx.S3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = name,
            TagSet = [new Tag { Key = "sim2real", Value = Check }],
        });
        await ctx.S3.PutBucketVersioningAsync(new PutBucketVersioningRequest
        {
            BucketName = name,
            VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled },
        });
        return name;
    }
}
