// Translated from behavioral/s3/check_put_object_user_metadata_at_two_kib_stored_and_one_byte_more_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-user-metadata-at-two-kib-stored-and-one-byte-more-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectUserMetadataAtTwoKibStoredAndOneByteMoreRejected
{
    private const int Limit = 2048;
    private const string TooLarge = "Your metadata headers exceed the maximum allowed metadata size";

    /// <summary>
    /// User metadata whose keys plus values total exactly 2 KB is stored whole on PutObject;
    /// one byte more is refused MetadataTooLarge with its measured size, and no object is written.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/UsingMetadata.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-user-metadata-at-two-kib-stored-and-one-byte-more-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // botocore keeps the error document's Size and MaxSizeAllowed, which the .NET SDK drops: the
        // client reads them off each error response as it arrives.
        Dictionary<string, string>? lastError = null;
        var s3 = ctx.S3ClientBeforeSend(
            _ => Task.CompletedTask,
            afterReceive: async response =>
            {
                if ((int)response.StatusCode >= 300)
                {
                    lastError = S3Fidelity.XmlFields(await response.Content.ReadAsByteArrayAsync());
                }
            });
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mdput-", client: s3);
        var atLimit = Metadata(Limit);
        var total = atLimit.Sum(p => Encoding.UTF8.GetByteCount(p.Key) + Encoding.UTF8.GetByteCount(p.Value));
        Ensure(total == Limit, $"control metadata is not {Limit} bytes: {Py.Repr(atLimit)}");
        var body = "metadata boundary control body\n"u8.ToArray();
        await s3.PutObjectAsync(Put(bucket, "at-limit.txt", body, atLimit));
        var head = S3Fidelity.UserMetadata((await s3.GetObjectMetadataAsync(bucket, "at-limit.txt")).Metadata);
        Ensure(
            head.Count == atLimit.Count && atLimit.All(p => head.GetValueOrDefault(p.Key) == p.Value),
            $"stored metadata differs from the {Limit}-byte set written: keys {Py.Repr(head.Keys.Order(StringComparer.Ordinal).ToList())}, value lengths {Py.Repr(head.ToDictionary(p => p.Key, p => p.Value.Length))}");
        var got = await S3Fidelity.GetBytes(s3, bucket, "at-limit.txt");
        Ensure(got.AsSpan().SequenceEqual(body), "the at-limit object did not return the bytes written");

        var over = Metadata(Limit + 1);
        var error = await S3Fidelity.Error(() => s3.PutObjectAsync(Put(bucket, "over-limit.txt", body, over)), "expected a refusal, but the call succeeded");
        Ensure(
            (error.Code, error.Message) == ("MetadataTooLarge", TooLarge),
            $"a {Limit + 1}-byte metadata set drew {Py.Repr(error.Code)}: {Py.Repr(error.Message)}");
        var size = lastError?.GetValueOrDefault("Size");
        var max = lastError?.GetValueOrDefault("MaxSizeAllowed");
        Ensure(
            (size, max) == ((Limit + 1).ToString(CultureInfo.InvariantCulture), Limit.ToString(CultureInfo.InvariantCulture)),
            $"refusal reported Size {Py.Repr(size)} and MaxSizeAllowed {Py.Repr(max)}, expected {Limit + 1} and {Limit}");
        var (missing, _) = await S3Fidelity.HeadError(s3, bucket, "over-limit.txt", "expected a refusal, but the call succeeded");
        Ensure(missing == "404", $"the refused key answered HeadObject with {Py.Repr(missing)}, expected 404");
        var keys = (await S3CoreFidelity.ListAllKeys(s3, bucket)).Order(StringComparer.Ordinal).ToList();
        Ensure(keys.SequenceEqual(["at-limit.txt"]), $"bucket holds {Py.Repr(keys)}, expected only the at-limit object");
    }

    /// <summary><c>_metadata(total_bytes)</c>: two entries whose keys and values add up to <paramref name="totalBytes"/> UTF-8 bytes.</summary>
    private static Dictionary<string, string> Metadata(int totalBytes)
    {
        var firstValue = new string('p', 1000);
        var secondValue = new string('q', totalBytes - "alpha".Length - firstValue.Length - "beta".Length);
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["alpha"] = firstValue, ["beta"] = secondValue };
    }

    private static PutObjectRequest Put(string bucket, string key, byte[] body, Dictionary<string, string> metadata)
    {
        var request = new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) };
        foreach (var (name, value) in metadata)
        {
            request.Metadata.Add(name, value);
        }

        return request;
    }
}
