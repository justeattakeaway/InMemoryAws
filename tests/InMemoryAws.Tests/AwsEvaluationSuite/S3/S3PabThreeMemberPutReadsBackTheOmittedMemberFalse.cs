// Translated from behavioral/s3/check_s3_pab_three_member_put_reads_back_the_omitted_member_false.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-three-member-put-reads-back-the-omitted-member-false</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabThreeMemberPutReadsBackTheOmittedMemberFalse
{
    /// <summary>
    /// A PutPublicAccessBlock naming three members replaces the document rather than merging into the
    /// all-True default: the omitted BlockPublicAcls reads back as an explicit False.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-three-member-put-reads-back-the-omitted-member-false")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-scn-pab-three-", _ => { });

        var before = await S3Fidelity.PabDocument(s3, bucket);
        Ensure(
            before.GetValueOrDefault("BlockPublicAcls") is true,
            $"precondition: a new bucket starts with BlockPublicAcls True, so the put below has something to overwrite; got {Py.Repr(before)}");

        await S3Fidelity.PutPab(s3, bucket, ignoreAcls: true, policy: true, restrict: true);

        var after = await S3Fidelity.PabDocument(s3, bucket);
        var flags = S3Fidelity.PabFlags.Order(StringComparer.Ordinal).ToList();
        Ensure(
            after.Keys.Order(StringComparer.Ordinal).SequenceEqual(flags),
            $"the read-back document must still carry all four members, the omitted one included; got {Py.Repr(after)}");
        Ensure(
            S3Fidelity.SamePab(after, S3Fidelity.PabDict(false, true, true, true)),
            "the omitted BlockPublicAcls must read back as an explicit False (the put replaces the document, it does not merge " +
            $"into the all-True default); got {Py.Repr(after)}");
    }
}
