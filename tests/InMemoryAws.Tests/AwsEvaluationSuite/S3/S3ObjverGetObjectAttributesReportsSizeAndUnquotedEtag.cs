// Translated from behavioral/s3/check_s3_objver_get_object_attributes_reports_size_and_unquoted_etag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-get-object-attributes-reports-size-and-unquoted-etag</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverGetObjectAttributesReportsSizeAndUnquotedEtag
{
    /// <summary>
    /// GetObjectAttributes answers "size and version id" directly, with the ETag UNQUOTED.
    ///
    /// A VersionId-qualified call must resolve to THAT version's size/ETag/VersionId, not the current
    /// one, and an unqualified call must default to the current version.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-get-object-attributes-reports-size-and-unquoted-etag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-goa-");
        var puts = await SeedEstate(ctx, bucket);
        var oldVid = puts.Prod.VersionId;
        var newerBody = "second revision"u8.ToArray();
        var newer = await S3Fidelity.PutWithoutContentType(ctx, bucket, ProdKey, newerBody);

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = ProdKey,
            VersionId = oldVid,
            ObjectAttributes = [ObjectAttributes.ETag, ObjectAttributes.ObjectSize, ObjectAttributes.StorageClass],
        });
        Ensure(
            attrs.ObjectSize == ProdBody.Length,
            $"GetObjectAttributes for the FIRST version must report its own size, {ProdBody.Length}, not "
            + $"the current version's; got {Py.Repr(attrs.ObjectSize)}");
        Ensure(attrs.VersionId == oldVid, $"the response must name the version it describes, {Py.Repr(oldVid)}; got {Py.Repr(attrs.VersionId)}");
        var quoted = puts.Prod.ETag;
        Ensure(quoted.StartsWith('"') && quoted.EndsWith('"'), $"PutObject's ETag is {Py.Repr(quoted)}");
        Ensure(
            attrs.ETag == quoted.Trim('"'),
            $"GetObjectAttributes reports the ETag WITHOUT quotes — {Py.Repr(quoted.Trim('"'))} — where "
            + $"PutObject reported {Py.Repr(quoted)}; got {Py.Repr(attrs.ETag)}");
        Ensure(attrs.StorageClass?.Value == "STANDARD", $"StorageClass was {Py.Repr(attrs.StorageClass?.Value)}");

        var cur = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest { BucketName = bucket, Key = ProdKey, ObjectAttributes = [ObjectAttributes.ObjectSize] });
        Ensure(
            (cur.VersionId, cur.ObjectSize) == (newer.VersionId, newerBody.Length),
            "without a VersionId the attributes must describe the CURRENT version "
            + $"{Py.Repr((newer.VersionId, newerBody.Length))}; got {Py.Repr((cur.VersionId, cur.ObjectSize))}");
    }
}
