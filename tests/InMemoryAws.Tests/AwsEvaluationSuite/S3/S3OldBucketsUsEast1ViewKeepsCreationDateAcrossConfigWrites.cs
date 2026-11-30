// Translated from behavioral/s3/check_s3_old_buckets_us_east_1_view_keeps_creation_date_across_config_writes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-us-east-1-view-keeps-creation-date-across-config-writes</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsUsEast1ViewKeepsCreationDateAcrossConfigWrites
{
    /// <summary>
    /// Listed through us-east-1, a bucket's CreationDate does not move when its configuration is
    /// written afterwards (tagging, versioning, encryption).
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-us-east-1-view-keeps-creation-date-across-config-writes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var region = Regional(ctx);
        var east = ctx.S3Client("us-east-1");
        var s3 = ctx.S3Client(region);
        var name = await NewBucket(ctx, "sim2real-scn-oldb-im-", region);
        var before = (await Poll(() => Dates(east, name), d => d.ContainsKey(name), timeoutS: 60.0, description: $"{name} lists via us-east-1"))[name];

        // Writes must land at least a second after the creation instant, or a date that DID move would be
        // indistinguishable at S3's whole-second resolution.
        await ClockPasses(before, 2);
        await Tag(s3, name, "probe", "age");
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        await s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = name,
            ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
            {
                ServerSideEncryptionRules =
                [
                    new ServerSideEncryptionRule
                    {
                        ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = ServerSideEncryptionMethod.AES256 },
                    },
                ],
            },
        });

        // Barrier: the writes are visible before the absence-of-change is judged.
        var tagset = await Poll(
            async () => ((await s3.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = name })).TagSet ?? []).Select(t => (t.Key, t.Value)).ToList(),
            t => t.SequenceEqual([("probe", "age")]),
            timeoutS: 60.0,
            description: "the tag write is readable");
        Ensure(tagset.SequenceEqual([("probe", "age")]), $"tag write not readable: {Py.Repr(tagset)}");
        var status = (await s3.GetBucketVersioningAsync(new GetBucketVersioningRequest { BucketName = name })).VersioningConfig?.Status?.Value;
        Ensure(status == "Enabled", $"the versioning write must be readable; got {Py.Repr(status)}");

        var after = (await Dates(east, name))[name];
        Ensure(
            after == before,
            $"via us-east-1 the CreationDate must survive configuration writes unchanged: {Iso(before)} -> {Iso(after)}");
    }
}
