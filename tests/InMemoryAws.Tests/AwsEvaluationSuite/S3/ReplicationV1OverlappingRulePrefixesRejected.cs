// Translated from behavioral/s3/check_replication_v1_overlapping_rule_prefixes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-v1-overlapping-rule-prefixes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationV1OverlappingRulePrefixesRejected
{
    private const string Check = "replication-v1-overlapping-rule-prefixes-rejected";
    private const string Outer = "invoices/";
    private const string Inner = "invoices/2025/";
    private const string Disjoint = "receipts/";
    private const string Replacement = "archive/";
    private const string Code = "InvalidRequest";
    private const string Message = $"Found overlapping prefixes '{Outer}' and '{Inner}'";

    /// <summary>
    /// A V1 replication configuration whose rule prefixes overlap is refused and leaves the bucket's
    /// accepted configuration of disjoint prefixes in place, while a disjoint replacement is accepted.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_ReplicationRule.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-v1-overlapping-rule-prefixes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = await Bucket(ctx, s3, "sim2real-ovlsrc-");
        var dest = await Bucket(ctx, s3, "sim2real-ovldst-");
        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-s3ovl-"));

        var disjoint = Config(dest, Outer, Disjoint);
        var stop = Math.Max(5.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        // A role created moments ago can be refused until IAM has propagated it.
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => S3Fidelity.PutReplication(s3, source, roleArn, disjoint));
            if (error is null)
            {
                break;
            }

            if (error.Code is not ("InvalidRequest" or "AccessDenied") || attempt == 7 || clock.Elapsed.TotalSeconds > stop)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Min(2.0 * Math.Pow(2, attempt), 15.0)));
        }

        ctx.OnCleanup(() => Teardown(() => s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source }), "NoSuchBucket"));

        var refused = await S3Fidelity.Error(
            () => S3Fidelity.PutReplication(s3, source, roleArn, Config(dest, Outer, Inner)),
            "the call was expected to be refused but it succeeded");
        Ensure(refused.Code == Code, $"overlapping prefixes {Py.Repr(Outer)} and {Py.Repr(Inner)} were refused with {Py.Repr(refused.Code)}");
        Ensure(refused.Message == Message, $"the overlap refusal's message was {Py.Repr(refused.Message)}");

        var prefixes = await Prefixes(s3, source);
        string[] accepted = [.. new[] { Outer, Disjoint }.Order(StringComparer.Ordinal)];
        Ensure(
            prefixes.SequenceEqual(accepted),
            $"after the refusal the bucket replicates prefixes {Repr(prefixes)}, expected the accepted {Repr(accepted)}");

        await S3Fidelity.PutReplication(s3, source, roleArn, Config(dest, Outer, Replacement));
        prefixes = await Prefixes(s3, source);
        string[] replaced = [.. new[] { Outer, Replacement }.Order(StringComparer.Ordinal)];
        Ensure(
            prefixes.SequenceEqual(replaced),
            $"a disjoint replacement left the bucket replicating prefixes {Repr(prefixes)}, expected {Repr(replaced)}");
    }

#pragma warning disable CS0618 // The check writes the V1 schema's rule-level Prefix.
    private static ReplicationRule[] Config(string dest, params string[] prefixes) =>
        [.. prefixes.Select((p, i) => new ReplicationRule
        {
            Id = $"rule-{i}",
            Prefix = p,
            Status = ReplicationRuleStatus.Enabled,
            Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}" },
        })];

    private static async Task<List<string?>> Prefixes(IAmazonS3 s3, string bucket) =>
        [.. (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket })).Configuration.Rules
            .Select(r => r.Prefix)
            .Order(StringComparer.Ordinal)];
#pragma warning restore CS0618

    private static string Repr(IEnumerable<string?> values) => "[" + string.Join(", ", values.Select(Py.Repr)) + "]";

    private static async Task<string> Bucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    /// <summary>A cleanup running <paramref name="undo"/>; only the resource's own not-found codes count as gone.</summary>
    private static async Task Teardown(Func<Task> undo, params string[] notFound)
    {
        try
        {
            await undo();
        }
        catch (AmazonS3Exception ex) when (notFound.Contains(ex.ErrorCode))
        {
        }
    }
}
