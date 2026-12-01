// Translated from behavioral/s3/check_delete_object_tagging_addressed_to_a_delete_marker_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-object-tagging-addressed-to-a-delete-marker-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectTaggingAddressedToADeleteMarkerRejected
{
    private const string Check = "delete-object-tagging-addressed-to-a-delete-marker-rejected";

    /// <summary>
    /// A delete marker carries no tag set, so DeleteObjectTagging aimed at its version id is
    /// refused with 405; the tagged data version underneath keeps its tags until addressed itself.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-object-tagging-addressed-to-a-delete-marker-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-dotdm-");
        await S3Fidelity.SetVersioning(s3, bucket, VersionStatus.Enabled);
        const string key = "ledger/2026-q3.csv";
        var data = "account,balance\nops,4200\n"u8.ToArray();
        var written = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(data),
            TagSet = [new Tag { Key = "team", Value = "finance" }, new Tag { Key = "retain", Value = "seven-years" }],
        });
        var dataVersion = written.VersionId;
        var tombstone = await s3.DeleteObjectAsync(bucket, key);
        Ensure(tombstone.DeleteMarker == "true", $"deleting the key minted no marker: DeleteMarker={Py.Repr(tombstone.DeleteMarker)}");
        var markerVersion = tombstone.VersionId;

        var error = await S3Fidelity.ExpectError(
            () => s3.DeleteObjectTaggingAsync(new DeleteObjectTaggingRequest { BucketName = bucket, Key = key, VersionId = markerVersion }),
            "removing tags from a delete marker succeeded");
        Ensure((error.Code, error.Message) == ("MethodNotAllowed", "The specified method is not allowed against this resource."),
            $"DeleteObjectTagging on the delete marker's version was answered {Py.Repr(error.Code)}: {Py.Repr(error.Message)}");
        Ensure((int)error.StatusCode == 405, $"the refusal carried HTTP status {(int)error.StatusCode}, expected 405");

        var still = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key, VersionId = dataVersion })).Tagging;
        var pairs = S3Fidelity.TagPairs(still).OrderBy(t => t.Key, StringComparer.Ordinal).ToList();
        Ensure(pairs.SequenceEqual([("retain", "seven-years"), ("team", "finance")]), $"the data version's tags after the refusal were {S3Fidelity.TagRepr(still)}");

        // The same call addressed to the data version is accepted and empties its tag set.
        await s3.DeleteObjectTaggingAsync(new DeleteObjectTaggingRequest { BucketName = bucket, Key = key, VersionId = dataVersion });
        var cleared = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key, VersionId = dataVersion })).Tagging;
        Ensure((cleared ?? []).Count == 0, $"after removing the data version's tags it still lists {S3Fidelity.TagRepr(cleared)}");
        using var read = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = dataVersion });
        var body = await S3Fidelity.ReadBody(read);
        Ensure(body.SequenceEqual(data), $"the data version's bytes became {Py.Repr(body)}");
    }
}
