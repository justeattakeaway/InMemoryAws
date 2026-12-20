// Translated from behavioral/s3/check_delete_object_on_slash_key_beside_folder_object_leaves_bucket_and_folder.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Net;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-object-on-slash-key-beside-folder-object-leaves-bucket-and-folder</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectOnSlashKeyBesideFolderObjectLeavesBucketAndFolder
{
    private const string Check = "delete-object-on-slash-key-beside-folder-object-leaves-bucket-and-folder";

    /// <summary>
    /// Deleting the absent object key '/' (path /&lt;bucket&gt;//) beside a 'dir/' object answers 204:
    /// it is an object delete, not a bucket delete, so 'dir/' still lists and the bucket still exists.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-object-on-slash-key-beside-folder-object-leaves-bucket-and-folder")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3Client(pathStyle: true);
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-slashdel-", client: s3);
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "dir/", ContentBody = string.Empty });
        Ensure(put.HttpStatusCode == HttpStatusCode.OK, $"PutObject of 'dir/' answered {(int)put.HttpStatusCode}");
        var keys = await S3Fidelity.SortedKeys(s3, bucket);
        Ensure(keys.SequenceEqual(["dir/"]), $"before the delete the bucket listed {Py.Repr(keys)}");

        // boto3 sends DeleteObject of key '/' to /<bucket>//; the .NET SDK may rewrite a leading
        // slash, so the request goes signed over raw HTTP to exactly that path.
        var (status, code, message) = await S3Fidelity.SignedRaw(ctx, "DELETE", bucket, "/", []);
        Ensure(status == 204, $"DeleteObject on the absent key '/' answered HTTP {status} ({Py.Repr(code)}: {Py.Repr(message)}), expected 204");
        var listed = await S3Fidelity.SortedKeys(s3, bucket);
        Ensure(listed.SequenceEqual(["dir/"]), $"after deleting key '/' the bucket lists {Py.Repr(listed)}, expected ['dir/']");
        var head = await s3.GetObjectMetadataAsync(bucket, "dir/");
        Ensure(head.ContentLength == 0, $"'dir/' now has ContentLength {head.ContentLength}");
        var hb = await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket });
        Ensure(hb.HttpStatusCode == HttpStatusCode.OK, $"HeadBucket after the delete answered {(int)hb.HttpStatusCode}");
    }
}
