// Translated from behavioral/s3/check_refused_chunked_overwrite_leaves_the_previous_object_whole.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.refused-chunked-overwrite-leaves-the-previous-object-whole</summary>
[Category("AwsEvaluationSuite")]
public sealed class RefusedChunkedOverwriteLeavesThePreviousObjectWhole
{
    private const string Check = "refused-chunked-overwrite-leaves-the-previous-object-whole";

    /// <summary>
    /// A streaming overwrite whose last data chunk fails its signature is refused after earlier valid
    /// chunks arrived and leaves the previous object whole; the valid overwrite stores every byte.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutObject.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/sigv4-streaming.html
    /// </summary>
    [Test]
    [DisplayName("s3.refused-chunked-overwrite-leaves-the-previous-object-whole")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-whole-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        const string key = "whole/object.bin";
        var original = S3Fidelity.RepeatText("original-object-", 64);
        var first = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(original) });

        var replacement = S3StreamPuts.Ramp((3 * 65536) + 1000, 7, 0, 251);
        var (status, raw) = await ChunkedPut(true);
        Ensure(status == 403, $"the overwrite with a bad tail chunk answered {status}: {S3StreamPuts.Start(raw, 400)}");
        var refused = S3Fidelity.XmlCodeMessage(raw);
        Ensure(
            refused == ("SignatureDoesNotMatch", S3Fidelity.SignatureMismatchMessage),
            $"the overwrite with a bad tail chunk was refused with {S3Fidelity.Repr(refused)}");

        var sizes = await ListedSizes(s3, bucket);
        Ensure(Py.Equal(sizes, new Dictionary<string, long> { [key] = original.Length }), $"after the refused overwrite the bucket lists {Py.Repr(sizes)}");
        using (var current = await s3.GetObjectAsync(bucket, key))
        {
            var kept = await S3Fidelity.ReadBody(current);
            Ensure(
                kept.SequenceEqual(original),
                $"the current object is {kept.Length} bytes starting {S3StreamPuts.Start(kept, 32)}, not the original {original.Length}");
            Ensure(current.ETag == first.ETag, $"ETag moved to {Py.Repr(current.ETag)} after the refusal");
        }

        // The same overwrite signed correctly replaces the object with every byte sent.
        (status, raw) = await ChunkedPut(false);
        Ensure(status == 200, $"the valid streaming overwrite answered {status}: {S3StreamPuts.Start(raw, 400)}");
        sizes = await ListedSizes(s3, bucket);
        Ensure(Py.Equal(sizes, new Dictionary<string, long> { [key] = replacement.Length }), $"after the valid overwrite the bucket lists {Py.Repr(sizes)}");
        using var latest = await s3.GetObjectAsync(bucket, key);
        var stored = await S3Fidelity.ReadBody(latest);
        Ensure(stored.SequenceEqual(replacement), $"the new current object is {stored.Length} bytes, not the {replacement.Length} bytes sent");
        Ensure(latest.ETag == S3Fidelity.Md5ETag(replacement), $"ETag {Py.Repr(latest.ETag)} is not the MD5 of the whole replacement");

        Task<(int Status, byte[] Body)> ChunkedPut(bool spoilLastDataChunk) =>
            S3StreamPuts.Put(ctx, bucket, key, replacement, "aws-chunked", piece: 65536, contentType: null, spoilLastDataChunk: spoilLastDataChunk);
    }

    private static async Task<Dictionary<string, long?>> ListedSizes(AmazonS3Client s3, string bucket) =>
        (await S3Fidelity.ListObjectEntries(s3, bucket)).ToDictionary(o => o.Key, o => o.Size);
}
