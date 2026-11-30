// Translated from behavioral/s3/check_s3_pab_new_bucket_reads_back_all_four_blocks_on.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-new-bucket-reads-back-all-four-blocks-on</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabNewBucketReadsBackAllFourBlocksOn
{
    /// <summary>
    /// A bucket created with an explicit ObjectOwnership of ObjectWriter still defaults every
    /// PublicAccessBlockConfiguration member to True: the two creation defaults are independent, and
    /// neither argument changes the other.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-new-bucket-reads-back-all-four-blocks-on")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-scn-pab-new-", r => r.ObjectOwnership = ObjectOwnership.ObjectWriter);

        var cfg = await S3Fidelity.PabDocument(s3, bucket);
        var flags = S3Fidelity.PabFlags.Order(StringComparer.Ordinal).ToList();
        Ensure(
            cfg.Keys.Order(StringComparer.Ordinal).SequenceEqual(flags),
            $"the default PublicAccessBlockConfiguration must carry exactly the four members {Py.Repr(flags)}; got {Py.Repr(cfg)}");
        Ensure(
            S3Fidelity.PabFlags.All(f => cfg[f] is true),
            $"a bucket created with ObjectOwnership=ObjectWriter and no public-access arguments must still default all four blocks to True; got {Py.Repr(cfg)}");

        var rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(
            rules.SequenceEqual(["ObjectWriter"]),
            $"an explicit ObjectOwnership must be honored, not overridden by the PublicAccessBlock default; got {Py.Repr(rules)}");
    }
}
