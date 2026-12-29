using System.Text;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>What the checks that read the parts of an upload completed in a versioned bucket share.</summary>
public static class S3VersionedUploads
{
    /// <summary>
    /// Their setup: a bucket tagged with the check's name, versioning enabled, and
    /// <see cref="AwaitVersioning"/>.
    /// </summary>
    public static async Task<string> NewBucket(FidelityContext ctx, string prefix, string check)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var bucket = await S3Fidelity.CreateBucket(ctx, prefix);
        await S3Fidelity.TagBucket(ctx.S3, bucket, check);
        await S3Fidelity.EnableVersioning(ctx.S3, bucket);
        await AwaitVersioning(ctx.S3, bucket);
        return bucket;
    }

    /// <summary><c>_await_versioning(s3, bucket)</c>: writes a probe key until it is given a real VersionId.</summary>
    public static async Task AwaitVersioning(IAmazonS3 s3, string bucket)
    {
        var delay = 1.0;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var version = (await S3BucketCompare.Put(s3, bucket, "probe/versioning", "probe"u8.ToArray())).VersionId;
            if (!string.IsNullOrEmpty(version) && version != "null")
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 8.0);
        }

        throw Fail("ten probe writes after enabling versioning were all given VersionId 'null'");
    }

    /// <summary>
    /// <c>_opaque_id(value, what)</c>: asserts a version or upload id is opaque text: non-empty, not
    /// 'null', no whitespace, at most 1024 bytes.
    /// </summary>
    public static string OpaqueId(string? value, string what)
    {
        Ensure(!string.IsNullOrEmpty(value) && value != "null", $"{what} was {Py.Repr(value)}");
        Ensure(
            Encoding.UTF8.GetByteCount(value) <= 1024 && !value.Any(char.IsWhiteSpace),
            $"{what} is not an opaque token: {value.Length} characters");
        return value;
    }
}
