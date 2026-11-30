// Translated from behavioral/s3/check_s3_get_object_attributes_reports_size_and_unquoted_etag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-get-object-attributes-reports-size-and-unquoted-etag</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3GetObjectAttributesReportsSizeAndUnquotedEtag
{
    /// <summary>
    /// GetObjectAttributes reports the same size and ETag a listing does, with the ETag UNQUOTED.
    /// ObjectSize equals ListObjectsV2's Size, StorageClass defaults to STANDARD, and the ETag is the
    /// same MD5 but WITHOUT the double quotes ListObjectsV2 and HeadObject carry.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-get-object-attributes-reports-size-and-unquoted-etag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "sim2real-scn-goa-");
        var put = await Put(s3, bucket, Dir1 + Leaf, Body);

        var listed = await ListAll(s3, bucket);
        Ensure(listed.Count == 1, $"one object was written; the listing returned {Py.Repr(Triples(listed))}");
        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = Dir1 + Leaf,
            ObjectAttributes = [ObjectAttributes.ETag, ObjectAttributes.ObjectSize, ObjectAttributes.StorageClass],
        });
        Ensure(
            attrs.ObjectSize == listed[0].Size && listed[0].Size == 14,
            $"ObjectSize {Py.Repr(attrs.ObjectSize)} must equal the listed Size {Py.Repr(listed[0].Size)}");
        var md5 = S3Fidelity.Md5Hex(Body);
        Ensure(attrs.ETag == md5, $"GetObjectAttributes returns the ETag WITHOUT quotes, {Py.Repr(md5)}; got {Py.Repr(attrs.ETag)}");
        Ensure(
            listed[0].ETag == "\"" + attrs.ETag + "\"",
            $"the listing's quoted ETag {Py.Repr(listed[0].ETag)} must be the attributes' ETag in quotes");
        Ensure(
            attrs.StorageClass?.Value == "STANDARD",
            $"no storage class was requested, so it must default to STANDARD; got {Py.Repr(attrs.StorageClass?.Value)}");
        Ensure(
            attrs.VersionId == put.VersionId,
            $"the attributes must describe the current version {Py.Repr(put.VersionId)}; got {Py.Repr(attrs.VersionId)}");
    }
}
