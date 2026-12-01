// Translated from behavioral/s3/check_s3_objver_deleting_the_current_version_promotes_the_prior_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-deleting-the-current-version-promotes-the-prior-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverDeletingTheCurrentVersionPromotesThePriorVersion
{
    /// <summary>
    /// A VersionId-qualified delete removes just that version and writes no marker, so the key's
    /// next-newest version becomes current and its bytes answer an unqualified read.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-deleting-the-current-version-promotes-the-prior-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-prom-");
        var puts = await SeedEstate(ctx, bucket);
        var second = await S3Fidelity.PutWithoutContentType(ctx, bucket, ProdKey, "short-lived overwrite"u8.ToArray());

        // The .NET SDK reports an absent DeleteMarker as null; botocore leaves the key out.
        var resp = await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = ProdKey, VersionId = second.VersionId });
        Ensure(
            resp.VersionId == second.VersionId && resp.DeleteMarker is null,
            "a version-qualified delete must echo the deleted version id and write NO marker; got "
            + Py.Repr((resp.VersionId, resp.DeleteMarker)));
        var (versions, markers) = await S3Fidelity.AllVersions(s3, bucket);
        Ensure(markers.Count == 0, $"no delete marker may exist; got {Py.Repr(markers.Select(m => (m.Key, m.VersionId)))}");
        var prod = versions.Where(v => v.Key == ProdKey).Select(v => (v.VersionId, v.IsLatest, v.Size)).ToList();
        Ensure(
            Py.Equal(prod, new List<(string, bool?, long?)> { (puts.Prod.VersionId, true, ProdBody.Length) }),
            $"the original version must be the only and current version of prod_data.txt again; got {Py.Repr(prod)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, ProdKey);
        Ensure(body.AsSpan().SequenceEqual(ProdBody), $"an unqualified read must now return the original bytes; got {Py.Repr(body)}");
    }
}
