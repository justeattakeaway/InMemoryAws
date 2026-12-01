// Translated from behavioral/s3/check_s3_objver_object_metadata_is_per_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-object-metadata-is-per-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverObjectMetadataIsPerVersion
{
    /// <summary>
    /// Content-Type and user metadata belong to a VERSION, not a key: an overwrite with none does
    /// not inherit them from the version it replaced, and the replaced version keeps its own untouched.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-object-metadata-is-per-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3ObjVerEstate.NewVersionedBucket(ctx, "sim2real-scn-objver-meta-", tags: [("sim2real-behav", "true")]);
        var put = new PutObjectRequest
        {
            BucketName = bucket,
            Key = S3ObjVerEstate.ProdKey,
            InputStream = new MemoryStream(S3ObjVerEstate.ProdBody),
            ContentType = "text/plain",
        };
        put.Metadata.Add("owner", "ecommerce");
        put.Metadata.Add("tier", "prod");
        var first = await s3.PutObjectAsync(put);
        var archive = await S3Fidelity.PutWithoutContentType(ctx, bucket, S3ObjVerEstate.ArchiveKey, S3ObjVerEstate.ArchiveBody);
        var second = await S3Fidelity.PutWithoutContentType(ctx, bucket, S3ObjVerEstate.ProdKey, "rewritten"u8.ToArray());

        var hArch = await S3Fidelity.HeadObject(s3, bucket, S3ObjVerEstate.ArchiveKey, r => r.VersionId = archive.VersionId);
        var gotArch = (hArch.Headers.ContentType, S3Fidelity.UserMetadata(hArch.Metadata));
        Ensure(
            Py.Equal(gotArch, ("binary/octet-stream", new Dictionary<string, string>())),
            $"a put with no Content-Type gets S3's default binary/octet-stream and no user metadata; got {Py.Repr(gotArch)}");

        var hOld = await S3Fidelity.HeadObject(s3, bucket, S3ObjVerEstate.ProdKey, r => r.VersionId = first.VersionId);
        var gotOld = (hOld.Headers.ContentType, S3Fidelity.UserMetadata(hOld.Metadata), hOld.ContentLength);
        var wantOld = ("text/plain", new Dictionary<string, string> { ["owner"] = "ecommerce", ["tier"] = "prod" }, (long)S3ObjVerEstate.ProdBody.Length);
        Ensure(Py.Equal(gotOld, wantOld), $"the first version keeps its own type, user metadata and size; got {Py.Repr(gotOld)}");

        var hCur = await S3Fidelity.HeadObject(s3, bucket, S3ObjVerEstate.ProdKey);
        var gotCur = (hCur.VersionId, hCur.Headers.ContentType, S3Fidelity.UserMetadata(hCur.Metadata));
        Ensure(
            Py.Equal(gotCur, (second.VersionId, "binary/octet-stream", new Dictionary<string, string>())),
            "the overwrite set no type and no metadata, so the current version has neither — it does NOT "
            + $"inherit them from the version it replaced; got {Py.Repr(gotCur)}");
        Ensure(
            hOld.ServerSideEncryptionMethod?.Value == "AES256" && hCur.ServerSideEncryptionMethod?.Value == "AES256",
            $"every version is SSE-S3 encrypted by the bucket default; got {Py.Repr((hOld.ServerSideEncryptionMethod?.Value, hCur.ServerSideEncryptionMethod?.Value))}");
    }
}
