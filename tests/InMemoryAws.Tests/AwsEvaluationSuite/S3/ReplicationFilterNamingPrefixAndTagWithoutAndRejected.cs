// Translated from behavioral/s3/check_replication_filter_naming_prefix_and_tag_without_and_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-filter-naming-prefix-and-tag-without-and-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationFilterNamingPrefixAndTagWithoutAndRejected
{
    private const string Check = "replication-filter-naming-prefix-and-tag-without-and-rejected";
    private const string Malformed = "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>
    /// A replication Filter naming a Prefix and a Tag side by side is refused and nothing is
    /// applied; the same two predicates wrapped in And are accepted and read back as And.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_ReplicationRuleFilter.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-filter-naming-prefix-and-tag-without-and-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-behav-replboth-"));
        var destination = await VersionedBucket(ctx, "sim2real-behav-replboth-dst-");
        var source = await VersionedBucket(ctx, "sim2real-behav-replboth-src-");
        var target = $"arn:aws:s3:::{destination}";

        Task Put(ReplicationRuleFilter filter) => S3Fidelity.PutReplication(s3, source, roleArn, Base(target, filter));

        await Accept(ctx, () => Put(new ReplicationRuleFilter { Prefix = "books/" }));
        var applied = await ReplicationReadBack.Rules(ctx, s3, source);
        Ensure(
            applied is not null && applied.Select(r => ReplicationReadBack.FilterRepr(r.Filter)).SequenceEqual(["{'Prefix': 'books/'}"]),
            $"the prefix rule reads back as {ReplicationReadBack.RulesRepr(applied)}");

        await s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source });
        Ensure(await ReplicationReadBack.Rules(ctx, s3, source) is null, "DeleteBucketReplication left a configuration behind");

        // botocore sends the Filter exactly as the check builds it; the document goes over raw HTTP so the
        // .NET SDK's marshaller can't reshape it.
        var sideBySide = ReplicationReadBack.ConfigurationXml(
            roleArn,
            "<Rule><ID>finance</ID><Priority>3</Priority>" +
            "<Filter><Prefix>books/</Prefix><Tag><Key>owner</Key><Value>finance</Value></Tag></Filter>" +
            "<Status>Enabled</Status>" +
            $"<Destination><Bucket>{ReplicationReadBack.Escape(target)}</Bucket></Destination>" +
            "<DeleteMarkerReplication><Status>Disabled</Status></DeleteMarkerReplication></Rule>");
        var got = await ReplicationReadBack.RawPut(ctx, source, sideBySide);
        if (got == (null, null))
        {
            throw Fail("expected the call to be refused, but it succeeded");
        }

        Ensure(got == ("MalformedXML", Malformed), $"a Filter with Prefix and Tag side by side was answered {S3Fidelity.Repr(got)}");
        var leftOver = await ReplicationReadBack.Rules(ctx, s3, source);
        Ensure(leftOver is null, $"the refused Filter left a configuration behind: {ReplicationReadBack.RulesRepr(leftOver)}");

        var owner = new Tag { Key = "owner", Value = "finance" };
        var wrapped = new ReplicationRuleFilter { And = new ReplicationRuleAndOperator { Prefix = "books/", Tags = [owner] } };
        await Put(wrapped);
        var restored = await ReplicationReadBack.Rules(ctx, s3, source);
        Ensure(
            restored is not null && restored.Select(r => ReplicationReadBack.FilterRepr(r.Filter)).SequenceEqual([ReplicationReadBack.FilterRepr(wrapped)]),
            $"the And-wrapped Filter reads back as {ReplicationReadBack.RulesRepr(restored)}");
    }

    private static ReplicationRule Base(string target, ReplicationRuleFilter filter) => new()
    {
        Id = "finance",
        Status = ReplicationRuleStatus.Enabled,
        Priority = 3,
        Filter = filter,
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = new ReplicationDestination { BucketArn = target },
    };

    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var s3 = ctx.S3;
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    /// <summary>Send <paramref name="put"/> until S3 accepts it, waiting only while a new role is still propagating.</summary>
    private static async Task Accept(FidelityContext ctx, Func<Task> put)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(put);
            if (error is null)
            {
                return;
            }

            if (error.Code != "InvalidArgument" || ctx.TimeLeftSeconds < 30 || attempt == 7)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 16)));
        }
    }
}
