// Translated from behavioral/s3/check_presigned_put_signed_if_none_match_over_a_live_key_rejected_then_plain_url_replaces_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.presigned-put-signed-if-none-match-over-a-live-key-rejected-then-plain-url-replaces-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class PresignedPutSignedIfNoneMatchOverALiveKeyRejectedThenPlainUrlReplacesIt
{
    private const string Check = "presigned-put-signed-if-none-match-over-a-live-key-rejected-then-plain-url-replaces-it";
    private const string Key = "uploads/report.txt";
    private const string ContentType = "text/plain";

    /// <summary>
    /// <c>_assert_version_id</c>: a version id is a URL-ready opaque string of at most 1,024 bytes; S3 mints
    /// at least 32 characters.
    /// </summary>
    private static void AssertVersionId([NotNull] string? versionId, string what) =>
        Ensure(
            versionId is not null && Regex.IsMatch(versionId, @"\A[A-Za-z0-9._+/=-]{32,1024}\z", RegexOptions.None, TimeSpan.FromSeconds(1)),
            $"{what} version id {Py.Repr(versionId)} is not a URL-ready id of 32 to 1024 characters");

    /// <summary>
    /// <c>_seed</c>: writes the seed object once versioning has reached writes: a write that still lands as
    /// the null version is removed and sent again, at most 10 times.
    /// </summary>
    private static async Task<PutObjectResponse> Seed(IAmazonS3 s3, string bucket, byte[] body)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var written = await S3BucketCompare.Put(s3, bucket, Key, body, r => r.ContentType = ContentType);
            if (written.VersionId is not (null or "null"))
            {
                return written;
            }

            await s3.DeleteObjectAsync(bucket, Key, "null");
            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0 * (attempt + 1), 10.0)));
        }

        throw Fail("PutObject on a versioning-enabled bucket kept answering the null version");
    }

    /// <summary><c>_versions</c>: (version id, ETag, is latest) of every version of the key, sorted by id.</summary>
    private static async Task<List<(string VersionId, string ETag, bool? IsLatest)>> Versions(IAmazonS3 s3, string bucket) =>
        [.. (await S3Fidelity.Versions(s3, bucket, Key)).Select(v => (v.VersionId, v.ETag, v.IsLatest)).Order()];

    /// <summary>
    /// A presigned PUT signed with If-None-Match: * over a live key is refused 412 PreconditionFailed
    /// and stores nothing; the same URL without the condition replaces the object, answering an MD5
    /// ETag and a new version id that the version listing and a read of the body agree with.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/PresignedUrlUploadObject.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/conditional-writes.html
    /// </summary>
    [Test]
    [DisplayName("s3.presigned-put-signed-if-none-match-over-a-live-key-rejected-then-plain-url-replaces-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-psput-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);

        var firstBody = "quarterly figures, first draft\n"u8.ToArray();
        var first = await Seed(s3, bucket, firstBody);
        var firstVersion = first.VersionId;
        AssertVersionId(firstVersion, "seed PutObject");
        var firstETag = first.ETag;
        Ensure(firstETag == S3Fidelity.Md5ETag(firstBody), $"seed PutObject ETag {Py.Repr(firstETag)} is not the MD5 of the seed body");

        var replacement = "quarterly figures, signed-off revision with totals\n"u8.ToArray();
        var conditional = new Dictionary<string, string> { ["Content-Type"] = ContentType, ["If-None-Match"] = "*" };
        var conditionalUrl = S3Fidelity.Presign(ctx, "PUT", bucket, Key, 600, conditional);
        var (status, _, raw) = await S3Fidelity.Send(ctx, "PUT", conditionalUrl, conditional, replacement);
        Ensure(status == 412, $"conditional presigned PUT over a live key answered {status}: {S3Fidelity.Head(raw, 300)}");
        var got = S3Fidelity.XmlCodeMessage(raw);
        Ensure(
            got == ("PreconditionFailed", "At least one of the pre-conditions you specified did not hold"),
            $"conditional presigned PUT refusal was {S3Fidelity.Repr(got)}");

        var afterRefusal = await Versions(s3, bucket);
        Ensure(
            afterRefusal.SequenceEqual([(firstVersion, firstETag, true)]),
            $"the refused upload changed the key's versions: {afterRefusal.Count} version(s): {Py.Repr(afterRefusal)}");
        var kept = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(kept.SequenceEqual(firstBody), $"the refused upload changed the stored body to {Py.Repr(kept)}");

        var plain = new Dictionary<string, string> { ["Content-Type"] = ContentType };
        var plainUrl = S3Fidelity.Presign(ctx, "PUT", bucket, Key, 600, plain);
        (status, var headers, raw) = await S3Fidelity.Send(ctx, "PUT", plainUrl, plain, replacement);
        Ensure(status == 200, $"plain presigned PUT answered {status}: {S3Fidelity.Head(raw, 300)}");
        Ensure(raw.Length == 0, $"a successful presigned PUT carries no body, got {S3Fidelity.Head(raw, 300)}");
        var wantETag = S3Fidelity.Md5ETag(replacement);
        var etag = headers.GetValueOrDefault("etag");
        Ensure(etag == wantETag, $"presigned PUT ETag header {Py.Repr(etag)}, expected the body's MD5 {Py.Repr(wantETag)}");
        var newVersion = headers.GetValueOrDefault("x-amz-version-id");
        AssertVersionId(newVersion, "presigned PUT x-amz-version-id");
        Ensure(
            newVersion != firstVersion,
            $"presigned PUT on a versioned bucket answered x-amz-version-id {Py.Repr(newVersion)}; " +
            "a new version distinct from the seed's was expected");

        var head = await s3.GetObjectMetadataAsync(bucket, Key);
        Ensure(
            (head.VersionId, head.ETag, head.Headers.ContentType, head.ContentLength) == (newVersion, wantETag, ContentType, replacement.Length),
            $"current object after the presigned PUT reads etag={Py.Repr(head.ETag)} " +
            $"type={Py.Repr(head.Headers.ContentType)} length={head.ContentLength}, " +
            $"version matches header: {Py.Repr(head.VersionId == newVersion)}");
        var answered = headers.GetValueOrDefault("x-amz-server-side-encryption");
        Ensure(
            answered == head.ServerSideEncryptionMethod?.Value,
            $"PUT answered encryption {Py.Repr(answered)} but the stored object reads {Py.Repr(head.ServerSideEncryptionMethod?.Value)}");
        var stored = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(stored.SequenceEqual(replacement), $"current body after the presigned PUT is {Py.Repr(stored)}");

        var listing = await Versions(s3, bucket);
        (string, string, bool?)[] expected = [(firstVersion, firstETag, false), (newVersion, wantETag, true)];
        Ensure(
            listing.SequenceEqual(expected.Order()),
            $"version listing after the replacement holds {listing.Count} version(s): {Py.Repr(listing)}");
        using (var older = await s3.GetObjectAsync(bucket, Key, firstVersion))
        {
            var olderBody = await S3Fidelity.ReadBody(older);
            Ensure(olderBody.SequenceEqual(firstBody), $"the replaced version's body now reads {Py.Repr(olderBody)}");
        }

        var owner = (await S3Fidelity.ObjectAcl(s3, bucket, Key)).Owner.Id;
        var bucketOwner = (await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = bucket })).Owner.Id;
        Ensure(owner == bucketOwner, "the presigned upload is not owned by the bucket owner");
    }
}
