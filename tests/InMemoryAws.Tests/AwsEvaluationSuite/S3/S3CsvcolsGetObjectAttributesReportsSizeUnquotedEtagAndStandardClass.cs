// Translated from behavioral/s3/check_s3_csvcols_get_object_attributes_reports_size_unquoted_etag_and_standard_class.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-get-object-attributes-reports-size-unquoted-etag-and-standard-class</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsGetObjectAttributesReportsSizeUnquotedEtagAndStandardClass
{
    /// <summary>
    /// GetObjectAttributes reports the seeded CSV's size, its MD5 ETag WITHOUT the quotes PutObject
    /// uses, STANDARD storage and the current VersionId.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-get-object-attributes-reports-size-unquoted-etag-and-standard-class")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, put) = await Carve(ctx);
        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = SeedKey,
            ObjectAttributes = [ObjectAttributes.ETag, ObjectAttributes.ObjectSize, ObjectAttributes.StorageClass],
        });
        var md5 = S3Fidelity.Md5Hex(SeedBytes);
        Ensure(attrs.ObjectSize == SeedBytes.Length, $"ObjectSize must be {SeedBytes.Length}; got {Py.Repr(attrs.ObjectSize)}");
        Ensure(attrs.ETag == md5, $"GetObjectAttributes returns the ETag UNQUOTED ({Py.Repr(md5)}), unlike HeadObject; got {Py.Repr(attrs.ETag)}");
        Ensure(put!.ETag == $"\"{md5}\"", $"positive control: PutObject's ETag is the quoted MD5; got {Py.Repr(put.ETag)}");
        Ensure(attrs.StorageClass?.Value == "STANDARD", $"an object put with no storage class is STANDARD; got {Py.Repr(attrs.StorageClass?.Value)}");
        Ensure(
            attrs.VersionId == put.VersionId,
            $"the attributes describe the current version {Py.Repr(put.VersionId)}; got {Py.Repr(attrs.VersionId)}");
    }
}
