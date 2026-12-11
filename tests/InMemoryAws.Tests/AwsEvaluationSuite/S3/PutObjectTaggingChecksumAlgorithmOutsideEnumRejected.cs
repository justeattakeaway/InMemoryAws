// Translated from behavioral/s3/check_put_object_tagging_checksum_algorithm_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-tagging-checksum-algorithm-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectTaggingChecksumAlgorithmOutsideEnumRejected
{
    private const string AlgorithmHeader = "x-amz-sdk-checksum-algorithm";
    private const string Crc32Header = "x-amz-checksum-crc32";
    private const string OutsideEnum = "SHA384";

    private static Tagging TagSet(string key, string value) => new() { TagSet = [new Tag { Key = key, Value = value }] };

    /// <summary>
    /// PutObjectTagging naming a checksum algorithm outside the enum, beside a valid CRC32 checksum,
    /// is refused and leaves the tag set unchanged; the listed CRC32 algorithm sent the same way is
    /// accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-tagging-checksum-algorithm-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // The SDK refuses an algorithm it does not know, so the header is rewritten after the
        // SDK has computed its CRC32 checksum and before the request is signed. Each rewritten
        // request is logged as (algorithm header values, CRC32 checksum header present).
        string? rewrite = null;
        List<(string? Algorithm, bool Crc)> sent = [];
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (rewrite is not null && request.OriginalRequest is PutObjectTaggingRequest)
            {
                // Header assignment appends; drop the SDK's own value so exactly one is sent.
                S3Fidelity.SetRequestHeader(request, AlgorithmHeader, rewrite);
                sent.Add((S3Fidelity.RequestHeader(request, AlgorithmHeader), !string.IsNullOrEmpty(S3Fidelity.RequestHeader(request, Crc32Header))));
            }
        });
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-s3-tagalg-", client: s3);
        const string key = "records/entry.txt";

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "tagged entry" });

        await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket, Key = key, ChecksumAlgorithm = ChecksumAlgorithm.SHA256, Tagging = TagSet("stage", "review"),
        });
        var accepted = await S3Fidelity.ReadObjectTagSet(s3, bucket, key);
        Ensure(Same(accepted, "stage", "review"), $"after the SHA256 write the tag set read {Py.Repr(S3Fidelity.TagSetAsDicts(accepted))}");

        async Task RewrittenWrite(string algorithm, string value)
        {
            rewrite = algorithm;
            try
            {
                await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest { BucketName = bucket, Key = key, Tagging = TagSet("stage", value) });
            }
            finally
            {
                rewrite = null;
            }
        }

        await RewrittenWrite("CRC32", "approved");
        var neighbour = await S3Fidelity.ReadObjectTagSet(s3, bucket, key);
        Ensure(Same(neighbour, "stage", "approved"), $"after the rewritten CRC32 write the tag set read {Py.Repr(S3Fidelity.TagSetAsDicts(neighbour))}");
        var error = await S3Fidelity.Error(() => RewrittenWrite(OutsideEnum, "final"), "expected the tagging write to be refused, but it succeeded");
        var (code, message, status) = (error.Code, error.Message, (int)error.StatusCode);

        Ensure(sent.SequenceEqual([("CRC32", true), (OutsideEnum, true)]),
            "each rewritten write should send one algorithm header beside a CRC32 checksum header; " +
            $"sent [{string.Join(", ", sent.Select(s => $"([{Py.Repr(s.Algorithm)}], {(s.Crc ? "True" : "False")})"))}]");
        Ensure(code == "InvalidRequest" && status == 400,
            $"the out-of-enum algorithm was refused with {Py.Repr(code)} {Py.Repr(message)}, HTTP {status}");
        Ensure(message == "Value for x-amz-sdk-checksum-algorithm header is invalid.",
            $"the refusal message was {Py.Repr(message)}");

        var after = await S3Fidelity.ReadObjectTagSet(s3, bucket, key);
        Ensure(Same(after, "stage", "approved"), $"the refused write changed the tag set to {Py.Repr(S3Fidelity.TagSetAsDicts(after))}");
    }

    private static bool Same(List<Tag> tags, string key, string value) =>
        tags.Count == 1 && tags[0].Key == key && tags[0].Value == value;
}
