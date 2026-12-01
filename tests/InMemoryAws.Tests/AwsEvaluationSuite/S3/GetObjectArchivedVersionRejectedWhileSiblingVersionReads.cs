// Translated from behavioral/s3/check_get_object_archived_version_rejected_while_sibling_version_reads.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-object-archived-version-rejected-while-sibling-version-reads</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetObjectArchivedVersionRejectedWhileSiblingVersionReads
{
    private const string Message = "The operation is not valid for the object's storage class";

    /// <summary>
    /// Archival is per version: GetObject refuses a GLACIER version with InvalidObjectState whether
    /// it is current or reached by VersionId, while a STANDARD version of the same key still reads.
    /// </summary>
    [Test]
    [DisplayName("s3.get-object-archived-version-rejected-while-sibling-version-reads")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-arcver-");
        await S3Fidelity.TagBucket(s3, bucket, "get-object-archived-version-rejected-while-sibling-version-reads");
        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");
        const string key = "ledger/2024.bin";
        var coldBody = "archived generation"u8.ToArray();
        var warmBody = "live generation"u8.ToArray();

        var cold = (await S3Fidelity.PutWithClass(s3, bucket, key, coldBody, "GLACIER")).VersionId;
        var warm = (await S3Fidelity.PutWithClass(s3, bucket, key, warmBody)).VersionId;
        Ensure(cold != warm, "two writes to a versioned key returned the same VersionId");

        // The current version is STANDARD and reads; the archived one beneath it does not.
        using (var current = await s3.GetObjectAsync(bucket, key))
        {
            Ensure(current.VersionId == warm, "GetObject without VersionId did not serve the newest write");
            Ensure((await S3Fidelity.ReadBody(current)).SequenceEqual(warmBody), "the STANDARD current version did not read back");
        }

        var got = await Refusal(() => s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = cold }));
        Ensure(
            got == ("InvalidObjectState", Message),
            $"GetObject of the GLACIER noncurrent version gave {S3Fidelity.Repr(got)}, expected ('InvalidObjectState', {Py.Repr(Message)})");
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, VersionId = cold });
        Ensure(head.StorageClass == S3StorageClass.Glacier, $"HeadObject of the archived version reported StorageClass {Py.Repr(head.StorageClass?.Value)}");
        Ensure(head.ContentLength == coldBody.Length, $"HeadObject of the archived version reported ContentLength {Py.Repr(head.ContentLength)}");

        // An archived write on top makes the current read refuse, while the STANDARD one stays readable.
        var top = (await S3Fidelity.PutWithClass(s3, bucket, key, "archived again"u8.ToArray(), "GLACIER")).VersionId;
        got = await Refusal(() => s3.GetObjectAsync(bucket, key));
        Ensure(
            got == ("InvalidObjectState", Message),
            $"GetObject of a key whose current version is GLACIER gave {S3Fidelity.Repr(got)}, expected ('InvalidObjectState', {Py.Repr(Message)})");
        using (var oldWarm = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = warm }))
        {
            Ensure((await S3Fidelity.ReadBody(oldWarm)).SequenceEqual(warmBody), "the STANDARD version stopped reading by VersionId");
        }

        var classes = await VersionClasses(s3, bucket, key);
        var expected = new Dictionary<string, string> { [cold] = "GLACIER", [warm] = "STANDARD", [top] = "GLACIER" };
        Ensure(
            classes.Count == expected.Count && expected.All(kv => classes.GetValueOrDefault(kv.Key) == kv.Value),
            $"ListObjectVersions reported {classes.Count} version(s) with classes {Py.Repr(classes.Values.Order(StringComparer.Ordinal).ToList())}, expected GLACIER, STANDARD, GLACIER per version");
    }

    private static async Task<(string? Code, string? Message)> Refusal(Func<Task> call)
    {
        var error = await S3Fidelity.Error(call, "the read was expected to be refused but succeeded");
        return (error.Code, error.Message);
    }

    /// <summary><c>_version_classes(s3, bucket, key)</c>: VersionId to StorageClass for every version of the key.</summary>
    private static async Task<Dictionary<string, string?>> VersionClasses(IAmazonS3 s3, string bucket, string key)
    {
        var found = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var v in (await S3Fidelity.AllVersions(s3, bucket)).Versions.Where(v => v.Key == key))
        {
            found[v.VersionId] = v.StorageClass?.Value;
        }

        return found;
    }
}
