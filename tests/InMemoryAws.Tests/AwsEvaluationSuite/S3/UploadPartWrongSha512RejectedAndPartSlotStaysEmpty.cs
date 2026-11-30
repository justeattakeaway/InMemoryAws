// Translated from behavioral/s3/check_upload_part_wrong_sha512_rejected_and_part_slot_stays_empty.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-wrong-sha512-rejected-and-part-slot-stays-empty</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartWrongSha512RejectedAndPartSlotStaysEmpty
{
    private const string Check = "upload-part-wrong-sha512-rejected-and-part-slot-stays-empty";

    /// <summary>
    /// An UploadPart whose x-amz-checksum-sha512 is not the digest of its bytes is refused with
    /// BadDigest and stores no part; the same part sent with its true SHA512 is then accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-wrong-sha512-rejected-and-part-slot-stays-empty")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-up512-");

        const string key = "intake/batch.dat";
        var upload = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, ChecksumAlgorithm = ChecksumAlgorithm.SHA512 });
        var uploadId = upload.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, key, uploadId));

        var payload = S3Fidelity.RepeatText("row-0001,accepted,42\n", 64);
        var other = S3Fidelity.RepeatText("row-0001,accepted,43\n", 64);
        var trueDigest = Sha512(payload);
        var otherDigest = Sha512(other);
        Ensure(trueDigest != otherDigest, "the two payload digests unexpectedly collided");

        Task<UploadPartResponse> Put(int number, byte[] body, string checksum) => s3.UploadPartAsync(new UploadPartRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartNumber = number,
            InputStream = new MemoryStream(body),
            ChecksumSHA512 = checksum,
        });

        var control = await Put(1, other, otherDigest);
        Ensure(control.ChecksumSHA512 == otherDigest, $"part 1 with its own digest echoed {Py.Repr(control.ChecksumSHA512)}, sent {Py.Repr(otherDigest)}");

        var (code, message) = await S3Fidelity.ErrorPair(() => Put(2, payload, otherDigest), "expected a refusal, the call succeeded");
        Ensure(code == "BadDigest", $"UploadPart with a foreign SHA512 answered code {Py.Repr(code)}, expected BadDigest");
        const string want = "The SHA512 you specified did not match the calculated checksum.";
        Ensure(message == want, $"UploadPart with a foreign SHA512 answered message {Py.Repr(message)}, expected {Py.Repr(want)}");

        var afterRefusal = await PartNumbers(s3, bucket, key, uploadId);
        Ensure(
            afterRefusal is [var only] && only == (1, otherDigest),
            $"after the refused part 2, ListParts returned {Py.Repr(afterRefusal)}; only part 1 should exist");

        var accepted = await Put(2, payload, trueDigest);
        Ensure(accepted.ChecksumSHA512 == trueDigest, $"part 2 with its true digest echoed {Py.Repr(accepted.ChecksumSHA512)}, sent {Py.Repr(trueDigest)}");
        var final = await PartNumbers(s3, bucket, key, uploadId);
        Ensure(
            final is [var p1, var p2] && p1 == (1, otherDigest) && p2 == (2, trueDigest),
            $"after the accepted part 2, ListParts returned {Py.Repr(final)}");
    }

    private static string Sha512(byte[] data) => Convert.ToBase64String(SHA512.HashData(data));

    /// <summary><c>_part_numbers</c>: (PartNumber, ChecksumSHA512) of the first page of ListParts.</summary>
    private static async Task<List<(int?, string?)>> PartNumbers(IAmazonS3 s3, string bucket, string key, string uploadId) =>
        [.. ((await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId })).Parts ?? []).Select(p => (p.PartNumber, (string?)p.ChecksumSHA512))];
}
