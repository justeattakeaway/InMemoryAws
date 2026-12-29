// Translated from behavioral/s3/check_versioned_multipart_uploads_of_one_key_current_version_is_the_later_initiated.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.versioned-multipart-uploads-of-one-key-current-version-is-the-later-initiated</summary>
[Category("AwsEvaluationSuite")]
public sealed class VersionedMultipartUploadsOfOneKeyCurrentVersionIsTheLaterInitiated
{
    private const string Check = "versioned-multipart-uploads-of-one-key-current-version-is-the-later-initiated";

    /// <summary>
    /// With versioning on, two uploads of one key each add a version, and the current version is
    /// the upload initiated later even when the earlier-initiated upload completes last.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/mpuoverview.html
    /// </summary>
    [Test]
    [DisplayName("s3.versioned-multipart-uploads-of-one-key-current-version-is-the-later-initiated")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mpu-order-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);
        var status = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(status == "Enabled", $"versioning reads {Py.Repr(status)}, expected 'Enabled'");
        await AwaitVersionedWrites(s3, bucket);

        const string key = "builds/artifact.tar";
        var (earlierId, earlierPart) = await Initiate(ctx, s3, bucket, key, "build from the earlier upload"u8.ToArray());
        var (laterId, laterPart) = await Initiate(ctx, s3, bucket, key, "build from the later upload"u8.ToArray());
        Ensure(laterId != earlierId, "both initiations returned the same upload id");

        var laterDone = await S3Fidelity.Complete(s3, bucket, key, laterId, laterPart);
        var earlierDone = await S3Fidelity.Complete(s3, bucket, key, earlierId, earlierPart);
        var laterVersion = VersionId(laterDone.VersionId, "the later completion's");
        var earlierVersion = VersionId(earlierDone.VersionId, "the earlier completion's");
        Ensure(laterVersion != earlierVersion, "both completions report the same version id");

        using (var current = await s3.GetObjectAsync(bucket, key))
        {
            var currentBody = await S3Fidelity.ReadBody(current);
            Ensure(
                currentBody.AsSpan().SequenceEqual("build from the later upload"u8),
                $"the current version holds {Py.Repr(currentBody)}, expected the later-initiated upload's bytes");
            Ensure(current.VersionId == laterVersion, "the current version is not the one the later-initiated upload created");
        }

        var listed = (await S3ObjVerEstate.AllVersions(s3, bucket, key)).Versions
            .Where(v => v.Key == key)
            .ToDictionary(v => v.VersionId, v => v.IsLatest);
        Ensure(
            listed.Count == 2 && listed.GetValueOrDefault(laterVersion) == true && listed.GetValueOrDefault(earlierVersion) == false,
            $"versions of the key (id->IsLatest by role): later={listed.GetValueOrDefault(laterVersion)} earlier={listed.GetValueOrDefault(earlierVersion)} count={listed.Count}");
        using var olderObject = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = earlierVersion });
        var older = await S3Fidelity.ReadBody(olderObject);
        Ensure(older.AsSpan().SequenceEqual("build from the earlier upload"u8), $"the earlier upload's version holds {Py.Repr(older)}");
        var uploads = await S3Fidelity.OpenUploads(s3, bucket, key);
        Ensure(uploads.Count == 0, $"{uploads.Count} upload(s) still open after both completions");
    }

    /// <summary>Write a probe until it gets a real version id: enabling versioning takes effect late.</summary>
    private static async Task AwaitVersionedWrites(AmazonS3Client s3, string bucket)
    {
        string? got = null;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            got = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "probe/versioning", ContentBody = "probe" })).VersionId;
            if (got is not (null or "" or "null"))
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0, 0.5 * (attempt + 1))));
        }

        throw Fail($"writes still get version id {Py.Repr(got)} after versioning was enabled");
    }

    /// <summary>Returns <paramref name="value"/> once it has the documented form: URL-ready, at most 1024 bytes.</summary>
    private static string VersionId(string? value, string what)
    {
        Ensure(
            value is not null && Regex.IsMatch(value, @"\A[!-~]{1,1024}\z"),
            $"{what} version id {Py.Repr(value)} is not a URL-ready string of 1 to 1024 bytes");
        Ensure(value != "null", $"{what} version id is 'null' in a versioning-enabled bucket");
        return value;
    }

    /// <summary>Opens an upload of <paramref name="key"/> with <paramref name="chunk"/> as its single part.</summary>
    private static async Task<(string UploadId, PartETag Part)> Initiate(FidelityContext ctx, AmazonS3Client s3, string bucket, string key, byte[] chunk)
    {
        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, key)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        Ensure(!string.IsNullOrEmpty(uploadId), $"upload id {Py.Repr(uploadId)}");
        return (uploadId, S3Fidelity.Part(1, await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, chunk)));
    }
}
