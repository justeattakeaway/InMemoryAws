// Translated from behavioral/s3/check_put_object_append_with_user_metadata_to_an_existing_object_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-append-with-user-metadata-to-an-existing-object-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectAppendWithUserMetadataToAnExistingObjectRejected
{
    /// <summary>One documented S3 Express One Zone Availability Zone ID per Region.</summary>
    private static readonly Dictionary<string, string> ZoneForRegion = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az5",
        ["us-east-2"] = "use2-az2",
        ["us-west-2"] = "usw2-az3",
        ["eu-west-1"] = "euw1-az3",
    };

    private static readonly (string?, string?) MetadataOnAppend = (
        "InvalidArgument",
        "Cannot specify both a write offset value and user-defined object metadata for existing objects.");

    /// <summary>
    /// User metadata may ride on an offset-0 write that creates an object, but an append to an
    /// existing object that carries metadata is refused and leaves its bytes and metadata as they were.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-append-with-user-metadata-to-an-existing-object-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var zone = ZoneForRegion.GetValueOrDefault(ctx.Region);
        Ensure(zone is not null, $"no S3 Express One Zone Availability Zone ID listed for {Py.Repr(ctx.Region)}");
        var plain = ctx.S3Control;
        var s3 = ctx.S3;
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, plain, FidelityContext.UniqueName("sim2real-meta"), [zone]);

        const string key = "journal/day.csv";
        var opening = "id,value\n"u8.ToArray();
        await s3.PutObjectAsync(Write(bucket, key, opening, 0, "sensor-a"));
        var first = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(first.ContentLength == opening.Length, $"the offset-0 write stored {first.ContentLength} bytes, expected {opening.Length}");
        Ensure(IsSensorA(first.Metadata), $"the offset-0 write stored metadata {Py.Repr(S3Fidelity.UserMetadata(first.Metadata))}");

        var row = "1,42\n"u8.ToArray();
        var got = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAsync(Write(bucket, key, row, opening.Length, "sensor-b")),
            "the call was expected to be refused and succeeded");
        Ensure(got == MetadataOnAppend, $"an append carrying metadata gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(MetadataOnAppend)}");
        using (var kept = await s3.GetObjectAsync(bucket, key))
        {
            var body = await S3Fidelity.ReadBody(kept);
            Ensure(body.SequenceEqual(opening), $"the refused append changed the bytes to {Py.Repr(body)}, expected {Py.Repr(opening)}");
            Ensure(IsSensorA(kept.Metadata), $"the refused append changed the metadata to {Py.Repr(S3Fidelity.UserMetadata(kept.Metadata))}");
        }

        await S3Fidelity.Append(s3, bucket, key, row, opening.Length);
        using var grown = await s3.GetObjectAsync(bucket, key);
        var grownBody = await S3Fidelity.ReadBody(grown);
        byte[] want = [.. opening, .. row];
        Ensure(grownBody.SequenceEqual(want), $"the same append without metadata left {Py.Repr(grownBody)}, expected {Py.Repr(want)}");
        Ensure(IsSensorA(grown.Metadata), $"the append without metadata left metadata {Py.Repr(S3Fidelity.UserMetadata(grown.Metadata))}");
    }

    private static PutObjectRequest Write(string bucket, string key, byte[] body, long offset, string source)
    {
        var request = new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body), WriteOffsetBytes = offset };
        request.Metadata.Add("source", source);
        return request;
    }

    private static bool IsSensorA(MetadataCollection metadata) =>
        Py.Equal(S3Fidelity.UserMetadata(metadata), new Dictionary<string, string> { ["source"] = "sensor-a" });
}
