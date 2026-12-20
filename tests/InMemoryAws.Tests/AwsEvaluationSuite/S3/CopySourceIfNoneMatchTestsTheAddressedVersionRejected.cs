// Translated from behavioral/s3/check_copy_source_if_none_match_tests_the_addressed_version_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-source-if-none-match-tests-the-addressed-version-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopySourceIfNoneMatchTestsTheAddressedVersionRejected
{
    private const string Check = "copy-source-if-none-match-tests-the-addressed-version-rejected";
    private const string Key = "ledger/entry.txt";

    private static readonly byte[] First = "first revision of the entry\n"u8.ToArray();
    private static readonly byte[] Second = "second revision, now current\n"u8.ToArray();
    private static readonly (int Status, string? Code, string? Message) Failed =
        (412, "PreconditionFailed", "At least one of the pre-conditions you specified did not hold");

    /// <summary><c>(status, code, message)</c> of <paramref name="call"/>; a success is <c>(200, None, None)</c>.</summary>
    private static async Task<(int Status, string? Code, string? Message)> Outcome(Func<Task> call) =>
        await FidelityContext.CaptureError(call) is { } error ? ((int)error.StatusCode, error.Code, error.Message) : (200, null, null);

    private static string Repr((int Status, string? Code, string? Message) o) => $"({o.Status}, {Py.Repr(o.Code)}, {Py.Repr(o.Message)})";

    private static async Task<bool> Exists(IAmazonS3 s3, string bucket, string key)
    {
        if (await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key)) is not { } error)
        {
            return true;
        }

        return error.Code == "404" || error.StatusCode == System.Net.HttpStatusCode.NotFound ? false : throw error.Exception;
    }

    private static Task<CopyObjectResponse> Copy(IAmazonS3 s3, string bucket, string dest, string? versionId, string ifNoneMatch) =>
        s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = Key,
            SourceVersionId = versionId,
            DestinationBucket = bucket,
            DestinationKey = dest,
            ETagToNotMatch = ifNoneMatch,
        });

    /// <summary>
    /// CopySourceIfNoneMatch is evaluated against the version CopySource names, not the current
    /// one: the older version's own ETag refuses the copy 412, the current ETag lets it through.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-source-if-none-match-tests-the-addressed-version-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-cpv-", tags: [new Tag { Key = "sim2real", Value = Check }]);
        await S3Fidelity.EnableVersioning(s3, bucket);

        var first = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(First) });
        var second = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(Second) });
        Ensure(first.ETag != second.ETag, $"two distinct bodies share the ETag {Py.Repr(first.ETag)}");

        // The current version's ETag differs from the addressed older version's: the copy proceeds.
        var copied = await Copy(s3, bucket, "copies/allowed.txt", first.VersionId, second.ETag);
        Ensure(copied.SourceVersionId == first.VersionId, $"the copy names source version {Py.Repr(copied.SourceVersionId)}, not the addressed one");
        var body = await S3Fidelity.GetBytes(s3, bucket, "copies/allowed.txt");
        Ensure(body.SequenceEqual(First), $"the copy of the older version holds {Py.Repr(body)}, expected {Py.Repr(First)}");

        // The addressed version's own ETag matches, so the copy is refused and writes nothing.
        var got = await Outcome(() => Copy(s3, bucket, "copies/refused.txt", first.VersionId, first.ETag));
        Ensure(got == Failed, $"copying the older version guarded by its own ETag gave {Repr(got)}");
        Ensure(!await Exists(s3, bucket, "copies/refused.txt"), "the refused copy wrote its destination");

        // Without a VersionId the same guard is tested against the current version, which differs.
        await Copy(s3, bucket, "copies/current.txt", null, first.ETag);
        body = await S3Fidelity.GetBytes(s3, bucket, "copies/current.txt");
        Ensure(body.SequenceEqual(Second), $"the unversioned copy holds {Py.Repr(body)}, expected the current {Py.Repr(Second)}");

        // And the current version's own ETag refuses the unversioned copy.
        got = await Outcome(() => Copy(s3, bucket, "copies/refused-current.txt", null, second.ETag));
        Ensure(got == Failed, $"copying the current version guarded by its own ETag gave {Repr(got)}");
        Ensure(!await Exists(s3, bucket, "copies/refused-current.txt"), "the refused copy wrote its destination");

        var keys = await S3CoreFidelity.ListAllKeys(s3, bucket, "copies/");
        keys.Sort(StringComparer.Ordinal);
        Ensure(keys.SequenceEqual(["copies/allowed.txt", "copies/current.txt"]), $"copies present: {Py.Repr(keys)}");
    }
}
