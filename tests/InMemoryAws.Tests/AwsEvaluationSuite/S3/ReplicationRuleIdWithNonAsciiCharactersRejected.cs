// Translated from behavioral/s3/check_replication_rule_id_with_non_ascii_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-rule-id-with-non-ascii-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationRuleIdWithNonAsciiCharactersRejected
{
    private const string Check = "replication-rule-id-with-non-ascii-characters-rejected";

    /// <summary>
    /// PutBucketReplication refuses a rule ID with non-ASCII characters with InvalidArgument and
    /// keeps the stored configuration; the same ID spelled in ASCII is accepted and read back.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutBucketReplication.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-rule-id-with-non-ascii-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = await VersionedBucket(ctx, "sim2real-replid-src-");
        var dest = await VersionedBucket(ctx, "sim2real-replid-dst-");
        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-repl-id-"));

        // The legal neighbour: the same rule ID in plain ASCII is stored as sent.
        await S3Fidelity.PutReplication(s3, source, roleArn, Rule(dest, "regle-archive-ete"));
        var rules = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
        Ensure(
            rules.Select(r => r.Id).SequenceEqual(["regle-archive-ete"]),
            $"stored rule IDs are [{string.Join(", ", rules.Select(r => Py.Repr(r.Id)))}]");

        // Accented letters in the rule ID: refused with InvalidArgument and the rule-ID message.
        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutReplication(s3, source, roleArn, Rule(dest, "règle-archivé-été")),
            "the call was expected to be refused but returned {}");
        var got = (error.Code, error.Message);
        Ensure(
            got == (
                "InvalidArgument",
                "The specified replication rule Id is not valid. A rule Id must contain only ASCII " +
                "characters and at least one non-whitespace character, and must not contain ASCII " +
                "control characters."),
            $"a non-ASCII rule ID was answered with {S3Fidelity.Repr(got)}");

        // The refused configuration replaced nothing: the ASCII rule is still the only one.
        var after = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration;
        Ensure(
            after.Rules.Select(r => r.Id).SequenceEqual(["regle-archive-ete"]),
            $"after the refusal the stored rules are [{string.Join(", ", after.Rules.Select(r => Py.Repr(r.Id)))}]");
        Ensure(after.Role == roleArn, "after the refusal the stored role changed");
    }

    private static ReplicationRule Rule(string dest, string ruleId) => new()
    {
        Id = ruleId,
        Priority = 1,
        Status = ReplicationRuleStatus.Enabled,
        Filter = new ReplicationRuleFilter { Prefix = "docs/" },
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}" },
    };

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
