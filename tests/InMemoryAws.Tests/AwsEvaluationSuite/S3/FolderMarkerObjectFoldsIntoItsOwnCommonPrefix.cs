// Translated from behavioral/s3/check_folder_marker_object_folds_into_its_own_common_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Listing;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.folder-marker-object-folds-into-its-own-common-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class FolderMarkerObjectFoldsIntoItsOwnCommonPrefix
{
    /// <summary>
    /// A zero-byte 'empty/' marker is a subdirectory at the root and an object inside its own prefix.
    ///
    /// A console "Create folder" write: the key rolls into CommonPrefixes at the root (absent from
    /// Contents) and is the sole zero-byte object under Prefix='empty/'.
    /// </summary>
    [Test]
    [DisplayName("s3.folder-marker-object-folds-into-its-own-common-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "documents/sample.txt", ContentBody = "Hello world!!." });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "empty/", InputStream = new MemoryStream([]) });

        var root = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" });
        Ensure(
            Prefixes(root).SequenceEqual(["documents/", "empty/"]),
            $"the folder marker must surface as a subdirectory: expected ['documents/', 'empty/'], got {Py.Repr(Prefixes(root))}");
        Ensure(Keys(root).Count == 0, $"the marker is not a root object; Contents was {Py.Repr(Keys(root))}");

        var inside = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = "empty/", Delimiter = "/" });
        var contents = (inside.S3Objects ?? []).Select(o => (o.Key, o.Size)).ToList();
        Ensure(
            contents.SequenceEqual([("empty/", (long?)0)]),
            $"under Prefix='empty/' the marker is the one zero-byte object; got {Py.Repr(contents)}");
        Ensure(Prefixes(inside).Count == 0, $"the marker has no children, got prefixes {Py.Repr(Prefixes(inside))}");
        Ensure(inside.KeyCount == 1, $"KeyCount={Py.Repr(inside.KeyCount)}, expected 1");
    }
}
