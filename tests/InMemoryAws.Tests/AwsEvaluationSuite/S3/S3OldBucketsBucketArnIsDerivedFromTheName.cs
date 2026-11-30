// Translated from behavioral/s3/check_s3_old_buckets_bucket_arn_is_derived_from_the_name.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-bucket-arn-is-derived-from-the-name</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsBucketArnIsDerivedFromTheName
{
    /// <summary>
    /// Every listed entry's BucketArn is `arn:&lt;partition&gt;:s3:::&lt;name&gt;` — no region, no account — and
    /// HeadBucket returns the same ARN for the same bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-bucket-arn-is-derived-from-the-name")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var region = Regional(ctx);
        var tok = FidelityContext.UniqueName("sim2real-scn-oldb-arn-");
        var made = new[]
        {
            await NewBucket(ctx, $"{tok}-r", region, exact: true),
            await NewBucket(ctx, $"{tok}-e", "us-east-1", exact: true),
        }.Order(StringComparer.Ordinal).ToList();
        var s3 = ctx.S3Client(region);
        var partition = ctx.CallerArn.Split(':')[1];

        var entries = await Poll(() => ListAll(s3, tok), e => e.Count == 2, timeoutS: 60.0, description: "both buckets list");
        var arns = entries.ToDictionary(b => b.BucketName, b => b.BucketArn, StringComparer.Ordinal);
        Ensure(
            Py.Equal(arns, made.ToDictionary(n => n, n => (string?)$"arn:{partition}:s3:::{n}", StringComparer.Ordinal)),
            $"BucketArn must be arn:{partition}:s3:::<name> for every entry; got {Py.Repr(arns)}");
        foreach (var n in made)
        {
            var head = (await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = n })).BucketArn;
            Ensure(head == arns[n], $"HeadBucket must agree with the listing on {n}'s ARN: {Py.Repr(head)} vs {Py.Repr(arns[n])}");
        }
    }
}
